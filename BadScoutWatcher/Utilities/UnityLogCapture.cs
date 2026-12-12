using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Logging;
using UnityEngine;

namespace BadScoutWatcher
{
    /// <summary>
    /// Writes two extra files per lobby, next to BSWLogs.log in the lobby's own folder (BSWLobbyLogs/LobbyLog [date]_[time]):
    ///   UnityLogs.log   - Unity errors and Photon/RPC messages (first line only, no stack traces)
    ///   BepInExLogs.log - everything BepInEx logged (all mods) from the moment the lobby was joined
    /// Both can be called from any thread, so they only queue text; Flush (main thread, from the plugin's poll timer) writes it. Nothing is
    /// captured outside a lobby, and account ids are removed before anything is written.
    /// </summary>
    internal static class UnityLogCapture
    {
        private const int MaxQueued = 3000;          // waiting for the next flush (per source)
        private const int MaxUnityLinesPerFlush = 40; // distinct Unity lines written per flush; the rest are only counted
        private const int MaxBepInExLinesPerFlush = 300;
        private const int MaxUnityLength = 260;
        private const int MaxBepInExLength = 1500;

        private static readonly string[] Keywords =
        {
            "RPC", "PhotonView", "DefaultPool", "Photon", "Ev Destroy", "Instantiate", "OnEvent", "Master", "Kicked", "Disconnected"
        };

        // Steam account numbers (64-bit ids start with 7656119) must never reach a file that people share.
        private static readonly Regex SteamId = new Regex(@"7656119\d{10}", RegexOptions.Compiled);

        private struct Entry
        {
            public string Text;
            public string Time;
            public string Kind;
        }

        private static readonly ConcurrentQueue<Entry> UnityQueue = new ConcurrentQueue<Entry>();
        private static readonly ConcurrentQueue<Entry> BepInExQueue = new ConcurrentQueue<Entry>();
        private static int unityQueued, bepinexQueued;
        private static volatile bool inLobby;
        private static volatile string? lobbyFolder;
        private static bool hooked;
        private static BepInExListener? listener;
        private static readonly object FileSync = new object();
        private static bool failureReported;

        private static bool UnityEnabled =>
            BadScoutWatcherPlugin.ConfigLogUnityMessages == null || BadScoutWatcherPlugin.ConfigLogUnityMessages.Value;

        private static bool BepInExEnabled =>
            BadScoutWatcherPlugin.ConfigLogBepInExMessages == null || BadScoutWatcherPlugin.ConfigLogBepInExMessages.Value;

        public static void Start()
        {
            if (hooked) return;
            hooked = true;
            Application.logMessageReceivedThreaded += OnUnityLog;
            try
            {
                listener = new BepInExListener();
                BepInEx.Logging.Logger.Listeners.Add(listener);
            }
            catch { listener = null; }
        }

        public static void Stop()
        {
            if (!hooked) return;
            hooked = false;
            Application.logMessageReceivedThreaded -= OnUnityLog;
            try
            {
                if (listener != null) BepInEx.Logging.Logger.Listeners.Remove(listener);
            }
            catch { }
            listener = null;
        }

        // Called by LobbyLogger when a lobby opens (with that lobby's folder) or closes (null).
        public static void SetLobby(string? folder)
        {
            if (folder == null)
            {
                inLobby = false;
                lobbyFolder = null;
                while (UnityQueue.TryDequeue(out _)) { }
                while (BepInExQueue.TryDequeue(out _)) { }
                unityQueued = 0;
                bepinexQueued = 0;
                return;
            }
            failureReported = false;
            lobbyFolder = folder;
            inLobby = true;
        }

        public static string? CurrentUnityFileName => lobbyFolder == null || !UnityEnabled ? null : "UnityLogs.log";
        public static string? CurrentBepInExFileName => lobbyFolder == null || !BepInExEnabled ? null : "BepInExLogs.log";

        private static void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            try
            {
                if (!inLobby || string.IsNullOrEmpty(condition)) return;
                bool problem = type == LogType.Error || type == LogType.Exception || type == LogType.Assert;
                if (!problem && !MatchesKeyword(condition)) return;
                if (System.Threading.Interlocked.Increment(ref unityQueued) > MaxQueued)
                {
                    System.Threading.Interlocked.Decrement(ref unityQueued);
                    return;
                }
                UnityQueue.Enqueue(new Entry { Text = condition, Time = DateTime.Now.ToString("HH:mm:ss"), Kind = type.ToString() });
            }
            catch { }
        }

