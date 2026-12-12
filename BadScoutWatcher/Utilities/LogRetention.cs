using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BadScoutWatcher
{
    /// <summary>
    /// Optional clean-up of old lobby logs ([Logging] KeepLogDays, 0 = keep everything, the default). Only folders named
    /// "LobbyLog yyyy-MM-dd_HH-mm" directly inside BepInEx/BSWLobbyLogs are looked at, only this mod's own three log files in them are
    /// deleted, and the folder itself is removed only when it is empty afterwards. Anything else is left alone.
    /// </summary>
    internal static class LogRetention
    {
        private static readonly Regex FolderName = new Regex(@"^LobbyLog (\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})( \(\d+\))?$", RegexOptions.Compiled);
        private static readonly string[] OwnFiles = { "BSWLogs.log", "UnityLogs.log", "BepInExLogs.log" };

        public static void Run()
        {
            try
            {
                var days = BadScoutWatcherPlugin.ConfigKeepLogDays;
                if (days == null || days.Value <= 0) return;
                string root = LobbyLogger.LogDirectory;
                if (!Directory.Exists(root)) return;

                DateTime cutoff = DateTime.Now.AddDays(-days.Value);
                string? current = LobbyLogger.CurrentFolder;
                int removed = 0;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    Match m = FolderName.Match(Path.GetFileName(dir));
                    if (!m.Success) continue;
                    if (current != null && string.Equals(Path.GetFullPath(dir), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase)) continue;
                    if ((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0) continue; // never follow a link out of the log folder

                    DateTime started;
                    try
                    {
                        started = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                                               int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), 0);
                    }
                    catch { continue; }
                    if (started >= cutoff) continue;

                    foreach (string file in OwnFiles)
                    {
                        string path = Path.Combine(dir, file);
                        if (File.Exists(path)) File.Delete(path);
                    }
                    try { Directory.Delete(dir, false); removed++; } // throws when something else is in the folder: then it stays
                    catch (IOException) { }
                }
                if (removed > 0) Debug.Log($"[BadScoutWatcher] Log retention: removed {removed} lobby log folder(s) older than {days.Value} day(s).");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Log retention could not finish: {ex.Message}");
            }
        }
    }
}
