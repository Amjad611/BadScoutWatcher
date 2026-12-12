using System;
using System.Collections.Generic;

namespace BadScoutWatcher
{
    // Streamer mode ([Privacy] StreamerMode, off by default): this mod's own windows show "Player 3" / "You" instead of player names.
    // It only changes what BadScoutWatcher draws. Nothing in the game, the lobby or the log files is changed.
    public partial class BadScoutWatcherPlugin
    {
        internal static bool StreamerOn => ConfigStreamerMode != null && ConfigStreamerMode.Value;

        // The label shown in place of one player's name.
        internal static string StreamerLabel(PlayerData p) =>
            IsLocalActor(p.ActorNumber) ? Tr("You") : Tr("Player") + " " + p.ActorNumber;

        // For text that already has names inside it (the warning banner): every known player name is swapped for its label.
        internal static string StreamerText(string text)
        {
            if (!StreamerOn || string.IsNullOrEmpty(text)) return text;
            try
            {
                var pairs = new List<KeyValuePair<string, string>>();
                foreach (PlayerData p in Players.Values)
                {
                    if (p == null || string.IsNullOrEmpty(p.PlayerName) || p.PlayerName.Length < 2) continue;
                    pairs.Add(new KeyValuePair<string, string>(p.PlayerName, StreamerLabel(p)));
                }
                pairs.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length)); // longest first, so "Anna" is replaced before "An"
                foreach (KeyValuePair<string, string> pair in pairs) text = ReplaceIgnoreCase(text, pair.Key, pair.Value);
            }
            catch { /* the text is shown as it is rather than not at all */ }
            return text;
        }

        private static string ReplaceIgnoreCase(string text, string find, string replacement)
        {
            int index = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return text;
            var sb = new System.Text.StringBuilder();
            int last = 0;
            while (index >= 0)
            {
                sb.Append(text, last, index - last).Append(replacement);
                last = index + find.Length;
                index = text.IndexOf(find, last, StringComparison.OrdinalIgnoreCase);
            }
            return sb.Append(text, last, text.Length - last).ToString();
        }
    }
}
