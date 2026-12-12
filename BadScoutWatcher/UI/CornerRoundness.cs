using System.Collections.Generic;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // Corner roundness for four things, chosen from one list on the Customize page with one slider:
        // the main UI (the menu windows, tabs and buttons, UI Theme / CornerRadius), the banner, the overlay and the launcher button.
        private const int RoundnessListWindowId = 8900;
        private static readonly string[] RoundnessNames = { "Main UI", "Banner", "Overlay", "Launcher button" };
        private static readonly int[] RoundnessMax = { 20, 20, 20, 12 }; // the launcher box is small: more than 12 px cannot show
        private static int roundnessChoice;
        private static readonly ChoiceListState roundnessList = new ChoiceListState();

        private static string[] RoundnessShownNames()
        {
            var names = new string[RoundnessNames.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Tr(RoundnessNames[i]);
            return names;
        }

        private static BepInEx.Configuration.ConfigEntry<int>? RoundnessEntry(int choice)
        {
            switch (choice)
            {
                case 0: return ConfigCornerRadius;
                case 1: return ConfigBannerCornerRadius;
                case 2: return ConfigOverlayCornerRadius;
                default: return ConfigLauncherCornerRadius;
            }
        }

        private void DrawCornerRoundness()
        {
            // A chosen entry is applied at a layout pass, so the controls below never change in the middle of one pass.
            if (Event.current.type == EventType.Layout && roundnessList.Picked >= 0)
            {
                if (roundnessList.Picked < RoundnessNames.Length) roundnessChoice = roundnessList.Picked;
                roundnessList.Picked = -1;
            }
            roundnessChoice = Mathf.Clamp(roundnessChoice, 0, RoundnessNames.Length - 1);
            var entry = RoundnessEntry(roundnessChoice);
            int max = RoundnessMax[roundnessChoice];
            int value = entry != null ? Mathf.Clamp(entry.Value, 0, max) : 0;

            GUILayout.Label(Tr("Corner Roundness"), MenuLabel);
            SearchMark("Corner Roundness");
            int defaultValue = entry != null && entry.DefaultValue is int d ? Mathf.Clamp(d, 0, max) : 0;

            // Top: the list and Reset all (every entry back to its default). Bottom: the slider and the Reset of the chosen entry.
            GUIStyle resetStyle = flatButtonStyle ?? GUI.skin.button;
            string resetAllLabel = Tr("Reset all");
            float resetAllWidth = Mathf.Max(Sz(70f), resetStyle.CalcSize(new GUIContent(resetAllLabel)).x + 16f);
            bool anyChanged = false;
            for (int i = 0; i < RoundnessNames.Length; i++)
            {
                var other = RoundnessEntry(i);
                if (other != null && other.DefaultValue is int otherDefault && other.Value != otherDefault) anyChanged = true;
            }
            GUILayout.BeginHorizontal();
            DrawChoice(roundnessList, RoundnessShownNames(), roundnessChoice, true);
            GUI.enabled = anyChanged;
            bool resetAll = GUILayout.Button(resetAllLabel, resetStyle, GUILayout.Width(resetAllWidth), GUILayout.MinHeight(Sz(24f)));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (resetAll)
            {
                for (int i = 0; i < RoundnessNames.Length; i++)
                {
                    var other = RoundnessEntry(i);
                    if (other != null && other.DefaultValue is int otherDefault) other.Value = otherDefault;
                }
                RebuildUIStyles();
                value = entry != null && entry.DefaultValue is int chosenDefault ? Mathf.Clamp(chosenDefault, 0, max) : value;
            }

            GUILayout.BeginHorizontal();
            int newValue = Mathf.RoundToInt(GUILayout.HorizontalSlider(value, 0, max, GUILayout.ExpandWidth(true)));
            GUIStyle valueStyle = SliderValueStyle();
            float valueWidth = Mathf.Max(Sz(48f), valueStyle.CalcSize(new GUIContent("100%")).x + 10f);
            GUILayout.Label(value + " px", valueStyle, GUILayout.Width(valueWidth), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = entry != null && value != defaultValue;
            bool reset = GUILayout.Button(Tr("Reset"), resetStyle, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (reset && entry != null)
            {
                // the chosen entry goes back to its default (main UI 8, banner 0, overlay 0, launcher button 0)
                newValue = defaultValue;
            }
            if (entry != null && newValue != value)
            {
                entry.Value = newValue;
                if (roundnessChoice == 0) RebuildUIStyles(); // only the menu itself is built from styles; the others are read when drawn
            }
        }

        // ---- Rounded filled boxes for the banner and the overlay (tinted by GUI.color, like Texture2D.whiteTexture) ----
        private readonly Dictionary<int, GUIStyle> roundedFillStyles = new Dictionary<int, GUIStyle>();

        // Draws a filled box with rounded corners in the current GUI.color. A radius of 0 is a plain rectangle.
        private void DrawRoundedFill(Rect rect, int radius)
        {
            if (Event.current.type != EventType.Repaint) return;
            int r = Mathf.Clamp(radius, 0, Mathf.FloorToInt(Mathf.Min(rect.width, rect.height) / 2f));
            if (r <= 0)
            {
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                return;
            }
            if (!roundedFillStyles.TryGetValue(r, out GUIStyle? style))
            {
                Texture2D texture = CreateRoundedTexture(64, 64, Color.white, r);
                style = new GUIStyle { border = new RectOffset(r, r, r, r) };
                style.normal.background = texture;
                roundedFillStyles[r] = style;
            }
            style.Draw(rect, GUIContent.none, false, false, false, false);
        }

        private void DestroyRoundedFills()
        {
            foreach (GUIStyle style in roundedFillStyles.Values)
                if (style.normal.background != null) Destroy(style.normal.background);
            roundedFillStyles.Clear();
        }
    }
}
