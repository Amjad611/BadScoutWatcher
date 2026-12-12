using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // One search bar, drawn only on the Color & Settings page (currentPage 1) and the Config page (ConfigPageIndex), with the same
        // text on both. While something is typed, the page shows the matching Color & Settings settings and the matching config entries.
        // Clicking a result opens its page and category, scrolls to it and outlines it for a few seconds ("highlight").
        // The typed text and the clicked result are applied on the next layout pass, so the number of controls never changes in the
        // middle of an IMGUI pass.
        private const string SearchControlName = "BSWSearchField";
        private const float SearchMarkSeconds = 8f;
        private const int SearchMaxResults = 40;
        private static string searchText = "";      // what the field shows
        private static string searchApplied = "";   // what the page content uses
        private static int searchFocusFrame = -10;
        private static int listsPage = -1;           // the page seen at the last layout pass
        private static float listsLastDrawn;         // when the menu was last laid out

        // The clicked result, waiting for the next layout pass.
        private static int searchPickKind;           // 0 none, 1 Color & Settings, 2 Config
        private static int searchPickCategory;
        private static string searchPickTerm = "";
        private static string searchPickSection = "";
        private static string searchPickKey = "";

        // The setting that is outlined.
        private static string? searchMarkEnglish;
        private static string searchMarkShown = "";
        private static string? searchMarkConfigKey;
        private static float searchMarkUntil;
        private static bool searchMarkScroll;
        private static float searchContentOrigin;
        private static float searchScrollTo = -1f;

        // Every text field of the menu is drawn through TrackedTextField so a click anywhere else can take the keyboard focus away from it
        // (IMGUI otherwise keeps typing into the last field until another field is clicked).
        private static readonly List<Rect> textFieldRects = new List<Rect>();
        private static int textFieldRectsFrame = -1;

        private static string TrackedTextField(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            string result = GUILayout.TextField(text, style, options);
            TrackTextField();
            return result;
        }

        private static string TrackedTextField(string text, int maxLength, GUIStyle style, params GUILayoutOption[] options)
        {
            string result = GUILayout.TextField(text, maxLength, style, options);
            TrackTextField();
            return result;
        }

        private static void TrackTextField()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (textFieldRectsFrame != Time.frameCount) { textFieldRects.Clear(); textFieldRectsFrame = Time.frameCount; }
            Rect local = GUILayoutUtility.GetLastRect();
            textFieldRects.Add(new Rect(GUIUtility.GUIToScreenPoint(local.position), local.size));
        }

        // A mouse button went down this frame, and where (in GUI coordinates). The legacy Input is read first because IMGUI events can already
        // be used by the control that was clicked, or never reach code that runs outside the window being clicked; the IMGUI event is the
        // fallback when Input is not available.
        private static bool MousePressed(out Vector2 position)
        {
            try
            {
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))
                {
                    Vector3 mouse = Input.mousePosition;
                    position = new Vector2(mouse.x, Screen.height - mouse.y);
                    return true;
                }
            }
            catch (Exception) { /* Input is not available: use the IMGUI event below */ }
            Event e = Event.current;
            if (e.rawType == EventType.MouseDown) { position = e.mousePosition; return true; }
            position = Vector2.zero;
            return false;
        }

        private static bool EscapePressed()
        {
            try { if (Input.GetKeyDown(KeyCode.Escape)) return true; }
            catch (Exception) { /* Input is not available: use the IMGUI event below */ }
            Event e = Event.current;
            return e.rawType == EventType.KeyDown && e.keyCode == KeyCode.Escape;
        }

        // A mouse press that is not on a text field, or the Escape key, ends typing. Called at the start of OnGUI, before the fields handle the press themselves,
        // so a press on a field still focuses it.
        private static void ReleaseTextFocusOnClickAway()
        {
            if (GUIUtility.keyboardControl == 0) return;
            if (EscapePressed())
            {
                // Escape ends typing too (the typed text stays).
                GUIUtility.keyboardControl = 0;
                GUI.FocusControl(null);
                return;
            }
            if (!MousePressed(out Vector2 click)) return;
            foreach (Rect rect in textFieldRects)
                if (rect.Contains(click)) return;
            GUIUtility.keyboardControl = 0;
            GUI.FocusControl(null);
        }

        // True while the player is typing in the search field (used to keep the overlay / launcher hotkeys quiet).
        internal static bool SearchFieldFocused => Time.frameCount - searchFocusFrame <= 2;

        // English text of what each Color & Settings category contains (index = category). Translated text is matched too.
        private static readonly string[][] SettingsSearchTerms =
        {
            new[] { "Open on Startup", "Show Warning Banner", "Show Player Overlay", "Show Launcher Button", "Colored Player Names", "Text size", "Reset overlay position", "Reset launcher position" },
            new[] { "Menu", "Banner", "Overlay", "Launcher" },
            new[] { "Protection Rules", "RPC Shield", "Anti-Fling Guard", "Privacy", "Steam ID scrambler", "Custom name", "Streamer mode" },
            new[] { "Enable Extra Detectors", "Enable all", "Disable all", "Test banner", "Original checks" },
            new[] { "Corner Roundness", "UI size", "Opacity", "Banner background", "Banner text", "Overlay background", "Overlay text", "Menu background", "Page background", "Color Picker", "Effect" },
            new[] { "Player blacklist", "Kick blacklisted players", "Player name or Steam ID:", "Recent players", "Mod blacklist", "Kick players with blacklisted mods", "Mod name:" },
            new[] { "Lobby logs", "Log privacy", "Refresh", "Open folder", "Export copy", "Keep lobby logs for:", "Remove my Windows user name and IP addresses from logs" },
        };

        private static List<string>[]? settingsSearchIndex;

        private static List<string>[] SettingsSearchIndex()
        {
            if (settingsSearchIndex != null) return settingsSearchIndex;
            var index = new List<string>[SettingsCategories.Length];
            for (int i = 0; i < index.Length; i++)
            {
                index[i] = new List<string>();
                if (i < SettingsSearchTerms.Length) index[i].AddRange(SettingsSearchTerms[i]);
            }
            if (index.Length > 3)
            {
                try
                {
                    foreach (string id in Detectors.ExtraDetectorCatalog.Implemented) index[3].Add(Detectors.DetectorIds.DisplayName(id));
                    foreach (OriginalCheck check in OriginalChecks) index[3].Add(check.Name);
                }
                catch (Exception ex) { Debug.LogWarning($"[BadScoutWatcher] Search index for the detectors could not be built: {ex.Message}"); }
            }
            settingsSearchIndex = index;
            return index;
        }

        // Applies what the player typed or clicked. Called at the start of every layout pass, before the page is chosen.
        private float listsScrollY;   // where the page was scrolled at the last layout pass

        private void ApplySearchState()
        {
            if (Event.current.type != EventType.Layout) return;

            // The dropdown lists close when the page changes (Lobby Watch, Color & Settings, Config) and when the menu was hidden meanwhile.
            float now = Time.realtimeSinceStartup;
            if (currentPage != listsPage || now - listsLastDrawn > 0.3f)
            {
                settingsTabs.ListOpen = false;
                configTabs.ListOpen = false;
                logListOpen = false;
                foreach (ChoiceListState list in pickerLists) list.Open = false;
                opacityList.Open = false;
                roundnessList.Open = false;
                uiSizeList.Open = false;
                languagePageOpen = false;
                listsPage = currentPage;
            }
            listsLastDrawn = now;

            // The lists inside the page are windows floating over it: when the page scrolls under one, it would be left hanging
            // in the wrong place, so scrolling closes them.
            if (Mathf.Abs(scrollPos.y - listsScrollY) > 0.5f)
            {
                logListOpen = false;
                foreach (ChoiceListState list in pickerLists) list.Open = false;
                opacityList.Open = false;
                roundnessList.Open = false;
                uiSizeList.Open = false;
            }
            listsScrollY = scrollPos.y;

            if (searchApplied != searchText)
            {
                searchApplied = searchText;
                scrollPos = Vector2.zero;   // results start at the top
                configListening = null;
            }
            if (searchScrollTo >= 0f)
            {
                scrollPos = new Vector2(scrollPos.x, searchScrollTo);
                searchScrollTo = -1f;
            }
            if (searchPickKind == 0) return;

            int kind = searchPickKind;
            searchPickKind = 0;
            searchText = "";
            searchApplied = "";
            scrollPos = Vector2.zero;
            isListeningForKey = false;
            listeningBannerKey = false;
            listeningOverlayKey = false;
            configListening = null;
            configResetArmed = false;
            searchMarkUntil = Time.realtimeSinceStartup + SearchMarkSeconds;
            searchMarkScroll = true;
            searchScrollTo = -1f;
            if (kind == 1)
            {
                currentPage = 1;
                settingsCategory = Mathf.Clamp(searchPickCategory, 0, SettingsCategories.Length - 1);
                settingsTabs.ListOpen = false;
                if (settingsCategory == 6) logNextRefresh = 0f;
                int opacityAt = Array.IndexOf(OpacityNames, searchPickTerm);
                if (opacityAt >= 0) opacityChoice = opacityAt;
                searchMarkConfigKey = null;
                searchMarkEnglish = searchPickTerm.Length > 0 ? searchPickTerm.ToLowerInvariant() : null;
                searchMarkShown = searchPickTerm.Length > 0 ? TrPlain(searchPickTerm).ToLowerInvariant() : "";
            }
            else
            {
                currentPage = ConfigPageIndex;
                List<KeyValuePair<string, List<ConfigEntryBase>>> sections = ConfigSections();
                int at = sections.FindIndex(s => s.Key == searchPickSection);
                if (at >= 0) configSection = at;
                configTabs.ListOpen = false;
                searchMarkEnglish = null;
                searchMarkShown = "";
                searchMarkConfigKey = searchPickSection + "/" + searchPickKey;
            }
        }

        // Draws the field and returns the text the page content must use (empty = no search active).
        private string DrawSearchBar()
        {
            string shown = searchText;
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName(SearchControlName);
            shown = TrackedTextField(shown, 60, MenuField, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(22f)));
            Rect fieldRect = GUILayoutUtility.GetLastRect();
            bool focused = GUI.GetNameOfFocusedControl() == SearchControlName;
            if (focused) searchFocusFrame = Time.frameCount;
            if (shown.Length == 0 && !focused && Event.current.type == EventType.Repaint)
            {
                Color previous = GUI.color;
                GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * 0.55f);
                GUI.Label(new Rect(fieldRect.x + 6f, fieldRect.y, fieldRect.width - 12f, fieldRect.height), Tr("Search..."), MenuLabel);
                GUI.color = previous;
            }
            GUI.enabled = shown.Length > 0;
            if (GUILayout.Button("x", flatButtonStyle ?? GUI.skin.button, GUILayout.Width(Sz(26f)), GUILayout.MinHeight(Sz(22f))))
            {
                shown = "";
                GUI.FocusControl("");
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            searchText = shown;
            GUILayout.Space(3);
            return searchApplied.Trim();
        }

        // Called right after BeginScrollView of the pages that can hold a highlighted setting: where the scrolled content starts.
        private static void SearchScrollStart()
        {
            searchContentOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero).y;
        }

        private static bool SearchMarkActive => searchMarkUntil > Time.realtimeSinceStartup;

        // Outlines the control or group drawn last when its text is the clicked search result (English or translated text).
        internal static void SearchMark(string text)
        {
            if (!SearchMarkActive || searchMarkEnglish == null || text == null) return;
            string lower = text.ToLowerInvariant();
            if (!lower.Contains(searchMarkEnglish) && !(searchMarkShown.Length > 0 && lower.Contains(searchMarkShown))) return;
            DrawSearchOutline(GUILayoutUtility.GetLastRect());
        }

        private static void SearchMarkConfig(ConfigEntryBase entry)
        {
            if (!SearchMarkActive || searchMarkConfigKey == null) return;
            if (searchMarkConfigKey != entry.Definition.Section + "/" + entry.Definition.Key) return;
            DrawSearchOutline(GUILayoutUtility.GetLastRect());
        }

        private static void DrawSearchOutline(Rect rect)
        {
            if (Event.current.type != EventType.Repaint || rect.width < 2f) return;
            if (searchMarkScroll)
            {
                searchMarkScroll = false;
                float y = GUIUtility.GUIToScreenPoint(new Vector2(rect.x, rect.y)).y - searchContentOrigin;
                searchScrollTo = Mathf.Max(0f, y - Sz(60f));
            }
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.realtimeSinceStartup * 6f);
            float fade = Mathf.Clamp01((searchMarkUntil - Time.realtimeSinceStartup) / 1.5f);
            Color previous = GUI.color;
            Rect r = new Rect(rect.x - 3f, rect.y - 2f, rect.width + 6f, rect.height + 4f);
            Color c = new Color(1f, 0.82f, 0.15f, 1f);
            GUI.color = new Color(c.r, c.g, c.b, 0.14f * fade * previous.a);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(c.r, c.g, c.b, pulse * fade * previous.a);
            const float t = 2f;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private static string[] SearchWords(string query) =>
            query.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        private static bool ContainsAllWords(string haystack, string[] words)
        {
            string lower = haystack.ToLowerInvariant();
            foreach (string word in words)
                if (!lower.Contains(word)) return false;
            return true;
        }

        // The results for both pages: matching Color & Settings settings first, then matching config entries.
        private void DrawSearchResults(string query)
        {
            string[] words = SearchWords(query);
            List<string>[] index = SettingsSearchIndex();
            GUIStyle button = flatButtonStyle ?? GUI.skin.button;
            int shownCount = 0;

            // Color & Settings
            var settingsHits = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < SettingsCategories.Length && settingsHits.Count < SearchMaxResults; i++)
            {
                if (ContainsAllWords(SettingsCategories[i] + " " + Tr(SettingsCategories[i]), words)) settingsHits.Add(new KeyValuePair<int, string>(i, ""));
                foreach (string term in index[i])
                    if (ContainsAllWords(term + " " + TrPlain(term), words)) settingsHits.Add(new KeyValuePair<int, string>(i, term));
            }
            if (settingsHits.Count > 0)
            {
                DrawHeading(Tr("Color & Settings"));
                foreach (KeyValuePair<int, string> hit in settingsHits.Take(SearchMaxResults))
                {
                    string category = Tr(SettingsCategories[hit.Key]);
                    string label = hit.Value.Length == 0 ? category : TrPlain(hit.Value).TrimEnd(':') + "  -  " + category;
                    if (GUILayout.Button(label, button, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                    {
                        searchPickKind = 1;
                        searchPickCategory = hit.Key;
                        searchPickTerm = hit.Value;
                    }
                    GUILayout.Space(2);
                    shownCount++;
                }
            }

            // Config
            var configHits = new List<KeyValuePair<string, ConfigEntryBase>>();
            foreach (KeyValuePair<string, List<ConfigEntryBase>> section in ConfigSections())
            {
                foreach (ConfigEntryBase entry in section.Value)
                {
                    if (configHits.Count >= SearchMaxResults) break;
                    if (ContainsAllWords(section.Key + " " + entry.Definition.Key + " " + (entry.Description?.Description ?? ""), words))
                        configHits.Add(new KeyValuePair<string, ConfigEntryBase>(section.Key, entry));
                }
            }
            if (configHits.Count > 0)
            {
                GUILayout.Space(4);
                DrawHeading(Tr("Config"));
                foreach (KeyValuePair<string, ConfigEntryBase> hit in configHits)
                {
                    if (GUILayout.Button(hit.Value.Definition.Key + "  -  " + hit.Key, button, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                    {
                        searchPickKind = 2;
                        searchPickSection = hit.Key;
                        searchPickKey = hit.Value.Definition.Key;
                    }
                    GUILayout.Space(2);
                    shownCount++;
                }
            }
            if (shownCount == 0) GUILayout.Label(Tr("No results"), MenuLabel);
        }
    }
}
