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
    /// <summary>
    /// Writes one dated log file per lobby to BepInEx/BSWLobbyLogs (joins, leaves, flags, kicks, mute/trust).
    /// </summary>
    internal static class LobbyLogger
    {
        private const string FolderName = "BSWLobbyLogs";
        private static readonly object Sync = new object();
        private static string? currentFile;
        private static string? currentRoomName;
        private static DateTime sessionStart;
        private static bool failureReported;
        private static readonly Dictionary<int, ResultStat> Results = new Dictionary<int, ResultStat>();

        // What the end-of-lobby summary needs per player. Filled from the lines already written to the log (names and
        // actor numbers only, never account ids).
        private sealed class ResultStat
        {
            public string Name = "";
            public bool Host, You, Kicked;
            public int MaxThreat, LastThreat, Evidence, Spawns, Blocked;
            public readonly Dictionary<string, int> Flags = new Dictionary<string, int>();
            public readonly List<string> CheatMods = new List<string>();
            public string Mods = "";
        }

        private static bool Enabled =>
            BadScoutWatcherPlugin.ConfigSaveLobbyLogs == null || BadScoutWatcherPlugin.ConfigSaveLobbyLogs.Value;

        public static string LogDirectory => System.IO.Path.Combine(Paths.BepInExRootPath, FolderName);

        // The folder of the lobby that is open right now (null outside a lobby); the retention clean-up never touches it.
        public static string? CurrentFolder => currentFile == null ? null : System.IO.Path.GetDirectoryName(currentFile);

        // Called from the plugin's poll timer: opens a new file when a lobby is joined and closes it when it is left.
        public static void Tick()
        {
            if (!Enabled) return;
            try
            {
                Photon.Realtime.Room? room = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom : null;
                if (room == null)
                {
                    if (currentFile != null) EndSession("Left the lobby");
                    return;
                }
                UnityLogCapture.Flush();

                string roomName = room.Name ?? "unknown";
                if (currentFile != null && roomName == currentRoomName) return;
                if (currentFile != null) EndSession("Switched lobby");
                StartSession(roomName);
            }
            catch (Exception ex) { ReportFailure(ex); }
        }

        private static void StartSession(string roomName)
        {
            LogRetention.Run();
            lock (Sync)
            {
                System.IO.Directory.CreateDirectory(LogDirectory);
                sessionStart = DateTime.Now;
                // One folder per lobby ("LobbyLog 2026-11-15_12-45") holding BSWLogs.log (this log), UnityLogs.log and BepInExLogs.log.
                string baseName = $"LobbyLog {sessionStart:yyyy-MM-dd_HH-mm}";
                string folder = System.IO.Path.Combine(LogDirectory, baseName);
                int n = 2;
                while (System.IO.Directory.Exists(folder))
                    folder = System.IO.Path.Combine(LogDirectory, $"{baseName} ({n++})");
                System.IO.Directory.CreateDirectory(folder);
                string path = System.IO.Path.Combine(folder, "BSWLogs.log");

                currentFile = path;
                currentRoomName = roomName;
                failureReported = false;
                UnityLogCapture.SetLobby(folder);
                Results.Clear();
            }

            Write("SESSION", $"BadScoutWatcher v{BadScoutWatcherPlugin.PluginVersion} | lobby \"{roomName}\" | you are {(PhotonNetwork.IsMasterClient ? "the host" : "a client")}");
            string? unityFile = UnityLogCapture.CurrentUnityFileName, bepinexFile = UnityLogCapture.CurrentBepInExFileName;
            if (unityFile != null || bepinexFile != null)
                Write("SESSION", $"Also in this folder: {unityFile ?? "(Unity log off)"} | {bepinexFile ?? "(BepInEx log off)"}");
            foreach (Photon.Realtime.Player p in PhotonNetwork.PlayerList)
            {
                if (p == null) continue;
                Write("PRESENT", $"{DisplayName(p)} (actor {p.ActorNumber}) | id {IdOf(p)}{(p.IsMasterClient ? " | host" : "")}{(p.IsLocal ? " | you" : "")}");
            }
        }

        public static void EndSession(string reason)
        {
            if (currentFile == null) return;
            TimeSpan length = DateTime.Now - sessionStart;
            UnityLogCapture.Flush();
            WriteSummary();
            Write("SESSION", $"Ended: {reason} | duration {(int)length.TotalMinutes}m {length.Seconds}s");
            lock (Sync)
            {
                currentFile = null;
                currentRoomName = null;
            }
            UnityLogCapture.SetLobby(null);
        }

        public static void PlayerJoined(Photon.Realtime.Player player)
        {
            if (player == null) return;
            Tick();
            Write("JOIN", $"{DisplayName(player)} (actor {player.ActorNumber}) | id {IdOf(player)} | players now {PhotonNetwork.PlayerList.Length}");
        }

        public static void PlayerLeft(Photon.Realtime.Player player)
        {
            if (player == null) return;
            string threat = BadScoutWatcherPlugin.Players.TryGetValue(player.ActorNumber, out BadScoutWatcherPlugin.PlayerData? data) && data != null
                ? $" | last threat {data.ThreatScore}%"
                : string.Empty;
            Write("LEAVE", $"{DisplayName(player)} (actor {player.ActorNumber}){threat}");
        }

        // Generic event line (FLAG, KICK, MUTE, TRUST ...). Ignored outside a lobby or when logging is disabled.
        public static void Record(string category, string message)
        {
            if (!Enabled) return;
            Tick();
            Write(category, message);
        }

        private static void Write(string category, string message)
        {
            string? path = currentFile;
            if (path == null) return;
            try
            {
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {category,-8} {message}{Environment.NewLine}";
                lock (Sync) System.IO.File.AppendAllText(path, LogRedactor.Clean(line));
            }
            catch (Exception ex) { ReportFailure(ex); }
            try { Collect(category, message); } catch { }
        }

        private static ResultStat? StatFor(string message)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(message, @"^(.*?) \(actor (\d+)\)");
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out int actor)) return null;
            if (!Results.TryGetValue(actor, out ResultStat? s)) { s = new ResultStat(); Results[actor] = s; }
            s.Name = m.Groups[1].Value;
            return s;
        }

        private static void Collect(string category, string message)
        {
            string[] f = message.Split(new[] { " | " }, StringSplitOptions.None);
            switch (category)
            {
                case "PRESENT": case "JOIN":
                {
                    ResultStat? s = StatFor(message);
                    if (s != null) { s.Host |= message.Contains(" | host"); s.You |= message.Contains(" | you"); }
                    break;
                }
                case "FLAG":
                {
                    ResultStat? s = StatFor(message);
                    if (s == null || f.Length < 2) break;
                    s.Flags[f[1]] = (s.Flags.TryGetValue(f[1], out int n) ? n : 0) + 1;
                    System.Text.RegularExpressions.Match t = System.Text.RegularExpressions.Regex.Match(message, @"threat (\d+)%");
                    if (t.Success && int.TryParse(t.Groups[1].Value, out int threat)) { s.LastThreat = threat; s.MaxThreat = Math.Max(s.MaxThreat, threat); }
                    break;
                }
                case "EVIDENCE": { ResultStat? s = StatFor(message); if (s != null) s.Evidence++; break; }
                case "CHEATMOD": { ResultStat? s = StatFor(message); if (s != null && f.Length > 1 && !s.CheatMods.Contains(f[1])) s.CheatMods.Add(f[1]); break; }
                case "MODS": { ResultStat? s = StatFor(message); if (s != null && f.Length > 1) s.Mods = string.Join(" | ", f, 1, f.Length - 1); break; }
                case "BAN":
                case "KICK": { ResultStat? s = StatFor(message); if (s != null && !message.Contains("FAILED")) s.Kicked = true; break; }
                case "LEAVE":
                {
                    ResultStat? s = StatFor(message);
                    System.Text.RegularExpressions.Match t = System.Text.RegularExpressions.Regex.Match(message, @"last threat (\d+)%");
                    if (s != null && t.Success && int.TryParse(t.Groups[1].Value, out int threat)) { s.LastThreat = threat; s.MaxThreat = Math.Max(s.MaxThreat, threat); }
                    break;
                }
                case "RPC":
                {
                    // "BLOCKED <method> | <name> (actor N) | reason | detail"
                    if (!message.StartsWith("BLOCKED ") || f.Length < 2) break;
                    ResultStat? s = StatFor(f[1]);
                    if (s != null) s.Blocked++;
                    break;
                }
                case "ITEM":
                {
                    if (!message.StartsWith("spawn | ")) break;
                    ResultStat? s = StatFor(message.Substring(8));
                    if (s != null && !s.Host) s.Spawns++;
                    break;
                }
            }
        }

        // Plain-language result block, written once when the lobby ends. The detailed lines above stay as they are.
        private static void WriteSummary()
        {
            string? path = currentFile;
            if (path == null) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                string nl = Environment.NewLine;
                TimeSpan length = DateTime.Now - sessionStart;
                int flagged = 0, likely = 0;
                var rows = new List<string>();
                foreach (ResultStat s in Results.Values.OrderByDescending(x => x.MaxThreat).ThenBy(x => x.Name))
                {
                    if (s.You) continue;
                    bool hasFlags = s.Flags.Count > 0;
                    bool cheat = s.CheatMods.Count > 0 || s.Kicked || s.MaxThreat >= 50 || s.Blocked > 0;
                    string verdict = cheat ? "LIKELY CHEATING" : hasFlags ? "FLAGGED" : "CLEAN";
                    if (cheat) likely++; else if (hasFlags) flagged++;
                    var row = new System.Text.StringBuilder();
                    row.Append($"  {s.Name}{(s.Host ? " (host)" : "")} -> {verdict} | peak threat {s.MaxThreat}%, last {s.LastThreat}%").Append(nl);
                    if (hasFlags) row.Append("      flags: ").Append(string.Join(", ", s.Flags.OrderByDescending(k => k.Value).Select(k => k.Value > 1 ? k.Key + " x" + k.Value : k.Key).ToArray())).Append(nl);
                    if (s.CheatMods.Count > 0) row.Append("      cheat-mod markers: ").Append(string.Join(", ", s.CheatMods.ToArray())).Append(nl);
                    if (s.Mods.Length > 0) row.Append("      mods seen: ").Append(s.Mods.Length > 300 ? s.Mods.Substring(0, 300) + "..." : s.Mods).Append(nl);
                    if (s.Evidence > 0) row.Append($"      confirmed evidence lines: {s.Evidence}").Append(nl);
                    if (s.Spawns >= 40) row.Append($"      created {s.Spawns} items during the lobby").Append(nl);
                    if (s.Blocked > 0) row.Append($"      {s.Blocked} network command(s) from them were blocked (kicks, warps, host-only commands)").Append(nl);
                    if (s.Kicked) row.Append("      you removed them from the lobby").Append(nl);
                    rows.Add(row.ToString());
                }
                sb.Append(nl).Append("==================== LOBBY RESULT ====================").Append(nl);
                sb.Append($"Length {(int)length.TotalMinutes}m {length.Seconds}s | other players seen: {rows.Count} | likely cheating: {likely} | flagged: {flagged} | clean: {rows.Count - likely - flagged}").Append(nl);
                foreach (string row in rows) sb.Append(row);
                sb.Append("A flag is a signal, not proof. Check the FLAG/SKIP/EVIDENCE lines above before accusing anyone.").Append(nl);
                sb.Append("======================================================").Append(nl);
                lock (Sync) System.IO.File.AppendAllText(path, LogRedactor.Clean(sb.ToString()));
            }
            catch (Exception ex) { ReportFailure(ex); }
        }

        private static string DisplayName(Photon.Realtime.Player p) =>
            !string.IsNullOrEmpty(p.NickName) ? BadScoutWatcher.BadScoutWatcherPlugin.CleanName(p.NickName) : $"Scout #{p.ActorNumber}";

        private static string IdOf(Photon.Realtime.Player p) =>
            BadScoutWatcher.BadScoutWatcherPlugin.PublicId(p.UserId);

        private static void ReportFailure(Exception ex)
        {
            if (failureReported) return;
            failureReported = true;
            Debug.LogWarning($"[BadScoutWatcher] Lobby log could not be written: {ex.Message}");
        }
    }
}
