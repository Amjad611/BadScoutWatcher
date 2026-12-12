using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    // Menu and settings language. English text in the code is the key: Tr("Lobby Watch") returns the translation for the
    // chosen language, or the English text when no translation exists. Logs, flag descriptions and the banner stay English.
    // Arabic is turned into connected letter shapes and reversed to display right-to-left, because the game's text
    // drawing does neither. Languages that need other glyphs (Arabic, Chinese, Japanese, Korean) use a font installed
    // on the computer; if none is found the default font is used.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<string>? ConfigLanguage;
        public static ConfigEntry<bool>? ConfigSettingsTabsAsList;
        public static ConfigEntry<bool>? ConfigPickerSimple;
        public static ConfigEntry<bool>? ConfigColorSwatches;
        public static ConfigEntry<bool>? ConfigColorPickerTriangle;
        public static ConfigEntry<bool>? ConfigConfigTabsAsList;

        internal static readonly string[] LanguageCodes = { "en", "es", "pt", "fr", "de", "ru", "tr", "ar", "zh", "ja", "ko" };
        // Names as people of that language write them (drawn with that language's font).
        internal static readonly string[] LanguageNames = { "English", "Español", "Português", "Français", "Deutsch", "Русский", "Türkçe", "العربية", "中文", "日本語", "한국어" };

        private static readonly Dictionary<string, Dictionary<string, string>> Translations = new Dictionary<string, Dictionary<string, string>>();
        private static readonly Dictionary<string, Font?> LanguageFonts = new Dictionary<string, Font?>();
        private static string languageCode = "en";
        private static string loadedLanguage = string.Empty;

        private void BindLanguageConfig()
        {
            ConfigLanguage = Config.Bind("Customize", "Language", "en",
                "Menu language: en, es, pt, fr, de, ru, tr, ar, zh, ja or ko. Logs and flag descriptions stay in English.");
            ConfigMenuSize = Config.Bind("Customize", "MenuSize", 1f,
                new ConfigDescription("Size of the menu windows (UI size: Main UI). 1 is the default.", new AcceptableValueRange<float>(0.8f, 1.6f)));
            ConfigBannerSize = Config.Bind("Customize", "BannerSize", 1f,
                new ConfigDescription("Size of the warning banner. 1 is the default.", new AcceptableValueRange<float>(0.8f, 1.6f)));
            ConfigOverlaySize = Config.Bind("Customize", "OverlaySize", 1f,
                new ConfigDescription("Size of the player overlay. 1 is the default.", new AcceptableValueRange<float>(0.8f, 1.6f)));
            ConfigLauncherSize = Config.Bind("Customize", "LauncherSize", 1f,
                new ConfigDescription("Size of the small launcher box. 1 is the default.", new AcceptableValueRange<float>(0.8f, 1.6f)));
            ConfigTextScale = Config.Bind("Customize", "TextScale", 1f,
                new ConfigDescription("Menu text size. 1 is the default; the menu windows grow with it.", new AcceptableValueRange<float>(1f, 2f)));
            ConfigSettingsTabsAsList = Config.Bind("Customize", "SettingsCategoriesAsList", true,
                "How the category buttons of Color & Settings are shown: true (default) = a list from top to bottom, false = one row that slides sideways. The button at the right end of the row switches it.");
            ConfigPickerSimple = Config.Bind("Customize", "ColorPickerSimpleLayout", true,
                "How the Color Picker lets you choose what to color: true (default) = a simple layout with one list for the category, one for the color inside it, and two reset buttons at the right, false = one row per category (Menu, Banner, Overlay, Launcher) with its own list and reset buttons. The button next to \"Color Picker\" switches it.");
            ConfigColorSwatches = Config.Bind("Customize", "ColorSwatches", false,
                "What the Color Picker shows for choosing a color: false (default) = the hue wheel, true = a grid of ready-made color swatches. The button at the right of the \"Editing\" line switches it.");
            ConfigColorPickerTriangle = Config.Bind("Customize", "ColorPickerTriangle", false,
                "The shape inside the Color Picker's hue ring: false (default) = a square, true = a triangle. The button next to the \"Editing\" line switches it.");
            ConfigConfigTabsAsList = Config.Bind("Customize", "ConfigPageCategoriesAsList", false,
                "How the category buttons of the Config page are shown: false (default) = one row that slides sideways, true = a list from top to bottom. Independent of Color & Settings.");
        }

        internal static string CurrentLanguage
        {
            get
            {
                string wanted = ConfigLanguage != null ? ConfigLanguage.Value : "en";
                if (wanted != languageCode)
                {
                    languageCode = Array.IndexOf(LanguageCodes, wanted) >= 0 ? wanted : "en";
                }
                return languageCode;
            }
        }

        internal static void SetLanguage(string code)
        {
            if (ConfigLanguage != null && Array.IndexOf(LanguageCodes, code) >= 0) ConfigLanguage.Value = code;
        }

        private static string Translate(string english)
        {
            string code = CurrentLanguage;
            if (code == "en") return english;
            if (loadedLanguage != code)
            {
                loadedLanguage = code;
                if (!Translations.ContainsKey(code)) Translations[code] = LoadLanguageTable(code);
            }
            return Translations.TryGetValue(code, out Dictionary<string, string>? table) && table.TryGetValue(english, out string? text) ? text : english;
        }

        // Translated menu text.
        internal static string Tr(string english)
        {
            string text = Translate(english);
            return CurrentLanguage == "ar" ? ShapeArabic(text) : text;
        }

        // Translation without Arabic shaping, for text that is inserted into another Tr() template.
        internal static string TrPlain(string english) => Translate(english);

        // Translated text with values: Tr("Players {0}", count).
        internal static string Tr(string english, params object[] args)
        {
            string text;
            try { text = string.Format(Translate(english), args); }
            catch (FormatException) { text = string.Format(english, args); }
            return CurrentLanguage == "ar" ? ShapeArabic(text) : text;
        }

        // ---- Text size -------------------------------------------------------------------------------------

        public static ConfigEntry<float>? ConfigTextScale;
        public static ConfigEntry<float>? ConfigMenuSize;
        public static ConfigEntry<float>? ConfigBannerSize;
        public static ConfigEntry<float>? ConfigOverlaySize;
        public static ConfigEntry<float>? ConfigLauncherSize;
        internal static float BannerSize => ConfigBannerSize != null ? Mathf.Clamp(ConfigBannerSize.Value, 0.8f, 1.6f) : 1f;
        internal static float OverlaySize => ConfigOverlaySize != null ? Mathf.Clamp(ConfigOverlaySize.Value, 0.8f, 1.6f) : 1f;
        internal static float LauncherSize => ConfigLauncherSize != null ? Mathf.Clamp(ConfigLauncherSize.Value, 0.8f, 1.6f) : 1f;

        // 1 = the default window size (Customize -> Menu size).
        internal static float MenuSize => ConfigMenuSize != null ? Mathf.Clamp(ConfigMenuSize.Value, 0.8f, 1.6f) : 1f;
        private static float appliedMenuSize = 1f;

        // 1 = the default size. The slider is on the General page.
        internal static float TextScale => ConfigTextScale != null ? Mathf.Clamp(ConfigTextScale.Value, 1f, 2f) : 1f;
        internal static float EffectiveScale => TextScale;
        private static bool TextScaled => EffectiveScale > 1.001f;

        // Widths and heights of buttons, labels and rows grow with the text so it has room; the windows keep their size.
        internal static float Sz(float pixels) => Mathf.Round(pixels * EffectiveScale);

        private static float FontScale(string code) => TextScale;

        private static int menuBaseSize = 14;
        private static int DefaultMenuSize(float scale) => Mathf.Max(1, Mathf.RoundToInt(menuBaseSize * scale));

        // The menu is drawn with the language's font and size: set at the start of OnGUI and put back at the end, so
        // other mods' IMGUI windows keep the game's font.
        private static Font? skinFontBackup;

        private void OnGUI()
        {
            Font? languageFont = CurrentLanguage == "en" ? null : FontFor(CurrentLanguage);
            float scale = EffectiveScale;

            // The menu windows follow the Menu size slider.
            if (!Mathf.Approximately(MenuSize, appliedMenuSize))
            {
                float ratio = MenuSize / appliedMenuSize;
                windowRect.width *= ratio; windowRect.height *= ratio;
                modPageRect.width *= ratio; modPageRect.height *= ratio;
                languagePageRect.width *= ratio; languagePageRect.height *= ratio;
                appliedMenuSize = MenuSize;
            }

            int labelSize = 0, buttonSize = 0, toggleSize = 0, fieldSize = 0, boxSize = 0;
            bool fontSwapped = false, sizeSwapped = false;
            if (GUI.skin != null)
            {
                if (languageFont != null)
                {
                    skinFontBackup = GUI.skin.font;
                    GUI.skin.font = languageFont;
                    fontSwapped = true;
                }
                Font? effective = GUI.skin.font;
                menuBaseSize = effective != null && effective.fontSize > 0 ? effective.fontSize : 14;
                if (TextScaled)
                {
                    // Plain labels and buttons (no style of their own) get an explicit size.
                    int size = DefaultMenuSize(scale);
                    labelSize = GUI.skin.label.fontSize; buttonSize = GUI.skin.button.fontSize; toggleSize = GUI.skin.toggle.fontSize;
                    fieldSize = GUI.skin.textField.fontSize; boxSize = GUI.skin.box.fontSize;
                    GUI.skin.label.fontSize = size; GUI.skin.button.fontSize = size; GUI.skin.toggle.fontSize = size;
                    GUI.skin.textField.fontSize = size; GUI.skin.box.fontSize = size;
                    sizeSwapped = true;
                }
            }
            ScaleMenuStyles();
            try { DrawAllGUI(); }
            finally
            {
                if (GUI.skin != null)
                {
                    if (fontSwapped)
                    {
                        GUI.skin.font = skinFontBackup;
                    }
                    if (sizeSwapped)
                    {
                        GUI.skin.label.fontSize = labelSize; GUI.skin.button.fontSize = buttonSize; GUI.skin.toggle.fontSize = toggleSize;
                        GUI.skin.textField.fontSize = fieldSize; GUI.skin.box.fontSize = boxSize;
                    }
                }
            }
        }

        // Explicit styles for the menu's plain labels and text boxes: changing the shared skin's sizes did not reach them.
        private static GUIStyle? menuLabelStyle;
        private static GUIStyle? menuFieldStyle;
        internal static GUIStyle MenuLabel => menuLabelStyle ?? (menuLabelStyle = new GUIStyle(GUI.skin.label));
        internal static GUIStyle MenuField => menuFieldStyle ?? (menuFieldStyle = new GUIStyle(GUI.skin.textField));

        private static readonly Dictionary<GUIStyle, int> styleBaseSizes = new Dictionary<GUIStyle, int>();
        private static readonly Dictionary<GUIStyle, TextClipping> styleBaseClipping = new Dictionary<GUIStyle, TextClipping>();
        private static readonly Dictionary<GUIStyle, FontStyle> styleBaseFontStyles = new Dictionary<GUIStyle, FontStyle>();
        private static readonly Dictionary<GUIStyle, float> styleBaseHeights = new Dictionary<GUIStyle, float>();

        private static int BaseSizeOf(GUIStyle style) => styleBaseSizes.TryGetValue(style, out int size) ? size : style.fontSize;

        // Styles that set a size are scaled from the size they were created with; styles with no size of their own
        // (base 0) follow the default menu size.
        private static void ScaleStyle(GUIStyle? style, float scale)
        {
            if (style == null) return;
            bool scaled = scale > 1.001f;
            if (!styleBaseSizes.ContainsKey(style))
            {
                // A style copied from the enlarged skin already carries the default menu size; it has no size of its own.
                int current = style.fontSize;
                styleBaseSizes[style] = scaled && current == DefaultMenuSize(scale) ? 0 : current;
            }
            if (!styleBaseHeights.ContainsKey(style)) styleBaseHeights[style] = style.fixedHeight;
            int baseSize = styleBaseSizes[style];
            if (baseSize <= 0) style.fontSize = scaled ? DefaultMenuSize(scale) : 0;
            else style.fontSize = Mathf.Max(1, Mathf.RoundToInt(baseSize * scale));
            float baseHeight = styleBaseHeights[style];
            if (baseHeight > 0f) style.fixedHeight = Mathf.Round(baseHeight * scale);
            // Heavier strokes make small marks (Arabic dots, accents, CJK strokes) easier to see.
            if (!styleBaseFontStyles.ContainsKey(style)) styleBaseFontStyles[style] = style.fontStyle;
            FontStyle baseWeight = styleBaseFontStyles[style];
            style.fontStyle = CurrentLanguage != "en" && baseWeight == FontStyle.Normal ? FontStyle.Bold : baseWeight;
            // Other fonts have taller lines than the layout expects; do not cut the tops and bottoms of letters off.
            if (!styleBaseClipping.ContainsKey(style)) styleBaseClipping[style] = style.clipping;
            style.clipping = CurrentLanguage != "en" ? TextClipping.Overflow : styleBaseClipping[style];
        }

        private static void ScaleMenuStyles()
        {
            float scale = EffectiveScale;
            ScaleStyle(menuLabelStyle, scale); ScaleStyle(menuFieldStyle, scale);
            // Long translated button text wraps instead of making the whole page wider than its window.
            if (flatButtonStyle != null) flatButtonStyle.wordWrap = true;
            ScaleStyle(bubbleStyle, scale); ScaleStyle(flatButtonStyle, scale); ScaleStyle(tabButtonStyle, scale);
            ScaleStyle(chipStyle, scale); ScaleStyle(chipActiveStyle, scale);
            ScaleStyle(navTabStyle, scale); ScaleStyle(navTabActiveStyle, scale);
            ScaleStyle(headingStyle, scale); ScaleStyle(menuVersionStyle, scale);
            ScaleStyle(toggleLabelStyle, scale); ScaleStyle(sliderLabelStyle, scale);
            ScaleStyle(modTitleStyle, scale); ScaleStyle(modLineStyle, scale);
            ScaleStyle(modButtonStyle, scale); ScaleStyle(modButtonOpenStyle, scale);
            ScaleStyle(languageTitleStyle, scale); ScaleStyle(languagePillStyle, scale); ScaleStyle(languagePillOpenStyle, scale);
            foreach (GUIStyle style in languageStyles.Values) ScaleStyle(style, scale);
        }

        // Language button beside the title and the small page it opens (same look as the Mods page).
        private static GUIStyle? languageBase;
        private static readonly Dictionary<string, GUIStyle> languageStyles = new Dictionary<string, GUIStyle>();
        private static GUIStyle? languageChipSource;
        private static GUIStyle? languagePillStyle;
        private static GUIStyle? languagePillOpenStyle;
        private static GUIStyle? languageTitleStyle;
        private static bool languagePageOpen;
        private static bool languagePagePlaced;
        private static Vector2 languagePageScroll;
        private Rect languagePageRect = new Rect(0f, 0f, 230f, 300f);
        private static Vector2 languageAnchor;
        private static float languageButtonWidth;
        private static Rect languageButtonScreenRect;
        private static bool languageClosePending;

        private static GUIStyle LanguageButtonStyle(string code, bool active)
        {
            GUIStyle baseStyle = (active ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
            string key = code + (active ? "+" : "-");
            if (languageBase != baseStyle) { languageStyles.Clear(); languageBase = baseStyle; }
            if (!languageStyles.TryGetValue(key, out GUIStyle? style))
            {
                style = new GUIStyle(baseStyle);
                styleBaseSizes[style] = BaseSizeOf(baseStyle);
                Font? font = code == "en" ? null : FontFor(code);
                if (font != null) style.font = font;
                languageStyles[key] = style;
            }
            return style;
        }

        // Pill button placed right after the title text. titleRow is in window coordinates.
        private float DrawLanguageButton(Rect titleRow)
        {
            // Same look as the Settings category buttons, so it reads as a button and not as text.
            GUIStyle? chip = chipStyle, chipOn = chipActiveStyle;
            if (chip != null && chipOn != null && (languagePillStyle == null || languageChipSource != chip))
            {
                languageChipSource = chip;
                languagePillStyle = new GUIStyle(chip) { fixedHeight = ModButtonHeight, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(14, 14, 0, 0) };
                languagePillOpenStyle = new GUIStyle(chipOn) { fixedHeight = ModButtonHeight, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(14, 14, 0, 0) };
                styleBaseSizes[languagePillStyle] = BaseSizeOf(chip);
                styleBaseSizes[languagePillOpenStyle] = BaseSizeOf(chipOn);
            }
            if (languagePillStyle == null) { languagePillStyle = GUI.skin.button; languagePillOpenStyle = GUI.skin.button; }
            GUIStyle titleStyle = menuTitleStyle ?? GUI.skin.label;
            float titleWidth = titleStyle.CalcSize(new GUIContent("BadScoutWatcher")).x;
            string label = Tr("Language");
            GUIStyle style = languagePageOpen ? languagePillOpenStyle! : languagePillStyle;
            float width = Mathf.Max(80f, style.CalcSize(new GUIContent(label)).x + 4f);
            float pillHeight = Sz(ModButtonHeight);
            Rect rect = new Rect(titleRow.x + titleWidth + 14f, titleRow.y + 2f + (titleRow.height - pillHeight) * 0.5f, width, pillHeight);
            if (GUI.Button(rect, label, style))
            {
                languagePageOpen = !languagePageOpen;
                languagePageScroll = Vector2.zero;
            }
            if (Event.current.type == EventType.Repaint)
            {
                // Where the list opens: right under the button (screen coordinates).
                languageAnchor = GUIUtility.GUIToScreenPoint(new Vector2(rect.x, rect.yMax));
                languageButtonWidth = rect.width;
                languageButtonScreenRect = new Rect(languageAnchor.x, languageAnchor.y - rect.height, rect.width, rect.height);
            }
            return rect.xMax;
        }

        // The Language button opens a list right under it with every language; each name uses its own language's font. It closes when a language
        // is chosen, on Escape, on a click anywhere else, and when the page changes.
        private void DrawLanguagePage()
        {
            if (languageClosePending && Event.current.type == EventType.Layout) { languageClosePending = false; languagePageOpen = false; }
            if (!languagePageOpen || languageButtonWidth < 1f) return;

            float width = Mathf.Max(languageButtonWidth, Sz(170f));
            float rowHeight = Sz(26f) + 3f;
            float height = LanguageCodes.Length * rowHeight + Sz(16f) + (CurrentLanguage != "en" ? Sz(44f) : 0f);
            Rect rect = new Rect(languageAnchor.x, languageAnchor.y + 2f, width, height);
            rect.height = Mathf.Max(Sz(60f), Mathf.Min(rect.height, Mathf.Min(Sz(330f), Screen.height - rect.y - 4f)));
            rect.x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0f, Screen.width - rect.width));

            if (EscapePressed()) languageClosePending = true;
            else if (MousePressed(out Vector2 click) && !rect.Contains(click) && !languageButtonScreenRect.Contains(click)) languageClosePending = true;
            languagePageRect = GUI.Window(8892, rect, DrawLanguagePageContent, GUIContent.none, windowStyle ?? GUI.skin.window);
            GUI.BringWindowToFront(8892);
        }

        private void DrawLanguagePageContent(int windowId)
        {
            string current = CurrentLanguage;
            languagePageScroll = GUILayout.BeginScrollView(languagePageScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            for (int i = 0; i < LanguageCodes.Length; i++)
            {
                string code = LanguageCodes[i];
                string name = code == "ar" ? ShapeArabic(LanguageNames[i]) : LanguageNames[i];
                if (GUILayout.Button(name, LanguageButtonStyle(code, code == current), GUILayout.MinHeight(Sz(26f))) && code != current)
                {
                    SetLanguage(code);
                    languageStyles.Clear();
                    RebuildUIStyles(); // styles are rebuilt so no bold/size from the old language is carried over
                    languagePageOpen = false;
                }
            }
            if (current != "en")
            {
                GUILayout.Space(4);
                GUILayout.Label(Tr("Translations are machine-written; flag text and logs stay English."), modLineStyle ?? GUI.skin.label);
            }
            GUILayout.EndScrollView();
        }

        // ---- Fonts ----------------------------------------------------------------------------------------

        private static string[]? FontNamesFor(string code)
        {
            switch (code)
            {
                // Arial and Tahoma contain the joined Arabic letter shapes (Presentation Forms-B) that the shaper produces; other
                // fonts miss some of them, which made letters disappear.
                case "ar": return new[] { "Arial", "Tahoma", "Times New Roman", "Segoe UI" };
                case "zh": return new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "PingFang SC" };
                case "ja": return new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic", "Noto Sans CJK JP", "Hiragino Sans" };
                case "ko": return new[] { "Malgun Gothic", "Noto Sans CJK KR", "Apple SD Gothic Neo" };
                case "ru":
                case "tr":
                case "es": case "pt": case "fr": case "de":
                    return new[] { "Segoe UI", "Arial" };
                default: return null;
            }
        }

        internal static Font? FontFor(string code)
        {
            if (LanguageFonts.TryGetValue(code, out Font? cached)) return cached;
            Font? font = null;
            try
            {
                string[]? names = FontNamesFor(code);
                if (names != null) font = Font.CreateDynamicFontFromOSFont(names, 16);
            }
            catch { font = null; }
            LanguageFonts[code] = font;
            return font;
        }

        // ---- Arabic -----------------------------------------------------------------------------------------

        // base letter -> isolated, final, initial, medial presentation forms (0 = form does not exist).
        private static readonly Dictionary<char, char[]> ArabicForms = BuildArabicForms();

        private static Dictionary<char, char[]> BuildArabicForms()
        {
            var forms = new Dictionary<char, char[]>();
            void Add(char letter, int isolated, int final, int initial = 0, int medial = 0)
                => forms[letter] = new[] { (char)isolated, (char)final, (char)initial, (char)medial };
            Add('ء', 0xFE80, 0);
            Add('آ', 0xFE81, 0xFE82); Add('أ', 0xFE83, 0xFE84); Add('ؤ', 0xFE85, 0xFE86);
            Add('إ', 0xFE87, 0xFE88); Add('ئ', 0xFE89, 0xFE8A, 0xFE8B, 0xFE8C); Add('ا', 0xFE8D, 0xFE8E);
            Add('ب', 0xFE8F, 0xFE90, 0xFE91, 0xFE92); Add('ة', 0xFE93, 0xFE94);
            Add('ت', 0xFE95, 0xFE96, 0xFE97, 0xFE98); Add('ث', 0xFE99, 0xFE9A, 0xFE9B, 0xFE9C);
            Add('ج', 0xFE9D, 0xFE9E, 0xFE9F, 0xFEA0); Add('ح', 0xFEA1, 0xFEA2, 0xFEA3, 0xFEA4);
            Add('خ', 0xFEA5, 0xFEA6, 0xFEA7, 0xFEA8); Add('د', 0xFEA9, 0xFEAA); Add('ذ', 0xFEAB, 0xFEAC);
            Add('ر', 0xFEAD, 0xFEAE); Add('ز', 0xFEAF, 0xFEB0);
            Add('س', 0xFEB1, 0xFEB2, 0xFEB3, 0xFEB4); Add('ش', 0xFEB5, 0xFEB6, 0xFEB7, 0xFEB8);
            Add('ص', 0xFEB9, 0xFEBA, 0xFEBB, 0xFEBC); Add('ض', 0xFEBD, 0xFEBE, 0xFEBF, 0xFEC0);
            Add('ط', 0xFEC1, 0xFEC2, 0xFEC3, 0xFEC4); Add('ظ', 0xFEC5, 0xFEC6, 0xFEC7, 0xFEC8);
            Add('ع', 0xFEC9, 0xFECA, 0xFECB, 0xFECC); Add('غ', 0xFECD, 0xFECE, 0xFECF, 0xFED0);
            Add('ف', 0xFED1, 0xFED2, 0xFED3, 0xFED4); Add('ق', 0xFED5, 0xFED6, 0xFED7, 0xFED8);
            Add('ك', 0xFED9, 0xFEDA, 0xFEDB, 0xFEDC); Add('ل', 0xFEDD, 0xFEDE, 0xFEDF, 0xFEE0);
            Add('م', 0xFEE1, 0xFEE2, 0xFEE3, 0xFEE4); Add('ن', 0xFEE5, 0xFEE6, 0xFEE7, 0xFEE8);
            Add('ه', 0xFEE9, 0xFEEA, 0xFEEB, 0xFEEC); Add('و', 0xFEED, 0xFEEE);
            Add('ى', 0xFEEF, 0xFEF0); Add('ي', 0xFEF1, 0xFEF2, 0xFEF3, 0xFEF4);
            return forms;
        }

        private static bool IsArabicLetter(char c) => ArabicForms.ContainsKey(c);
        private static bool IsArabicMark(char c) => c >= 'ً' && c <= 'ْ'; // vowel marks do not take part in joining
        private static bool JoinsToNext(char c) => ArabicForms.TryGetValue(c, out char[]? f) && f[2] != 0;
        private static bool JoinsToPrevious(char c) => ArabicForms.TryGetValue(c, out char[]? f) && f[1] != 0 && c != 'ء';

        // Connected forms, lam-alef ligatures, then the whole line reversed for right-to-left display. Runs of Latin
        // letters, digits and spaces keep their left-to-right order.
        internal static string ShapeArabic(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            bool any = false;
            foreach (char c in text) if (c >= '؀' && c <= 'ۿ') { any = true; break; }
            if (!any) return text;

            var chars = new List<char>();
            foreach (char c in text) if (!IsArabicMark(c)) chars.Add(c);

            var shaped = new List<char>();
            for (int i = 0; i < chars.Count; i++)
            {
                char c = chars[i];
                if (!IsArabicLetter(c)) { shaped.Add(c); continue; }

                bool prevJoins = i > 0 && IsArabicLetter(chars[i - 1]) && JoinsToNext(chars[i - 1]) && JoinsToPrevious(c);
                // Lam followed by alef becomes one ligature letter.
                if (c == 'ل' && i + 1 < chars.Count)
                {
                    char next = chars[i + 1];
                    int ligature = next == 'آ' ? 0xFEF5 : next == 'أ' ? 0xFEF7 : next == 'إ' ? 0xFEF9 : next == 'ا' ? 0xFEFB : 0;
                    if (ligature != 0)
                    {
                        shaped.Add((char)(prevJoins ? ligature + 1 : ligature));
                        i++;
                        continue;
                    }
                }
                bool nextJoins = JoinsToNext(c) && i + 1 < chars.Count && IsArabicLetter(chars[i + 1]) && JoinsToPrevious(chars[i + 1]);
                char[] f = ArabicForms[c];
                char form = prevJoins ? (nextJoins && f[3] != 0 ? f[3] : f[1]) : (nextJoins && f[2] != 0 ? f[2] : f[0]);
                shaped.Add(form == 0 ? c : form);
            }

            // Display order for right-to-left text. Letters and digits of other scripts keep their own left-to-right
            // order; spaces and punctuation between two such runs stay with them, otherwise they follow the Arabic
            // direction (so a space between an Arabic word and "RPC" lands between them).
            int count = shaped.Count;
            var isLtr = new bool[count];
            for (int i = 0; i < count; i++) isLtr[i] = shaped[i] < '\u0600' && char.IsLetterOrDigit(shaped[i]);
            var ltr = new bool[count];
            for (int i = 0; i < count; i++)
            {
                if (isLtr[i]) { ltr[i] = true; continue; }
                if (shaped[i] >= '\u0600' || char.IsLetterOrDigit(shaped[i])) { ltr[i] = false; continue; }
                int left = i - 1; while (left >= 0 && !isLtr[left] && shaped[left] < '\u0600' && !char.IsLetterOrDigit(shaped[left])) left--;
                int right = i + 1; while (right < count && !isLtr[right] && shaped[right] < '\u0600' && !char.IsLetterOrDigit(shaped[right])) right++;
                ltr[i] = left >= 0 && right < count && isLtr[left] && isLtr[right];
            }
            var runs = new List<KeyValuePair<bool, string>>();
            int start = 0;
            while (start < count)
            {
                int end = start;
                while (end < count && ltr[end] == ltr[start]) end++;
                var run = new StringBuilder();
                if (ltr[start]) for (int k = start; k < end; k++) run.Append(shaped[k]);
                else for (int k = end - 1; k >= start; k--)
                {
                    char c = shaped[k];
                    run.Append(c == '(' ? ')' : c == ')' ? '(' : c); // brackets mirror in right-to-left text
                }
                runs.Add(new KeyValuePair<bool, string>(ltr[start], run.ToString()));
                start = end;
            }
            var result = new StringBuilder();
            for (int i = runs.Count - 1; i >= 0; i--) result.Append(runs[i].Value);
            return result.ToString();
        }
    }
}