        private sealed class BepInExListener : ILogListener
        {
            public void LogEvent(object sender, LogEventArgs eventArgs)
            {
                try
                {
                    if (!inLobby || eventArgs == null) return;
                    if (System.Threading.Interlocked.Increment(ref bepinexQueued) > MaxQueued)
                    {
                        System.Threading.Interlocked.Decrement(ref bepinexQueued);
                        return;
                    }
                    string source = eventArgs.Source != null ? eventArgs.Source.SourceName : "?";
                    BepInExQueue.Enqueue(new Entry
                    {
                        Text = $"[{eventArgs.Level,-7}:{source,10}] {eventArgs.Data}",
                        Time = DateTime.Now.ToString("HH:mm:ss.fff"),
                        Kind = "log"
                    });
                }
                catch { }
            }

            public void Dispose() { }
        }

        private static bool MatchesKeyword(string text)
        {
            for (int i = 0; i < Keywords.Length; i++)
                if (text.IndexOf(Keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Main thread. Identical Unity messages inside one flush are merged into one line with a count.
        public static void Flush()
        {
            string? st = lobbyFolder;
            if (st == null) return;
            try
            {
                if (UnityEnabled && !UnityQueue.IsEmpty) FlushUnity(st);
                if (BepInExEnabled && !BepInExQueue.IsEmpty) FlushBepInEx(st);
            }
            catch (Exception ex) { ReportFailure(ex); }
        }

        private static void FlushUnity(string folder)
        {
            List<string> order = new List<string>();
            Dictionary<string, int> counts = new Dictionary<string, int>();
            Dictionary<string, string> firstSeen = new Dictionary<string, string>();
            int taken = 0;
            while (taken < MaxQueued && UnityQueue.TryDequeue(out Entry e))
            {
                taken++;
                System.Threading.Interlocked.Decrement(ref unityQueued);
                string key = e.Kind + "|" + CleanUnity(e.Text);
                if (counts.TryGetValue(key, out int seen)) { counts[key] = seen + 1; continue; }
                counts[key] = 1;
                order.Add(key);
                firstSeen[key] = e.Time;
            }

            StringBuilder sb = new StringBuilder();
            int written = 0, hidden = 0;
            foreach (string key in order)
            {
                if (written >= MaxUnityLinesPerFlush) { hidden += counts[key]; continue; }
                written++;
                int sep = key.IndexOf('|');
                int n = counts[key];
                sb.Append('[').Append(firstSeen[key]).Append("] ").Append(key.Substring(0, sep)).Append(" | ").Append(key.Substring(sep + 1));
                if (n > 1) sb.Append(" (x").Append(n).Append(')');
                sb.AppendLine();
            }
            if (hidden > 0) sb.Append('[').Append(DateTime.Now.ToString("HH:mm:ss")).Append("] ").Append(hidden).AppendLine(" more Unity message(s) not listed (too many at once)");
            Append(folder, "UnityLogs.log", sb.ToString());
        }

        private static void FlushBepInEx(string folder)
        {
            StringBuilder sb = new StringBuilder();
            int taken = 0, hidden = 0;
            while (taken < MaxQueued && BepInExQueue.TryDequeue(out Entry e))
            {
                taken++;
                System.Threading.Interlocked.Decrement(ref bepinexQueued);
                if (taken > MaxBepInExLinesPerFlush) { hidden++; continue; }
                sb.Append('[').Append(e.Time).Append("] ").AppendLine(Limit(SteamId.Replace(e.Text, "[id]"), MaxBepInExLength));
            }
            if (hidden > 0) sb.Append('[').Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("] ").Append(hidden).AppendLine(" more BepInEx message(s) not listed (too many at once)");
            Append(folder, "BepInExLogs.log", sb.ToString());
        }

        private static string CleanUnity(string text)
        {
            // First line only (no stack trace), no account ids, bounded length.
            int nl = text.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0) text = text.Substring(0, nl);
            return Limit(SteamId.Replace(text, "[id]"), MaxUnityLength);
        }

        private static string Limit(string text, int max) => text.Length > max ? text.Substring(0, max) + "..." : text;

        private static void Append(string folder, string fileName, string text)
        {
            if (text.Length == 0) return;
            lock (FileSync)
            {
                System.IO.Directory.CreateDirectory(folder);
                System.IO.File.AppendAllText(System.IO.Path.Combine(folder, fileName), LogRedactor.Clean(text));
            }
        }

        private static void ReportFailure(Exception ex)
        {
            if (failureReported) return;
            failureReported = true;
            Debug.LogWarning($"[BadScoutWatcher] Unity/BepInEx lobby logs could not be written: {ex.Message}");
        }
    }
}
