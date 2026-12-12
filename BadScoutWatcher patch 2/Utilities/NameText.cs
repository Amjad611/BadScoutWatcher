using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Configuration;

namespace BadScoutWatcher
{
    // Player names can carry rich-text markup (colored nicknames such as "<color=#E258A5>K</color>ri..."). Plain text (logs,
    // history, sorting) always uses the name with the markup removed. Screens that can show color (banner, player list)
    // show the name in its colors when [Customize] ColoredNames is on. Only color tags are ever passed to the screen, and the
    // text is cut by visible letters, so a long name can never leave a half-written tag on screen.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigColoredNames;

        private static readonly Regex MarkupTag = new Regex("</?[A-Za-z#!][^<>]*>", RegexOptions.Compiled);
        private static readonly Regex ColorOpen = new Regex("^<color=(#[0-9A-Fa-f]{3,8}|[A-Za-z]{3,12})>", RegexOptions.Compiled);

        private void BindNameConfig()
        {
            ConfigColoredNames = Config.Bind("Customize", "ColoredNames", true,
                "Show colored nicknames in their colors (banner and player list). Off shows plain names.");
        }

        // Text with all markup removed.
        internal static string StripMarkup(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            string cleaned = text;
            // Repeat once so a tag split by another tag ("<col<b>or>") is also removed.
            for (int pass = 0; pass < 2 && cleaned.IndexOf('<') >= 0; pass++) cleaned = MarkupTag.Replace(cleaned, string.Empty);
            return cleaned.Trim();
        }

        // A player name with the markup removed; a name that is nothing but markup becomes "Scout".
        internal static string CleanName(string? text)
        {
            string cleaned = StripMarkup(text);
            return cleaned.Length > 0 || string.IsNullOrEmpty(text) ? cleaned : "Scout";
        }

        // Text ready for a rich-text label: color tags kept, everything else removed, cut after maxVisible visible letters
        // ("..." added), every opened color closed again. Falls back to plain text when colored names are off.
        internal static string RichClip(string? raw, int maxVisible)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            bool colored = ConfigColoredNames == null || ConfigColoredNames.Value;
            if (!colored || raw.IndexOf('<') < 0)
            {
                string plain = colored ? raw : StripMarkup(raw);
                return plain.Length > maxVisible ? plain.Substring(0, maxVisible) + "..." : plain;
            }

            var result = new StringBuilder();
            int open = 0;
            int visible = 0;
            bool clipped = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '<')
                {
                    string rest = raw.Substring(i);
                    Match color = ColorOpen.Match(rest);
                    if (color.Success)
                    {
                        result.Append(color.Value);
                        open++;
                        i += color.Length - 1;
                        continue;
                    }
                    if (rest.StartsWith("</color>"))
                    {
                        if (open > 0) { result.Append("</color>"); open--; }
                        i += "</color>".Length - 1;
                        continue;
                    }
                    Match other = MarkupTag.Match(rest);
                    if (other.Success && other.Index == 0)
                    {
                        i += other.Length - 1;
                        continue;
                    }
                }
                if (visible >= maxVisible) { clipped = true; break; }
                result.Append(c);
                visible++;
            }
            if (clipped) result.Append("...");
            while (open-- > 0) result.Append("</color>");
            return result.ToString();
        }
    }
}
