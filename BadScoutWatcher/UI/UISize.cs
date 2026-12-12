using System.Collections.Generic;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // UI size for four things, chosen from one list on the Customize page with one slider:
        // the main UI (the menu windows, Customize / MenuSize), the banner, the overlay and the launcher button.
        private const int UISizeListWindowId = 8901;
        private static readonly string[] UISizeNames = { "Main UI", "Banner", "Overlay", "Launcher button" };
        private static int uiSizeChoice;
        private static readonly ChoiceListState uiSizeList = new ChoiceListState();

        private static string[] UISizeShownNames()
        {
            var names = new string[UISizeNames.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Tr(UISizeNames[i]);
            return names;
        }

        private static BepInEx.Configuration.ConfigEntry<float>? UISizeEntry(int choice)
        {
            switch (choice)
            {
                case 0: return ConfigMenuSize;
                case 1: return ConfigBannerSize;
                case 2: return ConfigOverlaySize;
                default: return ConfigLauncherSize;
            }
        }

        private void DrawUISize()
        {
            // A chosen entry is applied at a layout pass, so the controls below never change in the middle of one pass.
            if (Event.current.type == EventType.Layout && uiSizeList.Picked >= 0)
            {
                if (uiSizeList.Picked < UISizeNames.Length) uiSizeChoice = uiSizeList.Picked;
                uiSizeList.Picked = -1;
            }
            uiSizeChoice = Mathf.Clamp(uiSizeChoice, 0, UISizeNames.Length - 1);
            var entry = UISizeEntry(uiSizeChoice);
            float value = entry != null ? Mathf.Clamp(entry.Value, 0.8f, 1.6f) : 1f;
            float defaultValue = entry != null && entry.DefaultValue is float d ? d : 1f;

            GUILayout.Label(Tr("UI size"), MenuLabel);
            SearchMark("UI size");

            // Top: the list and Reset all (every entry back to 100%). Bottom: the slider, its value and the Reset of the chosen entry.
            GUIStyle resetStyle = flatButtonStyle ?? GUI.skin.button;
            string resetAllLabel = Tr("Reset all");
            float resetAllWidth = Mathf.Max(Sz(70f), resetStyle.CalcSize(new GUIContent(resetAllLabel)).x + 16f);
            bool anyChanged = false;
            for (int i = 0; i < UISizeNames.Length; i++)
            {
                var other = UISizeEntry(i);
                if (other != null && other.DefaultValue is float otherDefault && Mathf.Abs(other.Value - otherDefault) > 0.001f) anyChanged = true;
            }
            GUILayout.BeginHorizontal();
            DrawChoice(uiSizeList, UISizeShownNames(), uiSizeChoice, true);
            GUI.enabled = anyChanged;
            bool resetAll = GUILayout.Button(resetAllLabel, resetStyle, GUILayout.Width(resetAllWidth), GUILayout.MinHeight(Sz(24f)));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (resetAll)
            {
                for (int i = 0; i < UISizeNames.Length; i++)
                {
                    var other = UISizeEntry(i);
                    if (other != null && other.DefaultValue is float otherDefault) other.Value = otherDefault;
                }
                value = entry != null && entry.DefaultValue is float chosenDefault ? chosenDefault : value;
            }

            GUILayout.BeginHorizontal();
            float newValue = GUILayout.HorizontalSlider(value, 0.8f, 1.6f, GUILayout.ExpandWidth(true));
            GUIStyle valueStyle = SliderValueStyle();
            float valueWidth = Mathf.Max(Sz(48f), valueStyle.CalcSize(new GUIContent("100%")).x + 10f);
            GUILayout.Label(Mathf.RoundToInt(value * 100f) + "%", valueStyle, GUILayout.Width(valueWidth), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = entry != null && Mathf.Abs(value - defaultValue) > 0.001f;
            bool reset = GUILayout.Button(Tr("Reset"), resetStyle, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (reset && entry != null) newValue = defaultValue;
            newValue = Mathf.Round(newValue * 20f) / 20f;
            if (entry != null && Mathf.Abs(newValue - entry.Value) > 0.004f) entry.Value = newValue;
        }
    }
}
