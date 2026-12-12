using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Extra detail for the per-lobby log file: why a flag was skipped, what a player looked like when they were flagged,
    // lag, items, RPC traces and a snapshot of every remote player once a minute. Logging only; it never changes detection.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigLogDetail;
        public static ConfigEntry<bool>? ConfigLogItemEvents;
        private static readonly Dictionary<string, float> LobbyNoteAt = new Dictionary<string, float>();
        private static readonly Dictionary<int, string> LastPropertyKeys = new Dictionary<int, string>();
        private static float nextSnapshotAt;
        private static bool lastLagState;
        private static int lagEpisodes;
        private static int lagByPing;
        private static readonly Dictionary<string, int> HostSpawnCounts = new Dictionary<string, int>();

        private void BindLogDetailConfig()
        {
            ConfigLogDetail = Config.Bind("Logging", "Detailed", true,
                "Write extra detail to the lobby log file: why flags were skipped, where the player was and what they carried when flagged, " +
                "lag, RPC traces and a snapshot of every player each minute.");
            ConfigLogItemEvents = Config.Bind("Logging", "ItemEvents", true,
                "Also write every item spawn, drop and inventory change by other players to the lobby log file (can make it long).");
        }

        internal static bool DetailOn => ConfigLogDetail == null || ConfigLogDetail.Value;

        // One line in the lobby log. With a key, the same key is written at most once per `seconds`.
        internal static void LobbyNote(string category, string message, string? key = null, float seconds = 0f)
        {
            if (!DetailOn) return;
            if (key != null)
            {
                float now = Time.realtimeSinceStartup;
                if (LobbyNoteAt.TryGetValue(key, out float last) && now - last < seconds) return;
                LobbyNoteAt[key] = now;
            }
            LobbyLogger.Record(category, message);
        }

        // The room host's own spawns are summed up once a minute instead of written one by one.
        internal static void CountHostSpawn(string itemName)
        {
            if (!DetailOn) return;
            HostSpawnCounts[itemName] = HostSpawnCounts.TryGetValue(itemName, out int n) ? n + 1 : 1;
        }

        internal static string EffectsText(int actorNum)
        {
            try
            {
                if (Players.TryGetValue(actorNum, out PlayerData? p) && p != null && p.PlayerComponent != null &&
                    TryGetCharacterData(p.PlayerComponent, out object? character, out _) && character != null)
                {
                    object? afflictions = Member(Member(character, "refs"), "afflictions");
                    if (Member(afflictions, "afflictionList") is IEnumerable list)
                    {
                        var kinds = new List<string>();
                        foreach (object? affliction in list)
                        {
                            if (affliction == null) continue;
                            MethodInfo? type = affliction.GetType().GetMethod("GetAfflictionType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                            kinds.Add(type?.Invoke(affliction, null)?.ToString() ?? affliction.GetType().Name);
                        }
                        return kinds.Count == 0 ? "none" : string.Join(", ", kinds.ToArray());
                    }
                }
            }
            catch { }
            return "?";
        }

        // What the player looked like at this moment: position, floor distance, ground state, air time, ping, items, effects.
        internal static string FlagContext(int actorNum)
        {
            if (!DetailOn) return string.Empty;
            try
            {
                if (!Players.TryGetValue(actorNum, out PlayerData? p) || p == null) return string.Empty;
                var sb = new StringBuilder();
                if (p.PlayerComponent != null)
                {
                    Vector3 pos = p.PlayerComponent.transform.position;
                    sb.Append($" | at ({pos.x:F1}, {pos.y:F1}, {pos.z:F1})");
                    if (TryGetPeakGrounded(p.PlayerComponent, out bool grounded)) sb.Append(grounded ? " | grounded" : " | not grounded");
                }
                if (p.FloorHeightNow >= 0f) sb.Append($" | floor {p.FloorHeightNow:F1} m below");
                if (p.AirborneTimer > 0.5f) sb.Append($" | off ground {p.AirborneTimer:F1} s");
                int ping = 0;
                try { ping = PhotonNetwork.GetPing(); } catch { }
                sb.Append($" | your ping {ping} ms");
                string items = string.Join(", ", LoadoutNames(actorNum));
                sb.Append($" | items: {(items.Length == 0 ? "none seen" : items)}");
                sb.Append($" | effects: {EffectsText(actorNum)}");
                return sb.ToString();
            }
            catch { return string.Empty; }
        }

        // Written when a check decided not to flag someone, so a missing flag can be explained.
        internal static void LogSkip(int actorNum, string detector, string reason)
        {
            if (!DetailOn) return;
            string who = Players.TryGetValue(actorNum, out PlayerData? p) && p != null ? p.PlayerName : "actor " + actorNum;
            LobbyNote("SKIP", $"{who} (actor {actorNum}) | {detector} not flagged | {reason}{FlagContext(actorNum)}", "skip" + actorNum + detector + reason, 10f);
        }

        internal static void LagStateChanged(bool lagging, string cause)
        {
            if (lagging == lastLagState) return;
            lastLagState = lagging;
            if (!lagging) return;
            lagEpisodes++;
            if (cause.StartsWith("ping")) lagByPing++;
        }

        // Called from the poll timer: player property changes and a snapshot of every remote player each minute.
        internal static void LobbyDetailTick()
        {
            if (!DetailOn || !PhotonNetwork.InRoom) return;
            try
            {
                foreach (Photon.Realtime.Player player in PhotonNetwork.PlayerList)
                {
                    if (player == null || player.IsLocal || player.CustomProperties == null) continue;
                    var keys = new List<string>();
                    foreach (DictionaryEntry entry in player.CustomProperties)
                    {
                        string key = entry.Key?.ToString() ?? "?";
                        if (key == "UserID" || key == "ProductUserID") continue; // account ids stay out of the logs
                        string value = key == "PlatformFamily" ? "=" + entry.Value : string.Empty;
                        keys.Add(key + value);
                    }
                    keys.Sort(StringComparer.OrdinalIgnoreCase);
                    string joined = string.Join(", ", keys.ToArray());
                    if (LastPropertyKeys.TryGetValue(player.ActorNumber, out string? old) && old == joined) continue;
                    LastPropertyKeys[player.ActorNumber] = joined;
                    string who = Players.TryGetValue(player.ActorNumber, out PlayerData? pd) && pd != null ? pd.PlayerName : "actor " + player.ActorNumber;
                    LobbyNote("PROPS", $"{who} (actor {player.ActorNumber}) | player properties: {joined}");
                }

                if (Time.realtimeSinceStartup < nextSnapshotAt) return;
                nextSnapshotAt = Time.realtimeSinceStartup + 60f;
                if (lagEpisodes > 0)
                {
                    int ping = 0;
                    try { ping = PhotonNetwork.GetPing(); } catch { }
                    LobbyNote("LAG", $"{lagEpisodes} lag episode(s) in the last minute ({lagByPing} from high ping, the rest game hitches over 0.25 s), ping {ping} ms | movement flags are held back during each one");
                    lagEpisodes = 0;
                    lagByPing = 0;
                }
                if (HostSpawnCounts.Count > 0)
                {
                    int total = 0;
                    var parts = new List<string>();
                    foreach (KeyValuePair<string, int> entry in HostSpawnCounts) { total += entry.Value; parts.Add(entry.Key + " x" + entry.Value); }
                    parts.Sort(StringComparer.OrdinalIgnoreCase);
                    LobbyNote("ITEM", $"the host spawned {total} item(s) in the last minute (not listed one by one): {string.Join(", ", parts.ToArray())}");
                    HostSpawnCounts.Clear();
                }
                int local = PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : -1;
                foreach (KeyValuePair<int, PlayerData> entry in Players)
                {
                    PlayerData? p = entry.Value;
                    if (p == null || entry.Key == local || p.PlayerComponent == null) continue;
                    LobbyNote("STATE", $"{p.PlayerName} (actor {entry.Key}) | threat {p.ThreatScore}%{FlagContext(entry.Key)}");
                }
            }
            catch { }
        }
    }
}
