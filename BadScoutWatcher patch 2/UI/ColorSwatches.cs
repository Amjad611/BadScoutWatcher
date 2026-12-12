using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // An alternative to the hue wheel in the Color Picker: a grid of ready-made colors to click (11 columns x 10 rows: a gray column, then
        // ten hues from light tints at the top through full colors to dark shades at the bottom). It replaces only the hue wheel and its color
        // field; the sliders and the hex box under it stay. A button at the right of the "Editing: ..." line switches between the wheel and the
        // swatches (saved as ColorSwatches in the Customize config). A swatch keeps the alpha of the color it replaces, like the wheel,
        // because the opacity sliders own the alpha.
        private const int SwatchColumns = 11;
        private const int SwatchRows = 10;
        private static Color[]? swatchColors;
        private static bool swatchModePending;

        private static bool SwatchesShown => ConfigColorSwatches != null && ConfigColorSwatches.Value;

        // Index = row * SwatchColumns + column.
        private static Color[] SwatchPalette()
        {
            if (swatchColors != null) return swatchColors;
            var colors = new Color[SwatchColumns * SwatchRows];
            float[] hues = { 0f, 0.08f, 0.16f, 0.33f, 0.40f, 0.50f, 0.58f, 0.67f, 0.75f, 0.83f };
            float[] saturation = { 0.35f, 0.60f, 0.78f, 0.92f, 1f, 1f, 1f, 1f, 1f, 1f };
            float[] value = { 1f, 1f, 1f, 1f, 1f, 0.88f, 0.70f, 0.52f, 0.34f, 0.18f };
            for (int row = 0; row < SwatchRows; row++)
            {
                float gray = 1f - row / (float)(SwatchRows - 1);                  // first column: white to black
                colors[row * SwatchColumns] = new Color(gray, gray, gray, 1f);
                for (int hue = 0; hue < hues.Length; hue++)
                    colors[row * SwatchColumns + 1 + hue] = Color.HSVToRGB(hues[hue], saturation[row], value[row]);
            }
            swatchColors = colors;
            return colors;
        }

        // The switch button; the change is applied at a layout pass so the controls never change in the middle of one pass.
        private static void DrawSwatchModeButton()
        {
            GUIStyle style = flatButtonStyle ?? GUI.skin.button;
            string label = SwatchesShown ? Tr("Picker") : Tr("Swatches");
            float width = Mathf.Max(Sz(70f), style.CalcSize(new GUIContent(label)).x + 14f);
            if (GUILayout.Button(label, style, GUILayout.Width(width), GUILayout.MinHeight(Sz(22f)))) swatchModePending = true;
        }

        private void ApplySwatchMode()
        {
            if (Event.current.type != EventType.Layout || !swatchModePending) return;
            swatchModePending = false;
            if (ConfigColorSwatches != null) ConfigColorSwatches.Value = !ConfigColorSwatches.Value;
        }

        private void DrawColorSwatches()
        {
            Color[] palette = SwatchPalette();
            float cellHeight = Sz(20f);
            Rect area = GUILayoutUtility.GetRect(1f, cellHeight * SwatchRows, GUILayout.ExpandWidth(true), GUILayout.Height(cellHeight * SwatchRows));
            float cellWidth = area.width / SwatchColumns;
            Color current = GetSelectedPickerColor();
            Event e = Event.current;
            Color previous = GUI.color;
            int selectedIndex = -1;

            for (int i = 0; i < palette.Length; i++)
            {
                Rect cell = new Rect(area.x + (i % SwatchColumns) * cellWidth, area.y + (i / SwatchColumns) * cellHeight, cellWidth + 0.5f, cellHeight + 0.5f);
                Color swatch = palette[i];
                if (selectedIndex < 0 && Mathf.Abs(swatch.r - current.r) < 0.004f && Mathf.Abs(swatch.g - current.g) < 0.004f && Mathf.Abs(swatch.b - current.b) < 0.004f)
                    selectedIndex = i;
                if (e.type == EventType.Repaint)
                {
                    GUI.color = swatch;
                    GUI.DrawTexture(cell, Texture2D.whiteTexture);
                    if (cell.Contains(e.mousePosition) && i != selectedIndex)
                    {
                        GUI.color = new Color(1f, 1f, 1f, 0.22f);
                        GUI.DrawTexture(cell, Texture2D.whiteTexture);
                    }
                }
                else if (e.type == EventType.MouseDown && e.button == 0 && cell.Contains(e.mousePosition))
                {
                    Color chosen = swatch;
                    chosen.a = current.a;
                    SetSelectedPickerColor(chosen);
                    SyncPickerFromSelectedColor();
                    e.Use();
                }
            }

            // The chosen swatch is drawn raised above the grid, with a shadow.
            if (selectedIndex >= 0 && e.type == EventType.Repaint)
            {
                Rect cell = new Rect(area.x + (selectedIndex % SwatchColumns) * cellWidth, area.y + (selectedIndex / SwatchColumns) * cellHeight, cellWidth, cellHeight);
                Rect raised = new Rect(cell.x - 3f, cell.y - 3f, cell.width + 6f, cell.height + 6f);
                GUI.color = new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(raised.x + 1f, raised.y + 2f, raised.width + 2f, raised.height + 2f), Texture2D.whiteTexture);
                GUI.color = new Color(1f, 1f, 1f, 0.85f);
                GUI.DrawTexture(raised, Texture2D.whiteTexture);
                GUI.color = palette[selectedIndex];
                GUI.DrawTexture(new Rect(raised.x + 1.5f, raised.y + 1.5f, raised.width - 3f, raised.height - 3f), Texture2D.whiteTexture);
            }
            GUI.color = previous;
        }
    }
}
