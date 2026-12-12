using System;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // The opacity settings (on the Customize page): one bar that opens a list of what to change, and one slider for the chosen entry.
        private const int OpacityListWindowId = 8899;
        private static readonly string[] OpacityNames =
            { "Banner background", "Banner text", "Overlay background", "Overlay text", "Menu background", "Page background" };
        private static int opacityChoice;
        private static readonly ChoiceListState opacityList = new ChoiceListState();

        private static string[] OpacityShownNames()
        {
            var names = new string[OpacityNames.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Tr(OpacityNames[i]);
            return names;
        }

        // The current value of an opacity entry and its default (the menu and box opacity are the alpha of their colors).
        private static void OpacityValueAndDefault(int choice, out float value, out float defaultValue)
        {
            BepInEx.Configuration.ConfigEntry<float>? entry = null;
            switch (choice)
            {
                case 0: entry = ConfigBannerBgOpacity; break;
                case 1: entry = ConfigBannerTextOpacity; break;
                case 2: entry = ConfigOverlayBgOpacity; break;
                case 3: entry = ConfigOverlayTextOpacity; break;
            }
            if (entry != null)
            {
                value = entry.Value;
                defaultValue = entry.DefaultValue is float f ? f : value;
                return;
            }
            var color = choice == 4 ? ConfigBgColor : ConfigBubbleColor;
            value = color != null ? color.Value.a : 1f;
            defaultValue = color != null && color.DefaultValue is Color c ? c.a : value;
        }

        private void ResetOpacity(int choice, float defaultValue)
        {
            switch (choice)
            {
                case 0: if (ConfigBannerBgOpacity != null) ConfigBannerBgOpacity.Value = defaultValue; break;
                case 1: if (ConfigBannerTextOpacity != null) ConfigBannerTextOpacity.Value = defaultValue; break;
                case 2: if (ConfigOverlayBgOpacity != null) ConfigOverlayBgOpacity.Value = defaultValue; break;
                case 3: if (ConfigOverlayTextOpacity != null) ConfigOverlayTextOpacity.Value = defaultValue; break;
                default:
                {
                    var color = choice == 4 ? ConfigBgColor : ConfigBubbleColor;
                    if (color != null)
                    {
                        Color current = color.Value;
                        color.Value = new Color(current.r, current.g, current.b, defaultValue);
                        RebuildUIStyles();
                    }
                    break;
                }
            }
        }

        private void DrawOpacityControls()
        {
            // A chosen entry is applied at a layout pass, so the controls below never change in the middle of one pass.
            if (Event.current.type == EventType.Layout && opacityList.Picked >= 0)
            {
                if (opacityList.Picked < OpacityNames.Length) opacityChoice = opacityList.Picked;
                opacityList.Picked = -1;
            }
            opacityChoice = Mathf.Clamp(opacityChoice, 0, OpacityNames.Length - 1);
            string[] names = OpacityShownNames();

            GUILayout.Label(Tr("Opacity"), MenuLabel);
            SearchMark("Opacity");
            GUILayout.BeginHorizontal();
            DrawChoice(opacityList, names, opacityChoice, true);
            GUIStyle resetStyle = flatButtonStyle ?? GUI.skin.button;
            string resetLabel = Tr("Reset all");
            float resetButtonWidth = Mathf.Max(Sz(70f), resetStyle.CalcSize(new GUIContent(resetLabel)).x + 16f);
            bool anyChanged = false;
            for (int i = 0; i < OpacityNames.Length; i++)
            {
                OpacityValueAndDefault(i, out float value, out float defaultValue);
                if (Mathf.Abs(value - defaultValue) > 0.004f) anyChanged = true;
            }
            GUI.enabled = anyChanged;
            bool resetAll = GUILayout.Button(resetLabel, resetStyle, GUILayout.Width(resetButtonWidth), GUILayout.MinHeight(Sz(24f)));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (resetAll)
            {
                // every opacity goes back to its default (the slider row below still resets just the chosen one)
                for (int i = 0; i < OpacityNames.Length; i++)
                {
                    OpacityValueAndDefault(i, out _, out float defaultValue);
                    ResetOpacity(i, defaultValue);
                }
            }

            sliderLabelWidth = WidestLabel(names);
            sliderStacked = sliderLabelWidth + Sz(90f) + Sz(48f) + resetButtonWidth + 36f > windowRect.width - 24f;

            switch (opacityChoice)
            {
                case 0: DrawOpacitySlider(names[0], ConfigBannerBgOpacity, 0f); break;
                case 1: DrawOpacitySlider(names[1], ConfigBannerTextOpacity, 0.2f); break;
                case 2: DrawOpacitySlider(names[2], ConfigOverlayBgOpacity, 0f); break;
                case 3: DrawOpacitySlider(names[3], ConfigOverlayTextOpacity, 0.2f); break;
                case 4:
                {
                    Color currentBg = ConfigBgColor != null ? ConfigBgColor.Value : Color.black;
                    float newAlpha = DrawSliderRow(names[4], currentBg.a, 0.1f, 1f, 0.95f);
                    if (ConfigBgColor != null && Mathf.Abs(newAlpha - currentBg.a) > 0.005f)
                    {
                        ConfigBgColor.Value = new Color(currentBg.r, currentBg.g, currentBg.b, newAlpha);
                        RebuildUIStyles();
                    }
                    break;
                }
                default:
                {
                    Color currentBubble = ConfigBubbleColor != null ? ConfigBubbleColor.Value : new Color(0.18f, 0.18f, 0.22f, 0.90f);
                    float newBubbleAlpha = DrawSliderRow(names[5], currentBubble.a, 0.1f, 1f, 0.90f);
                    if (ConfigBubbleColor != null && Mathf.Abs(newBubbleAlpha - currentBubble.a) > 0.005f)
                    {
                        ConfigBubbleColor.Value = new Color(currentBubble.r, currentBubble.g, currentBubble.b, newBubbleAlpha);
                        RebuildUIStyles();
                    }
                    break;
                }
            }
        }
    }
}
