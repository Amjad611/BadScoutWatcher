using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // The Color Picker's hue picker: a hue ring with the saturation / brightness shape inside it, either a square (saturation to the
        // right, brightness up) or a triangle (white top-left, black bottom-left, the pure hue at the right). A button next to the
        // "Editing" line switches the shape (saved as ColorPickerTriangle in the Customize config).
        private Texture2D? hueRingTexture;
        private Texture2D? pickerCircleTexture;
        private Texture2D? pickerTriangleTexture;
        private float pickerTriangleHue = -1f;
        private int pickerDrag;                  // what a mouse drag moves: 0 nothing, 1 the hue ring, 2 the inner shape
        private static bool pickerShapePending;

        // Corners of the triangle inside its square, as fractions of that square (screen space, y down): pure hue, white, black.
        private static readonly Vector2 TriangleHue = new Vector2(1f, 0.5f);
        private static readonly Vector2 TriangleWhite = new Vector2(0.25f, 0.0670f);
        private static readonly Vector2 TriangleBlack = new Vector2(0.25f, 0.9330f);

        private static bool TriangleShape => ConfigColorPickerTriangle != null && ConfigColorPickerTriangle.Value;

        private static void DrawPickerShapeButton()
        {
            GUIStyle style = flatButtonStyle ?? GUI.skin.button;
            string label = TriangleShape ? Tr("Square") : Tr("Triangle");
            float width = Mathf.Max(Sz(70f), style.CalcSize(new GUIContent(label)).x + 14f);
            if (GUILayout.Button(label, style, GUILayout.Width(width), GUILayout.MinHeight(Sz(22f)))) pickerShapePending = true;
        }

        // Applied at a layout pass so the controls never change in the middle of one pass.
        private void ApplyPickerShape()
        {
            if (Event.current.type != EventType.Layout || !pickerShapePending) return;
            pickerShapePending = false;
            pickerDrag = 0;
            if (ConfigColorPickerTriangle != null) ConfigColorPickerTriangle.Value = !ConfigColorPickerTriangle.Value;
        }

        private void EnsureHuePickerTextures()
        {
            if (hueRingTexture == null)
            {
                const int n = 256;
                hueRingTexture = NewPickerTexture("BadScoutWatcherHueRing", n);
                var pixels = new Color[n * n];
                float center = (n - 1) * 0.5f, outer = n * 0.49f, inner = n * 0.37f;
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x - center, dy = y - center;
                        float radius = Mathf.Sqrt(dx * dx + dy * dy);
                        float alpha = Mathf.Clamp01(outer - radius + 0.5f) * Mathf.Clamp01(radius - inner + 0.5f);
                        Color color = Color.HSVToRGB(Mathf.Repeat(Mathf.Atan2(dy, dx) / (Mathf.PI * 2f), 1f), 1f, 1f);
                        color.a = alpha;
                        pixels[y * n + x] = color;
                    }
                }
                hueRingTexture.SetPixels(pixels);
                hueRingTexture.Apply();
            }
            if (pickerCircleTexture == null)
            {
                const int n = 64;
                pickerCircleTexture = NewPickerTexture("BadScoutWatcherPickerCircle", n);
                var pixels = new Color[n * n];
                float center = (n - 1) * 0.5f, radius = n * 0.5f - 1f;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x - center, dy = y - center;
                        pixels[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f));
                    }
                pickerCircleTexture.SetPixels(pixels);
                pickerCircleTexture.Apply();
            }
        }

        private static Texture2D NewPickerTexture(string name, int size) => new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

        // The triangle is repainted when the hue changes: pure hue at the right corner, white top-left, black bottom-left.
        private void UpdatePickerTriangleTexture()
        {
            if (pickerTriangleTexture != null && Mathf.Abs(pickerTriangleHue - pickerHue) < 0.002f) return;
            const int n = 160;
            if (pickerTriangleTexture == null) pickerTriangleTexture = NewPickerTexture("BadScoutWatcherPickerTriangle", n);
            var pixels = new Color[n * n];
            Color hue = Color.HSVToRGB(pickerHue, 1f, 1f);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    // texture rows go bottom-up, the shape's fractions go top-down
                    Vector2 p = new Vector2(x / (float)(n - 1), 1f - y / (float)(n - 1));
                    TriangleWeights(p, out float a, out float b, out float c);
                    float edge = Mathf.Min(a, Mathf.Min(b, c));
                    float alpha = Mathf.Clamp01(edge / 0.0085f + 0.5f); // about one pixel of soft edge
                    float cl = Mathf.Max(a, 0f), bl = Mathf.Max(b, 0f);
                    pixels[y * n + x] = new Color(hue.r * cl + bl, hue.g * cl + bl, hue.b * cl + bl, alpha);
                }
            }
            pickerTriangleTexture.SetPixels(pixels);
            pickerTriangleTexture.Apply();
            pickerTriangleHue = pickerHue;
        }

        // Weights of the pure hue (a), white (b) and black (c) corners at point p (fractions of the triangle's square).
        private static void TriangleWeights(Vector2 p, out float a, out float b, out float c)
        {
            Vector2 v0 = TriangleWhite - TriangleHue, v1 = TriangleBlack - TriangleHue, v2 = p - TriangleHue;
            float d00 = Vector2.Dot(v0, v0), d01 = Vector2.Dot(v0, v1), d11 = Vector2.Dot(v1, v1);
            float d20 = Vector2.Dot(v2, v0), d21 = Vector2.Dot(v2, v1);
            float denominator = d00 * d11 - d01 * d01;
            b = (d11 * d20 - d01 * d21) / denominator;
            c = (d00 * d21 - d01 * d20) / denominator;
            a = 1f - b - c;
        }

        private static void DrawRoundMarker(Vector2 center, float diameter, Color fill, Texture2D circle)
        {
            Color previous = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(center.x - diameter * 0.5f - 1f, center.y - diameter * 0.5f - 1f, diameter + 2f, diameter + 2f), circle);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(center.x - diameter * 0.5f, center.y - diameter * 0.5f, diameter, diameter), circle);
            GUI.color = new Color(fill.r, fill.g, fill.b, 1f);
            float inner = diameter - 6f;
            GUI.DrawTexture(new Rect(center.x - inner * 0.5f, center.y - inner * 0.5f, inner, inner), circle);
            GUI.color = previous;
        }

        private void DrawHueRingPicker()
        {
            EnsureHuePickerTextures();
            bool triangle = TriangleShape;
            float size = Mathf.Max(Sz(120f), Mathf.Min(Sz(176f), windowRect.width - 70f));

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            Rect area = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            Vector2 center = area.center;
            float ringOuter = size * 0.49f, ringInner = size * 0.37f;
            float shapeRadius = ringInner - 3f;                                   // circle the inner shape fits in
            float half = triangle ? shapeRadius : shapeRadius / 1.41421356f;      // half side of the shape's square
            Rect shape = new Rect(center.x - half, center.y - half, half * 2f, half * 2f);

            Color current = Color.HSVToRGB(pickerHue, pickerSaturation, pickerBrightness);
            Event e = Event.current;
            if (e.type == EventType.Repaint)
            {
                Color previous = GUI.color;
                GUI.color = Color.white;
                GUI.DrawTexture(area, hueRingTexture!, ScaleMode.StretchToFill, true);
                if (triangle)
                {
                    UpdatePickerTriangleTexture();
                    GUI.DrawTexture(shape, pickerTriangleTexture!, ScaleMode.StretchToFill, true);
                }
                else
                {
                    UpdateSaturationBrightnessTexture();
                    GUI.DrawTexture(shape, saturationBrightnessTexture!, ScaleMode.StretchToFill, true);
                }
                GUI.color = previous;

                float angle = pickerHue * Mathf.PI * 2f;
                float markerRadius = (ringOuter + ringInner) * 0.5f;
                Vector2 hueMarker = new Vector2(center.x + Mathf.Cos(angle) * markerRadius, center.y - Mathf.Sin(angle) * markerRadius);
                DrawRoundMarker(hueMarker, 15f, Color.HSVToRGB(pickerHue, 1f, 1f), pickerCircleTexture!);

                Vector2 fieldMarker;
                if (triangle)
                {
                    float a = pickerSaturation * pickerBrightness, b = pickerBrightness * (1f - pickerSaturation), c = 1f - pickerBrightness;
                    Vector2 fraction = TriangleHue * a + TriangleWhite * b + TriangleBlack * c;
                    fieldMarker = new Vector2(shape.x + fraction.x * shape.width, shape.y + fraction.y * shape.height);
                }
                else
                {
                    fieldMarker = new Vector2(shape.x + pickerSaturation * shape.width, shape.y + (1f - pickerBrightness) * shape.height);
                }
                DrawRoundMarker(fieldMarker, 15f, current, pickerCircleTexture!);
            }

            HandleHuePickerPointer(e, center, ringInner, ringOuter, shape, triangle);
        }

        private void HandleHuePickerPointer(Event e, Vector2 center, float ringInner, float ringOuter, Rect shape, bool triangle)
        {
            if (e.rawType == EventType.MouseUp) pickerDrag = 0;
            if (e.button != 0 || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag)) return;

            Vector2 pointer = e.mousePosition;
            Vector2 delta = pointer - center;
            if (e.type == EventType.MouseDown)
            {
                pickerDrag = 0;
                float radius = delta.magnitude;
                if (radius >= ringInner - 4f && radius <= ringOuter + 4f) pickerDrag = 1;
                else if (triangle)
                {
                    TriangleWeights(new Vector2((pointer.x - shape.x) / shape.width, (pointer.y - shape.y) / shape.height), out float a, out float b, out float c);
                    if (Mathf.Min(a, Mathf.Min(b, c)) > -0.03f) pickerDrag = 2;
                }
                else if (shape.Contains(pointer)) pickerDrag = 2;
            }
            if (pickerDrag == 0) return;

            if (pickerDrag == 1)
            {
                pickerHue = Mathf.Repeat(Mathf.Atan2(-delta.y, delta.x) / (Mathf.PI * 2f), 1f);
            }
            else if (triangle)
            {
                TriangleWeights(new Vector2((pointer.x - shape.x) / shape.width, (pointer.y - shape.y) / shape.height), out float a, out float b, out float c);
                a = Mathf.Max(a, 0f); b = Mathf.Max(b, 0f); c = Mathf.Max(c, 0f);
                float total = a + b + c;
                if (total < 0.0001f) return;
                a /= total; b /= total;
                pickerBrightness = Mathf.Clamp01(a + b);
                if (pickerBrightness > 0.0001f) pickerSaturation = Mathf.Clamp01(a / pickerBrightness);
            }
            else
            {
                pickerSaturation = Mathf.Clamp01((pointer.x - shape.x) / shape.width);
                pickerBrightness = 1f - Mathf.Clamp01((pointer.y - shape.y) / shape.height);
            }
            ApplyPickerHSVColor();
            e.Use();
        }

        private void DestroyHuePickerTextures()
        {
            if (hueRingTexture != null) Destroy(hueRingTexture);
            if (pickerCircleTexture != null) Destroy(pickerCircleTexture);
            if (pickerTriangleTexture != null) Destroy(pickerTriangleTexture);
        }
    }
}
