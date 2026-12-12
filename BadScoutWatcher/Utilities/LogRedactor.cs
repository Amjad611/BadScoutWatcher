using System.Text.RegularExpressions;

namespace BadScoutWatcher
{
    /// <summary>
    /// Takes personal details out of log text before it is written to a file or exported: the Windows user name in a path
    /// (C:\Users\Name\... becomes C:\Users\&lt;user&gt;\...), IPv4 addresses and account ids. Player names are not touched.
    /// </summary>
    internal static class LogRedactor
    {
        // The folder right after Users / home, except the shared ones (Public, Default, All Users).
        private static readonly Regex UserFolder = new Regex(
            @"(?<=[\\/](?:Users|home)[\\/])(?!(?:Public|Default|All Users)(?:[\\/]|$))[^\\/:*?""'<>|\r\n]+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Ipv4 = new Regex(
            @"(?<![\w.])(?<!Version=)(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?!\w)(?!\.\d)",
            RegexOptions.Compiled);

        private static readonly Regex SteamId = new Regex(@"7656119\d{10}", RegexOptions.Compiled);

        // Used when a line is written to a lobby log: follows the [Privacy] CleanLogs setting.
        public static string Clean(string text)
        {
            var enabled = BadScoutWatcherPlugin.ConfigCleanLogs;
            return enabled != null && !enabled.Value ? text : CleanForExport(text);
        }

        // Always cleans, whatever the setting says (the shareable export).
        public static string CleanForExport(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            try
            {
                text = UserFolder.Replace(text, "<user>");
                text = Ipv4.Replace(text, KeepOrHide);
                return SteamId.Replace(text, "[id]");
            }
            catch { return text; } // a failure here must never stop a log line from being written
        }

        // Not addresses of a machine: loopback, 0.x.x.x, and version numbers such as 2.0.0.0.
        private static string KeepOrHide(Match m)
        {
            string v = m.Value;
            if (v.StartsWith("127.") || v.StartsWith("0.") || v.EndsWith(".0.0")) return v;
            return "[ip]";
        }
    }
}
