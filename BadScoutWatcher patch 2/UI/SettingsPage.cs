using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        private static readonly string[] SettingsCategories =
        {
            "General", "Keybinds", "Privacy and Rules", "Extra Detectors", "Customize", "Blacklist", "Logs"
        };
        private static int settingsCategory;
        private static readonly SlidingTabsState settingsTabs = new SlidingTabsState(() => ConfigSettingsTabsAsList);

        private void DrawSettingsPage()
        {
            // Category buttons in one row that slides sideways (arrow buttons or the mouse wheel); the chosen category's
            // settings are shown below.
            string searchQuery = DrawSearchBar();
            bool searching = searchQuery.Length > 0;
            var categoryNames = new string[SettingsCategories.Length];
            for (int i = 0; i < categoryNames.Length; i++) categoryNames[i] = Tr(SettingsCategories[i]);
            int clickedCategory = -1;
            if (searching) settingsTabs.ListOpen = false;
            else clickedCategory = DrawSlidingTabs(categoryNames, settingsCategory, settingsTabs);
            if (clickedCategory >= 0 && clickedCategory != settingsCategory)
            {
                settingsCategory = clickedCategory;
                if (settingsCategory == 6) logNextRefresh = 0f; // read the logs right away when the Logs category opens
                scrollPos = Vector2.zero;
                isListeningForKey = false;
                listeningBannerKey = false;
                listeningOverlayKey = false;
            }
            GUILayout.Space(4);

            // Fill exactly the space left in the window so the bottom margin matches the side margins.
            scrollPos = GUILayout.BeginScrollView(scrollPos, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));

            SearchScrollStart();
            if (searching)
            {
                DrawSearchResults(searchQuery);
                GUILayout.EndScrollView();
                return;
            }

            switch (settingsCategory)
            {
                case 0: DrawGeneralCategory(); break;
                case 1: DrawKeybindsCategory(); break;
                case 2: DrawProtectionCategory(); DrawPrivacyCategory(); break;
                case 3: DrawExtraDetectorSettings(); break;
                case 5: DrawBlacklistCategory(); break;
                case 6: DrawLogsCategory(); break;
                default: DrawColorPickerCategory(); break;
            }

            GUILayout.EndScrollView();
        }

        private void DrawGeneralCategory()
        {
            DrawHeading(Tr("General"));

            // Reset (top right of the heading): puts the five switches below back to their defaults. Nothing else is touched.
            ConfigEntry<bool>?[] generalSwitches = { ConfigOpenOnStartup, ConfigBannerEnabled, ConfigOverlayEnabled, ConfigLauncherEnabled, ConfigColoredNames };
            bool switchesChanged = false;
            foreach (var entry in generalSwitches)
                if (entry != null && entry.DefaultValue is bool defaultOn && entry.Value != defaultOn) switchesChanged = true;
            Rect headingRect = GUILayoutUtility.GetLastRect();
            GUIStyle headingResetStyle = flatButtonStyle ?? GUI.skin.button;
            string headingResetLabel = Tr("Reset");
            float headingResetWidth = Mathf.Max(Sz(56f), headingResetStyle.CalcSize(new GUIContent(headingResetLabel)).x + 16f);
            bool headingWasEnabled = GUI.enabled;
            GUI.enabled = headingWasEnabled && switchesChanged;
            bool resetSwitches = GUI.Button(new Rect(headingRect.xMax - headingResetWidth, headingRect.y, headingResetWidth, headingRect.height), headingResetLabel, headingResetStyle);
            GUI.enabled = headingWasEnabled;
            if (resetSwitches)
            {
                foreach (var entry in generalSwitches)
                    if (entry != null && entry.DefaultValue is bool defaultOn) entry.Value = defaultOn;
            }

            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);

            bool openOnStartup = DrawCustomToggle(ConfigOpenOnStartup != null && ConfigOpenOnStartup.Value, Tr("Open on Startup"));
            if (ConfigOpenOnStartup != null) ConfigOpenOnStartup.Value = openOnStartup;

            GUILayout.Space(3);
            bool showBanner = DrawCustomToggle(ConfigBannerEnabled != null && ConfigBannerEnabled.Value, Tr("Show Warning Banner"));
            if (ConfigBannerEnabled != null) ConfigBannerEnabled.Value = showBanner;

            GUILayout.Space(3);
            bool showOverlay = DrawCustomToggle(ConfigOverlayEnabled != null && ConfigOverlayEnabled.Value, Tr("Show Player Overlay"));
            if (ConfigOverlayEnabled != null) ConfigOverlayEnabled.Value = showOverlay;

            GUILayout.Space(3);
            bool showLauncher = DrawCustomToggle(ConfigLauncherEnabled == null || ConfigLauncherEnabled.Value, Tr("Show Launcher Button"));
            if (ConfigLauncherEnabled != null) ConfigLauncherEnabled.Value = showLauncher;

            GUILayout.Space(3);
            bool coloredNames = DrawCustomToggle(ConfigColoredNames == null || ConfigColoredNames.Value, Tr("Colored Player Names"));
            if (ConfigColoredNames != null) ConfigColoredNames.Value = coloredNames;

            // Text size (it used to be on the Language page): the menu text from 100% to 200%.
            GUILayout.Space(6);
            GUILayout.Label(Tr("Text size"), MenuLabel);
            SearchMark("Text size");
            GUILayout.BeginHorizontal();
            float newTextScale = GUILayout.HorizontalSlider(TextScale, 1f, 2f, GUILayout.ExpandWidth(true));
            if (ConfigTextScale != null && Mathf.Abs(newTextScale - ConfigTextScale.Value) > 0.004f) ConfigTextScale.Value = Mathf.Round(newTextScale * 20f) / 20f;
            GUIStyle textValueStyle = SliderValueStyle();
            float textValueWidth = Mathf.Max(Sz(48f), textValueStyle.CalcSize(new GUIContent("100%")).x + 10f);
            GUILayout.Label(Mathf.RoundToInt(TextScale * 100f) + "%", textValueStyle, GUILayout.Width(textValueWidth), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = ConfigTextScale != null && Mathf.Abs(TextScale - 1f) > 0.001f;
            if (GUILayout.Button(Tr("Reset"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f))) && ConfigTextScale != null) ConfigTextScale.Value = 1f;
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.Space(3);
            if (GUILayout.Button(Tr("Reset overlay position"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                ResetOverlayPosition();
            SearchMark("Reset overlay position");
            GUILayout.Label(Tr("Drag the overlay while this menu is open to move it."), MenuLabel);

            GUILayout.Space(3);
            if (GUILayout.Button(Tr("Reset launcher position"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                ResetLauncherPosition();
            SearchMark("Reset launcher position");
            GUILayout.Label(Tr("Drag the launcher box to move it; it is shown while this menu is closed."), MenuLabel);

            GUILayout.EndVertical();
        }

        private void DrawKeybindsCategory()
        {
            DrawHeading(Tr("Keybinds"));
            keyLabelWidth = LabelColumnWidth(Tr("Menu"), Tr("Banner"), Tr("Overlay"), Tr("Launcher"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);

            // Every row: the key, Clear (no key) and Reset (back to the default). The menu key can only be cleared while the
            // launcher box is on, because the box is then the other way to open the menu.
            bool toggleWasListening = isListeningForKey;
            bool launcherOn = ConfigLauncherEnabled == null || ConfigLauncherEnabled.Value;
            DrawOverlayKeyRow(Tr("Menu"), ConfigToggleKey, ref isListeningForKey, ref listeningBannerKey, launcherOn);
            if (isListeningForKey && !toggleWasListening) { listeningBannerKey = false; listeningOverlayKey = false; listeningLauncherKey = false; }

            int listeningBefore = listeningBannerKey ? 1 : listeningOverlayKey ? 2 : listeningLauncherKey ? 3 : 0;
            GUILayout.Space(3);
            DrawOverlayKeyRow(Tr("Banner"), ConfigBannerKey, ref listeningBannerKey, ref listeningOverlayKey);
            GUILayout.Space(3);
            DrawOverlayKeyRow(Tr("Overlay"), ConfigOverlayKey, ref listeningOverlayKey, ref listeningBannerKey);
            GUILayout.Space(3);
            DrawOverlayKeyRow(Tr("Launcher"), ConfigLauncherKey, ref listeningLauncherKey, ref listeningOverlayKey);
            // Only one key capture at a time: the row that was just clicked wins.
            int listeningAfter = (listeningBannerKey ? 1 : 0) + (listeningOverlayKey ? 1 : 0) + (listeningLauncherKey ? 1 : 0);
            if (listeningAfter > 1)
            {
                bool keepBanner = listeningBannerKey && listeningBefore != 1;
                bool keepOverlay = !keepBanner && listeningOverlayKey && listeningBefore != 2;
                bool keepLauncher = !keepBanner && !keepOverlay && listeningLauncherKey;
                listeningBannerKey = keepBanner;
                listeningOverlayKey = keepOverlay;
                listeningLauncherKey = keepLauncher;
            }
            if (isListeningForKey && toggleWasListening && (listeningBannerKey || listeningOverlayKey || listeningLauncherKey)) isListeningForKey = false;

            GUILayout.EndVertical();
        }

        private void DrawProtectionCategory()
        {
            DrawHeading(Tr("Protection Rules"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            bool shield = DrawCustomToggle(ConfigShieldEnabled != null && ConfigShieldEnabled.Value, Tr("RPC Shield"));
            if (ConfigShieldEnabled != null) ConfigShieldEnabled.Value = shield;

            bool antiFling = DrawCustomToggle(ConfigAntiFlingEnabled != null && ConfigAntiFlingEnabled.Value, Tr("Anti-Fling Guard"));
            if (ConfigAntiFlingEnabled != null) ConfigAntiFlingEnabled.Value = antiFling;

            GUILayout.EndVertical();
        }

        // Chip buttons that fit their text, wrapped onto more rows when a row is full (maxPerRow caps the count per row).
        // Returns the index of the clicked chip, or -1.
        private static int DrawChipFlow(string[] texts, int active, float available, int maxPerRow)
        {
            int clicked = -1;
            GUIStyle idle = chipStyle ?? GUI.skin.button, on = chipActiveStyle ?? GUI.skin.button;
            float used = 0f;
            int inRow = 0;
            bool open = false;
            for (int i = 0; i < texts.Length; i++)
            {
                GUIStyle style = i == active ? on : idle;
                float width = style.CalcSize(new GUIContent(texts[i])).x + 8f;
                if (open && (used + width > available || inRow >= maxPerRow)) { GUILayout.EndHorizontal(); open = false; used = 0f; inRow = 0; }
                if (!open) { GUILayout.BeginHorizontal(); open = true; }
                if (GUILayout.Button(texts[i], style, GUILayout.MinHeight(Sz(22f)))) clicked = i;
                used += width + 6f;
                inRow++;
            }
            if (open) GUILayout.EndHorizontal();
            return clicked;
        }

        // The colour targets of one group (Menu, Banner, Overlay) in [first, last): on one row with the group name when it
        // fits, otherwise the name on its own line and the buttons wrapped below it.
        private void DrawPickerTargetRow(string group, int first, int last)
        {
            var names = new string[last - first];
            for (int i = first; i < last; i++)
            {
                string shortName = PickerTargetNames[i];
                if (shortName.StartsWith(group + " ", StringComparison.Ordinal)) shortName = shortName.Substring(group.Length + 1);
                names[i - first] = Tr(shortName);
            }
            string groupLabel = Tr(group);
            float available = windowRect.width - 110f;
            float labelWidth = Mathf.Max(Sz(70f), MenuLabel.CalcSize(new GUIContent(groupLabel)).x + 10f);
            float chipsWidth = 0f;
            foreach (string name in names) chipsWidth += (chipStyle ?? GUI.skin.button).CalcSize(new GUIContent(name)).x + 14f;
            bool inline = labelWidth + chipsWidth <= available;

            int clicked;
            if (inline)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(groupLabel, MenuLabel, GUILayout.Width(labelWidth), GUILayout.MinHeight(Sz(22f)));
                clicked = DrawChipFlow(names, pickerTarget - first, available - labelWidth, names.Length);
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label(groupLabel, MenuLabel);
                clicked = DrawChipFlow(names, pickerTarget - first, available, names.Length);
            }
            if (clicked >= 0 && pickerTarget != first + clicked)
            {
                pickerTarget = first + clicked;
                SyncPickerFromSelectedColor();
            }
        }

        private void DrawColorPickerCategory()
        {
            DrawHeading(Tr("Customize"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);

            // UI size: how large the menu windows, banner, overlay and launcher box are (the text size slider is on the Language page).
            DrawUISize();

            GUILayout.Space(10);   // the Reset button row of Corner Roundness is taller, so this matches the gap below it
            DrawCornerRoundness();

            DrawOpacityControls();

            GUILayout.Space(14);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Tr("Color Picker: choose what to color"), MenuLabel);
            SearchMark("Color Picker");
            GUILayout.FlexibleSpace();
            DrawPickerModeButton();
            GUILayout.EndHorizontal();
            DrawPickerTargetBar();
            // The effect of the chosen color sits right under the lists, above the picker (it used to be below the picker).
            if (EffectSlot(pickerTarget) != null) DrawColorEffectControls(pickerTarget);
            ApplySwatchMode();
            ApplyPickerShape();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Tr("Editing: {0}", TrPlain(PickerTargetNames[pickerTarget])), MenuLabel);
            GUILayout.FlexibleSpace();
            if (!SwatchesShown)
            {
                DrawPickerShapeButton();
                GUILayout.Space(4);
            }
            DrawSwatchModeButton();
            GUILayout.EndHorizontal();

            DrawThemeColorPicker();

            GUILayout.EndVertical();
        }

        // One keybind row: click to bind (the next key press is stored), "Clear" sets it to no key, "Reset" puts the default back.
        private static void DrawOverlayKeyRow(string label, ConfigEntry<KeyCode>? entry, ref bool listening, ref bool otherListening, bool canClear = true)
        {
            if (entry == null) return;
            GUIStyle buttonStyle = flatButtonStyle ?? GUI.skin.button;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, MenuLabel, GUILayout.Width(keyLabelWidth));
            string text = listening ? Tr("Press a key...") : (entry.Value == KeyCode.None ? Tr("None") : entry.Value.ToString());
            if (GUILayout.Button(text, buttonStyle, GUILayout.MinWidth(Sz(110f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
            {
                listening = !listening;
                if (listening) otherListening = false;
            }
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && canClear && entry.Value != KeyCode.None;
            if (GUILayout.Button(Tr("Clear"), buttonStyle, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
            {
                entry.Value = KeyCode.None;
                listening = false;
            }
            GUI.enabled = wasEnabled && entry.DefaultValue is KeyCode defaultKey && entry.Value != defaultKey;
            if (GUILayout.Button(Tr("Reset"), buttonStyle, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
            {
                if (entry.DefaultValue is KeyCode resetKey) entry.Value = resetKey;
                listening = false;
            }
            GUI.enabled = wasEnabled;
            GUILayout.EndHorizontal();
            SearchMark(label);
        }

        private static float sliderLabelWidth = 130f;
        private static float keyLabelWidth = 130f;

        // One label column width for a group of rows, so the sliders and buttons line up: wide enough for the longest
        // translated label, but never more than 45% of the window (longer labels wrap to a second line).
        private float LabelColumnWidth(params string[] labels) => Mathf.Min(WidestLabel(labels), windowRect.width * 0.45f);

        private static float WidestLabel(string[] labels)
        {
            GUIStyle style = MenuLabel;
            float widest = Sz(130f);
            foreach (string text in labels) widest = Mathf.Max(widest, style.CalcSize(new GUIContent(text)).x + 12f);
            return widest;
        }

        // When the longest label plus the slider, value and Reset button do not fit on one line, every slider row puts
        // its label on its own line above the slider.
        private static bool sliderStacked;

        private static GUIStyle? sliderLabelStyle;
        private static GUIStyle? sliderValueStyle;
        private static GUIStyle? sliderValueSource;
        private static int sliderValueFontSize = -1;

        // The "100%" button uses the flat button look but never wraps: the shared style wraps long translated text, which split
        // "100%" over two lines and cut it off. Rebuilt only when the source style or its font size changes (UI scale, language).
        private static GUIStyle SliderValueStyle()
        {
            GUIStyle source = flatButtonStyle ?? GUI.skin.button;
            if (sliderValueStyle == null || sliderValueSource != source || sliderValueFontSize != source.fontSize ||
                (source.normal.background != null && sliderValueStyle.normal.background == null))
            {
                sliderValueSource = source;
                sliderValueFontSize = source.fontSize;
                sliderValueStyle = new GUIStyle(source) { wordWrap = false, clipping = TextClipping.Overflow, alignment = TextAnchor.MiddleCenter };
            }
            return sliderValueStyle;
        }
        private static string? sliderEditKey;
        private static string sliderEditBuffer = string.Empty;
        private static int sliderEditStartFrame;
        private const string SliderEditControl = "BswSliderValueEdit";

        // One slider row used by every opacity setting so they all line up:
        // slider | value (click it to type a number) | Reset (back to the default). The label is not shown: the list above names the setting.
        private static float DrawSliderRow(string label, float value, float min, float max, float defaultValue)
        {
            if (sliderLabelStyle == null)
                sliderLabelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = true, richText = false };

            float result = value;
            sliderLabelStyle.wordWrap = false;
            GUILayout.BeginHorizontal(GUILayout.MinHeight(Sz(22f)));
            GUILayout.BeginVertical(GUILayout.MinHeight(Sz(22f)));
            GUILayout.Space(6);
            result = GUILayout.HorizontalSlider(result, min, max, GUILayout.ExpandWidth(true));
            GUILayout.EndVertical();

            int percent = Mathf.RoundToInt(result * 100f);
            GUIStyle valueStyle = SliderValueStyle();
            float valueWidth = Mathf.Max(Sz(48f), valueStyle.CalcSize(new GUIContent("100%")).x + 10f);
            if (sliderEditKey == label)
            {
                GUI.SetNextControlName(SliderEditControl);
                sliderEditBuffer = TrackedTextField(sliderEditBuffer, 4, MenuField, GUILayout.Width(valueWidth), GUILayout.MinHeight(Sz(22f)));
                if (Time.frameCount <= sliderEditStartFrame + 1) GUI.FocusControl(SliderEditControl);

                Event e = Event.current;
                bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
                bool escape = e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape;
                bool lostFocus = e.type == EventType.Repaint && Time.frameCount > sliderEditStartFrame + 2 && GUI.GetNameOfFocusedControl() != SliderEditControl;
                if (enter || escape || lostFocus)
                {
                    if (!escape && int.TryParse(sliderEditBuffer.Replace("%", string.Empty).Trim(), out int typed))
                        result = Mathf.Clamp(typed / 100f, min, max);
                    sliderEditKey = null;
                    if (enter || escape) e.Use();
                }
            }
            else if (GUILayout.Button($"{percent}%", valueStyle, GUILayout.Width(valueWidth), GUILayout.MinHeight(Sz(22f))))
            {
                sliderEditKey = label;
                sliderEditBuffer = percent.ToString();
                sliderEditStartFrame = Time.frameCount;
            }

            // Greyed out (and dark) while the value already is the default, like the other Reset buttons.
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && Mathf.Abs(result - defaultValue) > 0.004f;
            bool resetPressed = GUILayout.Button(Tr("Reset"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f)));
            GUI.enabled = wasEnabled;
            if (resetPressed)
            {
                result = defaultValue;
                sliderEditKey = null;
            }
            GUILayout.EndHorizontal();
            SearchMark(label);
            GUILayout.Space(2);
            return result;
        }

        private static void DrawOpacitySlider(string label, ConfigEntry<float>? entry, float min)
        {
            if (entry == null) return;
            float defaultValue = entry.DefaultValue is float d ? d : 1f;
            float value = DrawSliderRow(label, entry.Value, min, 1f, defaultValue);
            if (!Mathf.Approximately(value, entry.Value)) entry.Value = value;
        }

        // Extra detectors (movement, voice, shoving). All are on by default; each can be switched off here.
        private void DrawExtraDetectorSettings()
        {
            GUILayout.Space(4);
            DrawHeading(Tr("Extra Detectors"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);

            bool master = DrawCustomToggle(ConfigExtraDetectors != null && ConfigExtraDetectors.Value, Tr("Enable Extra Detectors"));
            if (ConfigExtraDetectors != null) ConfigExtraDetectors.Value = master;

            if (master)
            {
                GUILayout.Space(3);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(Tr("Enable all"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                {
                    foreach (ConfigEntry<bool> entry in ConfigDetectors.Values) entry.Value = true;
                    foreach (ConfigEntry<bool> entry in ConfigOriginalEnabled.Values) entry.Value = true;
                }
                if (GUILayout.Button(Tr("Disable all"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                {
                    foreach (ConfigEntry<bool> entry in ConfigDetectors.Values) entry.Value = false;
                    foreach (ConfigEntry<bool> entry in ConfigOriginalEnabled.Values) entry.Value = false;
                }
                if (GUILayout.Button(Tr("Test banner"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                {
                    ShowNoticeBanner("Test warning\nThe banner works. Detectors only watch other players.");
                }
                GUILayout.EndHorizontal();
                SearchMark("Enable all");
                SearchMark("Disable all");
                SearchMark("Test banner");
                GUILayout.Space(3);
                foreach (string id in Detectors.ExtraDetectorCatalog.Implemented)
                {
                    if (!ConfigDetectors.TryGetValue(id, out ConfigEntry<bool>? entry) || entry == null) continue;
                    string label = Tr("{0} ({1})", TrPlain(Detectors.DetectorIds.DisplayName(id)), TrPlain(Detectors.DetectorIds.Reliability(id)));
                    bool value = DrawCustomToggle(entry.Value, label);
                    if (value != entry.Value) entry.Value = value;
                }
            }

            // The original checks have the same switches as the extra detectors (they do not depend on the master switch).
            GUILayout.Space(6);
            GUILayout.Label(Tr("Original checks"), MenuLabel);
            SearchMark("Original checks");
            foreach (OriginalCheck check in OriginalChecks)
            {
                if (!ConfigOriginalEnabled.TryGetValue(check.Key, out ConfigEntry<bool>? originalEntry) || originalEntry == null) continue;
                bool originalValue = DrawCustomToggle(originalEntry.Value, Tr(check.Name));
                if (originalValue != originalEntry.Value) originalEntry.Value = originalValue;
            }
            GUILayout.EndVertical();
        }
    }
}
