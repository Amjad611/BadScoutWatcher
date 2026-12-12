using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // Settings > "Config" button (next to Language): a page inside the menu, like the other Color & Settings categories, with one category
        // button per config section of this plugin. It edits the mod's own BepInEx config entries in the game, so ModConfig is not needed for
        // that. Values are written through ConfigEntryBase.BoxedValue, so every SettingChanged handler and the config file behave exactly as
        // when the value is changed anywhere else. Colors have their own editor (the Color Picker) and are not listed here.
        private const int ConfigPageIndex = 2; // currentPage value of the config page (0 = Lobby Watch, 1 = Color & Settings)
        private static int configSection;
        private static List<KeyValuePair<string, List<ConfigEntryBase>>>? configSections;
        private static readonly Dictionary<ConfigEntryBase, string[]> configBuffers = new Dictionary<ConfigEntryBase, string[]>();
        private static ConfigEntryBase? configListening;
        private static readonly SlidingTabsState configTabs = new SlidingTabsState(() => ConfigConfigTabsAsList);
        private static bool configResetArmed; // "Reset category" was pressed once and waits for a second press
        private static float configResetArmedUntil; // the pending reset cancels itself at this time (Time.realtimeSinceStartup)
        private const float ConfigResetConfirmSeconds = 2f;

        // Drawn on the Color & Settings page and the config page; x is the right edge of the Language button. It switches between the two.
        private void DrawConfigButton(Rect titleRow, float x)
        {
            if (currentPage != ConfigPageIndex) { configListening = null; configResetArmed = false; }
            if (currentPage == 0) return;
            bool open = currentPage == ConfigPageIndex;
            GUIStyle style = (open ? languagePillOpenStyle : languagePillStyle) ?? GUI.skin.button;
            string label = Tr("Config");
            float width = Mathf.Max(80f, style.CalcSize(new GUIContent(label)).x + 4f);
            float height = Sz(ModButtonHeight);
            Rect rect = new Rect(x + 8f, titleRow.y + 2f + (titleRow.height - height) * 0.5f, width, height);
            if (GUI.Button(rect, label, style))
            {
                currentPage = open ? 1 : ConfigPageIndex;
                scrollPos = Vector2.zero;
                configListening = null;
            }
        }

        private static bool IsEditableConfig(Type type) =>
            type == typeof(bool) || type == typeof(int) || type == typeof(float) || type == typeof(string) || type == typeof(KeyCode);

        private List<KeyValuePair<string, List<ConfigEntryBase>>> ConfigSections()
        {
            if (configSections != null) return configSections;
            var order = new List<string>();
            var map = new Dictionary<string, List<ConfigEntryBase>>();
            foreach (ConfigDefinition definition in Config.Keys.ToList())
            {
                ConfigEntryBase entry = Config[definition];
                if (!IsEditableConfig(entry.SettingType)) continue;
                if (!map.TryGetValue(definition.Section, out List<ConfigEntryBase>? list))
                {
                    list = new List<ConfigEntryBase>();
                    map[definition.Section] = list;
                    order.Add(definition.Section);
                }
                list.Add(entry);
            }
            configSections = order.Select(s => new KeyValuePair<string, List<ConfigEntryBase>>(s, map[s])).ToList();
            return configSections;
        }

        // Scroll position, row rectangle and list state of one set of category buttons (the config page and Color & Settings each have one).
        private sealed class SlidingTabsState
        {
            public SlidingTabsState(Func<ConfigEntry<bool>?> modeEntry) { ModeEntry = modeEntry; }
            public readonly Func<ConfigEntry<bool>?> ModeEntry; // where this set of buttons saves its layout (sideways or list), independent of the other set
            public Vector2 Scroll;
            public Rect Row;
            public bool ListOpen;        // list mode only: the list of all categories is expanded
            public bool TogglePending;   // open / close the list at the next Layout event, so the number of controls never changes in the middle of one pass
            public bool ClosePending;    // a click outside the list: close it at the next Layout event
            public bool ModePending;     // switch between the sideways row and the list at the next Layout event
            public Vector2 ListScroll;
            public Rect Bar;             // the bar with the mode button, window-local, from the last repaint: the dropdown opens under it
            public string[] Names = new string[0];
            public int Active;
            public float[] Widths = new float[0];
            public float RowHeight = 26f;
            public int Picked = -1;      // category chosen in the dropdown window, handed to the next DrawSlidingTabs call
        }
        private const int TabDropdownWindowId = 8894;
        private static SlidingTabsState? tabDropdownState;

        // Category buttons with two layouts, chosen with the button at the right end (saved per set of buttons, see ModeEntry):
        //  - sideways: one row that slides (arrow buttons or the mouse wheel over the row), so many categories fit in little space;
        //  - list: a bar with the current category that opens a list of every category from top to bottom. The list is its own small
        //    window drawn over the page (DrawTabDropdown), so it never pushes the page down; it vanishes when a category is chosen and
        //    opens again by clicking the bar.
        // Returns the clicked category, or -1.
        private static int DrawSlidingTabs(string[] names, int active, SlidingTabsState state)
        {
            int clicked = -1;
            Event e = Event.current;
            if (state.Picked >= 0) { clicked = state.Picked; state.Picked = -1; }
            ConfigEntry<bool>? modeEntry = state.ModeEntry();
            bool asList = modeEntry != null && modeEntry.Value;
            if (e.type == EventType.Layout)
            {
                if (state.ClosePending)
                {
                    state.ClosePending = false;
                    state.ListOpen = false;
                }
                if (state.ModePending)
                {
                    state.ModePending = false;
                    state.TogglePending = false;
                    if (modeEntry != null) modeEntry.Value = !asList;
                    asList = !asList;
                    state.ListOpen = false; // the list starts closed, also when the layout is switched; the bar opens it
                }
                else if (state.TogglePending)
                {
                    state.TogglePending = false;
                    state.ListOpen = !state.ListOpen;
                }
            }
            if (!asList && e.type == EventType.ScrollWheel && state.Row.Contains(e.mousePosition))
            {
                state.Scroll.x += (e.delta.y + e.delta.x) * Sz(40f);
                e.Use();
            }
            float rowHeight = Sz(26f);
            var widths = new float[names.Length];
            for (int i = 0; i < names.Length; i++) widths[i] = (chipStyle ?? GUI.skin.button).CalcSize(new GUIContent(names[i])).x + Sz(24f);
            int shownActive = Mathf.Clamp(active, 0, Mathf.Max(0, names.Length - 1));
            state.Names = names;
            state.Active = active;
            state.Widths = widths;
            state.RowHeight = rowHeight;

            GUIStyle modeStyle = chipStyle ?? GUI.skin.button;
            string modeLabel = asList ? Tr("Slide") : Tr("List");
            float modeWidth = modeStyle.CalcSize(new GUIContent(modeLabel)).x + Sz(24f);
            if (asList)
            {
                // The bar and the mode button are placed by hand inside one rectangle, so they sit side by side with the same height and
                // spacing and can never overlap, whatever the text size or language.
                state.Row = Rect.zero;
                Rect area = GUILayoutUtility.GetRect(1f, rowHeight + 6f, GUILayout.ExpandWidth(true));
                float gap = 4f;
                Rect barRect = new Rect(area.x + 2f, area.y + 3f, Mathf.Max(20f, area.width - modeWidth - gap - 4f), rowHeight);
                Rect modeRect = new Rect(barRect.xMax + gap, barRect.y, modeWidth, rowHeight);
                string barLabel = (state.ListOpen ? "\u25B2 " : "\u25BC ") + (names.Length > 0 ? names[shownActive] : "");
                if (GUI.Button(barRect, barLabel, chipActiveStyle ?? GUI.skin.button)) state.TogglePending = true;
                if (GUI.Button(modeRect, modeLabel, modeStyle)) state.ModePending = true;
                if (e.type == EventType.Repaint) state.Bar = area;
            }
            else
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("<", flatButtonStyle ?? GUI.skin.button, GUILayout.Width(Sz(26f)), GUILayout.Height(rowHeight)))
                    state.Scroll.x -= Sz(180f);
                state.Scroll = GUILayout.BeginScrollView(state.Scroll, true, false, GUIStyle.none, GUIStyle.none, GUILayout.Height(rowHeight + 2f));
                GUILayout.BeginHorizontal();
                for (int i = 0; i < names.Length; i++)
                {
                    GUIStyle style = (i == active ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
                    if (GUILayout.Button(names[i], style, GUILayout.Width(widths[i]), GUILayout.Height(rowHeight))) clicked = i;
                }
                GUILayout.EndHorizontal();
                GUILayout.EndScrollView();
                if (e.type == EventType.Repaint) state.Row = GUILayoutUtility.GetLastRect();
                if (GUILayout.Button(">", flatButtonStyle ?? GUI.skin.button, GUILayout.Width(Sz(26f)), GUILayout.Height(rowHeight)))
                    state.Scroll.x += Sz(180f);
                if (GUILayout.Button(modeLabel, modeStyle, GUILayout.Width(modeWidth), GUILayout.Height(rowHeight)))
                    state.ModePending = true;
                GUILayout.EndHorizontal();
                if (e.type == EventType.Repaint) state.Bar = GUILayoutUtility.GetLastRect();
            }
            return clicked;
        }

        // The list of all categories (list layout), drawn as a window over the page. Called from OnGUI after the menu window, so it is on top
        // and gets the mouse first. The chosen category is handed back through state.Picked.
        private void DrawTabDropdown()
        {
            SlidingTabsState? state = currentPage == 1 ? settingsTabs : currentPage == ConfigPageIndex ? configTabs : null;
            ConfigEntry<bool>? modeEntry = state?.ModeEntry();
            if (state == null || modeEntry == null || !modeEntry.Value || !state.ListOpen) return;
            if (state.Names.Length == 0 || state.Bar.width < 1f) return;
            float height = Mathf.Min(state.Names.Length * (state.RowHeight + 3f) + Sz(16f), Sz(260f));
            Rect rect = new Rect(windowRect.x + state.Bar.x, windowRect.y + state.Bar.yMax + 2f, state.Bar.width, height);
            rect.height = Mathf.Max(Sz(60f), Mathf.Min(rect.height, Screen.height - rect.y - 4f));
            tabDropdownState = state;

            // A click anywhere outside the list (and outside the bar, which opens and closes it itself) closes it. The click still goes on to
            // whatever was clicked.
            if (EscapePressed()) state.ClosePending = true;
            else if (MousePressed(out Vector2 click) && !rect.Contains(click))
            {
                Rect barScreen = new Rect(windowRect.x + state.Bar.x, windowRect.y + state.Bar.y, state.Bar.width, state.Bar.height);
                if (!barScreen.Contains(click)) state.ClosePending = true;
            }
            GUI.Window(TabDropdownWindowId, rect, DrawTabDropdownContent, GUIContent.none, windowStyle ?? GUI.skin.window);
            GUI.BringWindowToFront(TabDropdownWindowId);
        }

        private void DrawTabDropdownContent(int windowId)
        {
            SlidingTabsState? state = tabDropdownState;
            if (state == null) return;
            state.ListScroll = GUILayout.BeginScrollView(state.ListScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            for (int i = 0; i < state.Names.Length; i++)
            {
                GUIStyle style = (i == state.Active ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
                if (GUILayout.Button(state.Names[i], style, GUILayout.ExpandWidth(true), GUILayout.Height(state.RowHeight)))
                {
                    state.Picked = i;
                    state.TogglePending = true; // the list vanishes once a category is chosen
                    float before = 0f;
                    for (int k = 0; k < i && k < state.Widths.Length; k++) before += state.Widths[k] + 4f;
                    state.Scroll.x = Mathf.Max(0f, before - Sz(40f)); // the sideways row will show the chosen category when switched back
                }
            }
            GUILayout.EndScrollView();
        }

        private void DrawConfigPage()
        {
            List<KeyValuePair<string, List<ConfigEntryBase>>> sections = ConfigSections();
            if (sections.Count == 0)
            {
                GUILayout.Label(Tr("No config entries found."), MenuLabel);
                return;
            }
            if (configSection >= sections.Count) configSection = 0;
            string configQuery = DrawSearchBar();
            if (configQuery.Length > 0)
            {
                configTabs.ListOpen = false;
                scrollPos = GUILayout.BeginScrollView(scrollPos, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
                SearchScrollStart();
                DrawSearchResults(configQuery);
                GUILayout.EndScrollView();
                return;
            }
            string[] names = sections.Select(s => s.Key).ToArray();
            int click = DrawSlidingTabs(names, configSection, configTabs);
            if (click >= 0 && click != configSection)
            {
                configSection = click;
                scrollPos = Vector2.zero;
                configListening = null;
                configResetArmed = false;
            }
            GUILayout.Space(4);

            scrollPos = GUILayout.BeginScrollView(scrollPos, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            SearchScrollStart();
            DrawHeading(sections[configSection].Key);
            List<ConfigEntryBase> entries = sections[configSection].Value;

            // Reset every setting of this category to its default. It needs a second press, because some settings do something when changed.
            int changedCount = entries.Count(entry => !Equals(entry.BoxedValue, entry.DefaultValue));
            if (changedCount == 0 || (configResetArmed && Time.realtimeSinceStartup > configResetArmedUntil)) configResetArmed = false;
            GUI.enabled = changedCount > 0;
            string resetLabel = configResetArmed ? Tr("Click again to reset {0} setting(s)", changedCount) : Tr("Reset category");
            if (GUILayout.Button(resetLabel, flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(22f))))
            {
                if (configResetArmed)
                {
                    foreach (ConfigEntryBase entry in entries)
                        if (!Equals(entry.BoxedValue, entry.DefaultValue)) SetConfigValue(entry, entry.DefaultValue);
                    configBuffers.Clear();
                    configListening = null;
                    configResetArmed = false;
                }
                else
                {
                    configResetArmed = true;
                    configResetArmedUntil = Time.realtimeSinceStartup + ConfigResetConfirmSeconds;
                }
            }
            GUI.enabled = true;
            GUILayout.Space(3);

            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) GUILayout.Space(4);
                DrawConfigEntry(entries[i]);
            }
            GUILayout.EndVertical();
            GUILayout.Space(3);
            GUILayout.Label(Tr("Every change is saved to the config file right away. Colors are edited in the Color Picker."), modLineStyle ?? MenuLabel);
            GUILayout.EndScrollView();
        }

        private static void SetConfigValue(ConfigEntryBase entry, object value)
        {
            try { entry.BoxedValue = value; }
            catch (Exception ex) { Debug.LogWarning($"[BadScoutWatcher] Could not change {entry.Definition.Section}/{entry.Definition.Key}: {ex.Message}"); }
        }

        // The text typed in a field is kept while the value it parses to is the one being shown; it is reset when the value changes elsewhere.
        private static string ConfigBuffer(ConfigEntryBase entry, string shown)
        {
            if (!configBuffers.TryGetValue(entry, out string[]? b) || b[1] != shown)
            {
                b = new[] { shown, shown };
                configBuffers[entry] = b;
            }
            return b[0];
        }

        private static void ConfigBufferEdited(ConfigEntryBase entry, string text, string shownAfter)
        {
            configBuffers[entry] = new[] { text, shownAfter };
        }

        private void DrawConfigEntry(ConfigEntryBase entry)
        {
            Type type = entry.SettingType;
            string key = entry.Definition.Key;
            GUILayout.BeginVertical();
            bool changed = !Equals(entry.BoxedValue, entry.DefaultValue);
            Color previous = GUI.color;

            if (type == typeof(bool))
            {
                GUILayout.BeginHorizontal();
                bool value = (bool)entry.BoxedValue;
                bool edited = DrawCustomToggle(value, key);
                if (edited != value) SetConfigValue(entry, edited);
                GUILayout.FlexibleSpace();
                DrawConfigReset(entry, changed);
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(key, MenuLabel);
                GUILayout.FlexibleSpace();
                DrawConfigReset(entry, changed);
                GUILayout.EndHorizontal();

                if (type == typeof(int)) DrawConfigInt(entry);
                else if (type == typeof(float)) DrawConfigFloat(entry);
                else if (type == typeof(string)) DrawConfigString(entry);
                else if (type == typeof(KeyCode)) DrawConfigKey(entry);
            }

            GUI.color = previous;
            string description = entry.Description?.Description ?? "";
            if (description.Length > 0) GUILayout.Label(description, modLineStyle ?? MenuLabel);
            GUILayout.EndVertical();
            SearchMarkConfig(entry);
        }

        private static void DrawConfigReset(ConfigEntryBase entry, bool changed)
        {
            // Always shown, greyed out while the setting already has its default value.
            GUI.enabled = changed;
            if (GUILayout.Button(Tr("Reset"), flatButtonStyle ?? GUI.skin.button, GUILayout.Width(Sz(56f)), GUILayout.MinHeight(Sz(20f))))
            {
                SetConfigValue(entry, entry.DefaultValue);
                configBuffers.Remove(entry);
                configListening = null;
                configResetArmed = false;
            }
            GUI.enabled = true;
        }

        private static void DrawConfigInt(ConfigEntryBase entry)
        {
            int current = (int)entry.BoxedValue;
            AcceptableValueRange<int>? range = entry.Description?.AcceptableValues as AcceptableValueRange<int>;
            GUILayout.BeginHorizontal();
            if (range != null)
            {
                int slid = Mathf.RoundToInt(GUILayout.HorizontalSlider(current, range.MinValue, range.MaxValue, GUILayout.ExpandWidth(true)));
                if (slid != current) { SetConfigValue(entry, slid); current = slid; }
            }
            string shown = current.ToString(CultureInfo.InvariantCulture);
            string text = TrackedTextField(ConfigBuffer(entry, shown), MenuField, GUILayout.Width(Sz(70f)));
            GUILayout.EndHorizontal();
            if (text != configBuffers[entry][0])
            {
                string after = shown;
                if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    if (range != null) parsed = Mathf.Clamp(parsed, range.MinValue, range.MaxValue);
                    if (parsed != current) SetConfigValue(entry, parsed);
                    after = ((int)entry.BoxedValue).ToString(CultureInfo.InvariantCulture);
                }
                ConfigBufferEdited(entry, text, after);
            }
        }

        private static void DrawConfigFloat(ConfigEntryBase entry)
        {
            float current = (float)entry.BoxedValue;
            AcceptableValueRange<float>? range = entry.Description?.AcceptableValues as AcceptableValueRange<float>;
            GUILayout.BeginHorizontal();
            if (range != null)
            {
                float slid = GUILayout.HorizontalSlider(current, range.MinValue, range.MaxValue, GUILayout.ExpandWidth(true));
                slid = Mathf.Round(slid * 100f) / 100f;
                if (Mathf.Abs(slid - current) > 0.004f) { SetConfigValue(entry, slid); current = slid; }
            }
            string shown = current.ToString("0.###", CultureInfo.InvariantCulture);
            string text = TrackedTextField(ConfigBuffer(entry, shown), MenuField, GUILayout.Width(Sz(70f)));
            GUILayout.EndHorizontal();
            if (text != configBuffers[entry][0])
            {
                string after = shown;
                if (float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    if (range != null) parsed = Mathf.Clamp(parsed, range.MinValue, range.MaxValue);
                    if (Mathf.Abs(parsed - current) > 0.0001f) SetConfigValue(entry, parsed);
                    after = ((float)entry.BoxedValue).ToString("0.###", CultureInfo.InvariantCulture);
                }
                ConfigBufferEdited(entry, text, after);
            }
        }

        private void DrawConfigString(ConfigEntryBase entry)
        {
            string current = (string)entry.BoxedValue ?? "";
            string[]? choices = null;
            object? allowed = entry.Description?.AcceptableValues;
            if (allowed != null)
                choices = allowed.GetType().GetProperty("AcceptableValues")?.GetValue(allowed, null) as string[];
            if (choices != null && choices.Length > 0)
            {
                int click = DrawChipFlow(choices, Array.IndexOf(choices, current), windowRect.width - 90f, 3);
                if (click >= 0 && choices[click] != current) SetConfigValue(entry, choices[click]);
                return;
            }
            string text = TrackedTextField(current, MenuField, GUILayout.ExpandWidth(true));
            if (text != current) SetConfigValue(entry, text);
        }

        private void DrawConfigKey(ConfigEntryBase entry)
        {
            bool listening = ReferenceEquals(configListening, entry);
            if (listening)
            {
                Event e = Event.current;
                if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None)
                {
                    if (e.keyCode == KeyCode.Backspace) SetConfigValue(entry, KeyCode.None);
                    else if (e.keyCode != KeyCode.Escape) SetConfigValue(entry, e.keyCode);
                    configListening = null;
                    listening = false;
                    e.Use();
                }
            }
            string label = listening ? Tr("Press a key... (Esc cancels, Backspace clears)") : ((KeyCode)entry.BoxedValue).ToString();
            if (GUILayout.Button(label, flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(22f))))
            {
                configListening = listening ? null : entry;
                if (configListening != null) { isListeningForKey = false; listeningBannerKey = false; listeningOverlayKey = false; listeningLauncherKey = false; }
            }
        }
    }
}
