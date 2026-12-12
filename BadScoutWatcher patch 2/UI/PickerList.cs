using System;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // The Color Picker's "what to color" choice: one row per category (Menu, Banner, Overlay, Launcher):
        //   name tag | a list of the colors of that category | Reset (the chosen color) | Reset all (every color of the category)
        // The list is a bar that opens a floating list over the page (like the category lists); a click outside it closes it. A choice with
        // only two (or one) options is not worth a list: its buttons are shown next to each other instead. The Launcher and the Lists have one color, so
        // their row is just a button and one Reset.
        private const int PickerListWindowIdFirst = 8896; // 8896, 8897, 8898: Menu, Banner, Overlay
        private static readonly string[] PickerGroups = { "Menu", "Banner", "Overlay", "Launcher" };
        private static readonly int[] PickerGroupFirst = { 0, 5, 9, 12, 13 }; // first target of each group, then the end
        private static readonly int[] pickerGroupChoice = { 0, 0, 0, 0, 0 };     // the color chosen in each group's list (index inside the group)

        private sealed class ChoiceListState
        {
            public bool Open;
            public bool ClosePending;   // a click outside the list: close it at the next Layout event
            public Vector2 Anchor;      // screen position under the bar
            public float BarTop;        // screen y of the bar's top edge (the list opens upward when there is no room below)
            public float Width;
            public Vector2 Scroll;
            public int Picked = -1;     // chosen entry, applied at the next Layout event
        }

        private static readonly ChoiceListState[] pickerLists =
            { new ChoiceListState(), new ChoiceListState(), new ChoiceListState(), new ChoiceListState(), new ChoiceListState() };

        private static bool pickerResetAllArmed;
        private static int pickerResetAllGroup = -1;
        private static float pickerResetAllUntil;

        private static int PickerGroupOf(int target)
        {
            for (int g = 0; g < PickerGroups.Length; g++)
                if (target >= PickerGroupFirst[g] && target < PickerGroupFirst[g + 1]) return g;
            return 0;
        }

        // "Menu background" -> "background" (the group is the name tag on the left).
        private static string[] PickerTargetShortNames(int group)
        {
            int first = PickerGroupFirst[group], last = PickerGroupFirst[group + 1];
            var names = new string[last - first];
            for (int i = first; i < last; i++)
            {
                string shortName = PickerTargetNames[i];
                string prefix = PickerGroups[group] + " ";
                if (shortName.StartsWith(prefix, StringComparison.Ordinal)) shortName = shortName.Substring(prefix.Length);
                names[i - first] = Tr(shortName);
            }
            return names;
        }

        private static void ResetPickerColor(int target)
        {
            ConfigEntry<Color>? entry = PickerEntry(target);
            if (entry != null && entry.DefaultValue is Color defaultColor) entry.Value = defaultColor;
        }

        private static bool pickerModePending;
        private static bool PickerSimple => ConfigPickerSimple != null && ConfigPickerSimple.Value;

        // Switches between the detailed rows and the simple two-list layout (saved in ColorPickerSimpleLayout).
        private static void DrawPickerModeButton()
        {
            GUIStyle style = flatButtonStyle ?? GUI.skin.button;
            string label = PickerSimple ? Tr("Detailed") : Tr("Simple");
            float width = Mathf.Max(Sz(70f), style.CalcSize(new GUIContent(label)).x + 14f);
            if (GUILayout.Button(label, style, GUILayout.Width(width), GUILayout.MinHeight(Sz(22f)))) pickerModePending = true;
        }

        private void DrawPickerTargetBar()
        {
            if (Event.current.type == EventType.Layout && pickerModePending)
            {
                pickerModePending = false;
                if (ConfigPickerSimple != null) ConfigPickerSimple.Value = !ConfigPickerSimple.Value;
                foreach (ChoiceListState list in pickerLists) { list.Open = false; list.Picked = -1; }
                pickerResetAllArmed = false;
            }
            if (PickerSimple) { DrawPickerSimple(); return; }

            // Chosen entries are applied at a layout pass, so the controls below never change in the middle of one pass.
            if (Event.current.type == EventType.Layout)
            {
                for (int g = 0; g < PickerGroups.Length; g++)
                {
                    int picked = pickerLists[g].Picked;
                    if (picked < 0) continue;
                    pickerLists[g].Picked = -1;
                    int count = PickerGroupFirst[g + 1] - PickerGroupFirst[g];
                    if (picked >= count) continue;
                    pickerGroupChoice[g] = picked;
                    if (pickerTarget != PickerGroupFirst[g] + picked)
                    {
                        pickerTarget = PickerGroupFirst[g] + picked;
                        SyncPickerFromSelectedColor();
                    }
                }
            }
            int currentGroup = PickerGroupOf(pickerTarget);
            pickerGroupChoice[currentGroup] = pickerTarget - PickerGroupFirst[currentGroup]; // follows the color edited below

            GUIStyle resetStyle = flatButtonStyle ?? GUI.skin.button;
            string resetLabel = Tr("Reset");
            if (pickerResetAllArmed && Time.realtimeSinceStartup > pickerResetAllUntil) pickerResetAllArmed = false;
            float tagWidth = Sz(70f);
            foreach (string group in PickerGroups) tagWidth = Mathf.Max(tagWidth, MenuLabel.CalcSize(new GUIContent(Tr(group))).x + 10f);
            tagWidth = Mathf.Min(tagWidth, windowRect.width * 0.25f);
            float resetWidth = Mathf.Clamp(resetStyle.CalcSize(new GUIContent(resetLabel)).x + 16f, Sz(56f), windowRect.width * 0.2f);
            float allWidth = Mathf.Clamp(Mathf.Max(resetStyle.CalcSize(new GUIContent(Tr("Reset all"))).x, resetStyle.CalcSize(new GUIContent(Tr("Click again"))).x) + 16f,
                Sz(70f), windowRect.width * 0.28f);

            for (int g = 0; g < PickerGroups.Length; g++)
            {
                int first = PickerGroupFirst[g];
                int count = PickerGroupFirst[g + 1] - first;
                GUILayout.BeginHorizontal();
                GUILayout.Label(Tr(PickerGroups[g]), MenuLabel, GUILayout.Width(tagWidth), GUILayout.MinHeight(Sz(24f)));
                DrawChoice(pickerLists[g], PickerTargetShortNames(g), pickerGroupChoice[g], g == currentGroup);

                int chosen = first + Mathf.Clamp(pickerGroupChoice[g], 0, count - 1);
                if (GUILayout.Button(resetLabel, resetStyle, GUILayout.Width(resetWidth), GUILayout.MinHeight(Sz(24f))))
                {
                    ResetPickerColor(chosen);
                    pickerResetAllArmed = false;
                    if (PickerNeedsStyleRebuild(chosen)) RebuildUIStyles();
                    SyncPickerFromSelectedColor();
                }
                if (count > 1)
                {
                    bool armed = pickerResetAllArmed && pickerResetAllGroup == g;
                    if (GUILayout.Button(armed ? Tr("Click again") : Tr("Reset all"), resetStyle, GUILayout.Width(allWidth), GUILayout.MinHeight(Sz(24f))))
                    {
                        // Resetting a whole category needs a second press (it is not undoable); it cancels itself after a moment.
                        if (armed)
                        {
                            pickerResetAllArmed = false;
                            for (int t = first; t < first + count; t++) ResetPickerColor(t);
                            if (g == 0) RebuildUIStyles();
                            SyncPickerFromSelectedColor();
                        }
                        else
                        {
                            pickerResetAllArmed = true;
                            pickerResetAllGroup = g;
                            pickerResetAllUntil = Time.realtimeSinceStartup + ConfigResetConfirmSeconds;
                        }
                    }
                }
                else
                {
                    GUILayout.Space(allWidth + 4f); // keeps the Reset buttons of the rows in one column
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(2);
            }
        }

        private static string[] PickerGroupNames()
        {
            var names = new string[PickerGroups.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Tr(PickerGroups[i]);
            return names;
        }

        // The simple layout: left, a list for the category and a list for the color inside it; right, Reset selected and Reset all.
        private void DrawPickerSimple()
        {
            if (Event.current.type == EventType.Layout)
            {
                if (pickerLists[0].Picked >= 0)
                {
                    int g = pickerLists[0].Picked;
                    pickerLists[0].Picked = -1;
                    if (g < PickerGroups.Length && g != PickerGroupOf(pickerTarget))
                    {
                        pickerTarget = PickerGroupFirst[g];
                        SyncPickerFromSelectedColor();
                    }
                }
                if (pickerLists[1].Picked >= 0)
                {
                    int g = PickerGroupOf(pickerTarget);
                    int t = PickerGroupFirst[g] + pickerLists[1].Picked;
                    pickerLists[1].Picked = -1;
                    if (t < PickerGroupFirst[g + 1] && t != pickerTarget)
                    {
                        pickerTarget = t;
                        SyncPickerFromSelectedColor();
                    }
                }
            }

            int group = PickerGroupOf(pickerTarget);
            GUIStyle resetStyle = flatButtonStyle ?? GUI.skin.button;
            string selectedLabel = Tr("Reset selected");
            if (pickerResetAllArmed && Time.realtimeSinceStartup > pickerResetAllUntil) pickerResetAllArmed = false;
            bool armed = pickerResetAllArmed && pickerResetAllGroup == -2;
            string allLabel = armed ? Tr("Click again") : Tr("Reset all");
            float resetWidth = Mathf.Clamp(
                Mathf.Max(resetStyle.CalcSize(new GUIContent(selectedLabel)).x, resetStyle.CalcSize(new GUIContent(Tr("Click again"))).x,
                          resetStyle.CalcSize(new GUIContent(Tr("Reset all"))).x) + 16f,
                Sz(80f), windowRect.width * 0.35f);

            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            DrawChoice(pickerLists[0], PickerGroupNames(), group, true);
            GUILayout.Space(2);
            DrawChoice(pickerLists[1], PickerTargetShortNames(group), pickerTarget - PickerGroupFirst[group], true);
            GUILayout.EndVertical();
            GUILayout.Space(4);
            GUILayout.BeginVertical(GUILayout.Width(resetWidth));
            if (GUILayout.Button(selectedLabel, resetStyle, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
            {
                ResetPickerColor(pickerTarget);
                pickerResetAllArmed = false;
                if (PickerNeedsStyleRebuild(pickerTarget)) RebuildUIStyles();
                SyncPickerFromSelectedColor();
            }
            GUILayout.Space(2);
            if (GUILayout.Button(allLabel, resetStyle, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
            {
                // Resetting every color needs a second press (it is not undoable); it cancels itself after a moment.
                if (armed)
                {
                    pickerResetAllArmed = false;
                    for (int i = 0; i < PickerTargetNames.Length; i++) ResetPickerColor(i);
                    RebuildUIStyles();
                    SyncPickerFromSelectedColor();
                }
                else
                {
                    pickerResetAllArmed = true;
                    pickerResetAllGroup = -2;
                    pickerResetAllUntil = Time.realtimeSinceStartup + ConfigResetConfirmSeconds;
                }
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        // Two or fewer options: buttons next to each other. More: a bar that opens a list. active = the highlighted option; lit = this row is
        // the one being edited (the bar is highlighted, otherwise it is a plain button).
        private static void DrawChoice(ChoiceListState state, string[] names, int active, bool lit)
        {
            active = Mathf.Clamp(active, 0, Mathf.Max(0, names.Length - 1));
            if (names.Length <= 2)
            {
                state.Open = false;
                GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true));
                for (int i = 0; i < names.Length; i++)
                {
                    GUIStyle style = ((lit && i == active) ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
                    if (GUILayout.Button(names[i], style, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f)))) state.Picked = i;
                }
                GUILayout.EndHorizontal();
                return;
            }

            string label = (state.Open ? "\u25B2 " : "\u25BC ") + names[active];
            GUIStyle barStyle = (lit ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
            if (GUILayout.Button(label, barStyle, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                state.Open = !state.Open;
            if (Event.current.type == EventType.Repaint)
            {
                Rect bar = GUILayoutUtility.GetLastRect();
                state.Anchor = GUIUtility.GUIToScreenPoint(new Vector2(bar.x, bar.yMax));
                state.BarTop = GUIUtility.GUIToScreenPoint(new Vector2(bar.x, bar.y)).y;
                state.Width = bar.width;
            }
        }

        // Drawn from OnGUI after the menu so the lists are on top and get the mouse first.
        private void DrawPickerListWindow()
        {
            bool onCustomize = currentPage == 1 && settingsCategory == 4 && searchApplied.Trim().Length == 0;
            DrawChoiceWindow(opacityList, OpacityListWindowId, onCustomize, OpacityShownNames(), opacityChoice);
            DrawChoiceWindow(roundnessList, RoundnessListWindowId, onCustomize, RoundnessShownNames(), roundnessChoice);
            DrawChoiceWindow(uiSizeList, UISizeListWindowId, onCustomize, UISizeShownNames(), uiSizeChoice);
            if (PickerSimple)
            {
                int group = PickerGroupOf(pickerTarget);
                DrawChoiceWindow(pickerLists[0], PickerListWindowIdFirst, onCustomize, PickerGroupNames(), group);
                DrawChoiceWindow(pickerLists[1], PickerListWindowIdFirst + 1, onCustomize, PickerTargetShortNames(group), pickerTarget - PickerGroupFirst[group]);
                if (pickerLists[2].Open) pickerLists[2].Open = false;
                return;
            }
            for (int g = 0; g < 3; g++)
                DrawChoiceWindow(pickerLists[g], PickerListWindowIdFirst + g, onCustomize, PickerTargetShortNames(g), pickerGroupChoice[g]);
        }

        private void DrawChoiceWindow(ChoiceListState state, int windowId, bool visible, string[] names, int active)
        {
            if (state.ClosePending && Event.current.type == EventType.Layout) { state.ClosePending = false; state.Open = false; }
            if (!visible) { state.Open = false; return; }
            if (!state.Open || state.Width < 1f || names.Length <= 2) return;

            float height = Mathf.Min(names.Length * (Sz(24f) + 3f) + Sz(16f), Sz(260f));
            Rect rect = new Rect(state.Anchor.x, state.Anchor.y + 2f, state.Width, height);
            float below = Screen.height - rect.y - 4f;
            float above = state.BarTop - 6f;
            if (below < height && above > below)
            {
                // Not enough room under the bar: open the list upward so every entry can be seen.
                rect.height = Mathf.Max(Sz(60f), Mathf.Min(height, above));
                rect.y = state.BarTop - 2f - rect.height;
            }
            else rect.height = Mathf.Max(Sz(60f), Mathf.Min(rect.height, below));

            // A click outside the list (the bar above it opens and closes it itself) closes it; the click still goes on.
            if (EscapePressed()) state.ClosePending = true;
            else if (MousePressed(out Vector2 click) && !rect.Contains(click))
            {
                Rect bar = new Rect(state.Anchor.x, state.BarTop, state.Width, Mathf.Max(Sz(30f), state.Anchor.y - state.BarTop));
                if (!bar.Contains(click)) state.ClosePending = true;
            }
            GUI.Window(windowId, rect, id => DrawChoiceContent(state, names, active), GUIContent.none, windowStyle ?? GUI.skin.window);
            GUI.BringWindowToFront(windowId);
        }

        private static void DrawChoiceContent(ChoiceListState state, string[] names, int active)
        {
            state.Scroll = GUILayout.BeginScrollView(state.Scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            for (int i = 0; i < names.Length; i++)
            {
                GUIStyle style = (i == active ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
                if (GUILayout.Button(names[i], style, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                {
                    state.Picked = i;
                    state.Open = false; // the list vanishes once an entry is chosen
                }
            }
            GUILayout.EndScrollView();
        }
    }
}
