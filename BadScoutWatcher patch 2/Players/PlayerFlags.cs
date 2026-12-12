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
    public partial class BadScoutWatcherPlugin
    {
        private static string latestWarning = string.Empty;
        private static float latestWarningUntil = 0f;

        public static void FlagPlayer(int actorNum, string name, string id, string detector, string severity, string desc, int scoreAdd, bool proof = false)
        {
            string rawName = string.IsNullOrEmpty(name) ? "Unknown Scout" : name;
            string rawDesc = desc ?? string.Empty;
            name = CleanName(rawName);
            desc = StripMarkup(rawDesc);

            if (!Players.TryGetValue(actorNum, out PlayerData? player) || player == null)
            {
                player = new PlayerData { PlayerName = rawName, PlayerId = id, ActorNumber = actorNum, LastDecayTime = Time.time };
                Players[actorNum] = player;
            }

            if (player.IsTrusted)
            {
                if (Time.time - player.LastTrustedSuppressionLogTime >= 5f)
                {
                    player.LastTrustedSuppressionLogTime = Time.time;
                    Instance?.Logger.LogInfo($"Detection observed for {name} ({detector}), but suspicion scoring is suppressed because this player is trusted.");
                    LobbyLogger.Record("TRUSTED", $"{name} (actor {actorNum}) | {detector} observed, score suppressed (trusted) | {desc}");
                }
                return;
            }

            player.ThreatScore = Mathf.Clamp(player.ThreatScore + scoreAdd, 0, 100);
            string cause = RichClip(GetCompactWarningCause(detector, rawDesc), 70);
            latestWarning = $"{RichClip(rawName, 40)} · {detector}\n{cause}  (+{scoreAdd} · {player.ThreatScore}%)";
            latestWarningUntil = Time.time + 6f;
            player.LastDecayTime = Time.time;
            player.Offenses.Insert(0, new Offense
            {
                Detector = detector,
                Severity = severity,
                Description = desc,
                Timestamp = DateTime.Now.ToString("HH:mm:ss"),
                Points = scoreAdd
            });
            if (player.Offenses.Count > 25)
                player.Offenses.RemoveAt(player.Offenses.Count - 1);

            Instance?.Logger.LogWarning($"FLAG: {name} | +{scoreAdd}% Threat | Reason: {desc}");
            LobbyLogger.Record("FLAG", $"{name} (actor {actorNum}) | {detector} | {severity} | +{scoreAdd} -> threat {player.ThreatScore}% | {desc}{FlagContext(actorNum)}");

            if (proof) player.ProofTimes.Add(Time.time);
            TryAutoKick(player);
        }

        // Balanced auto-kick (host only). One noisy check is never enough; a kick needs proof, a repeated strong
        // check, or several different checks agreeing. Skipped while the lobby is lagging.
        internal static bool TryAutoKick(PlayerData player)
        {
            if (ConfigAutoKick == null || !ConfigAutoKick.Value || !PhotonNetwork.IsMasterClient) return false;
            if (player.IsTrusted || player.NetPlayer == null || player.NetPlayer.IsLocal || player.NetPlayer.IsMasterClient) return false;
            if (CheatModUsers.TryGetValue(player.ActorNumber, out string? cheatLabel) && (ConfigAutoKickCheatMods == null || ConfigAutoKickCheatMods.Value))
            {
                CheatModUsers.Remove(player.ActorNumber);
                ShowNoticeBanner($"Auto-kicked {player.PlayerName}: {cheatLabel}");
                LobbyLogger.Record("AUTOKICK", $"{player.PlayerName} (actor {player.ActorNumber}) | uses a known cheat mod ({cheatLabel})");
                ExecuteKick(player, AutoActionBans(ConfigAutoKickAction));
                return true;
            }
            if (player.Offenses.Count == 0 || IsLagging()) return false;

            float now = Time.time;
            player.ProofTimes.RemoveAll(t => now - t > 300f);
            var kinds = new HashSet<string>();
            int floods = 0;
            bool forcedEnd = false;
            bool networkCheat = false;
            foreach (Offense offense in player.Offenses)
            {
                if (offense.Severity == "High risk" && IsNetworkCheatDetector(offense.Detector)) networkCheat = true;
                kinds.Add(offense.Detector);
                if (offense.Detector == "Item Flood") floods++;
                if (offense.Detector == Detectors.DetectorIds.DisplayName(Detectors.DetectorIds.ForceWin)) forcedEnd = true;
            }
            int threshold = ConfigAutoKickThreat != null ? ConfigAutoKickThreat.Value : 100;

            string? why = null;
            if (forcedEnd) why = "forced the run to end (deletes everyone's save)";
            else if (player.ProofTimes.Count >= 2) why = "repeated proof-level violations";
            else if (networkCheat && player.ThreatScore >= threshold) why = $"threat {player.ThreatScore}% from a direct cheat command (spawn request, warp, kick or host-only command)";
            else if (floods >= 2) why = "repeated item flooding";
            else if (player.ProofTimes.Count == 1 && player.ThreatScore >= 60) why = "a proof-level violation plus other flags";
            else if (player.ThreatScore >= threshold && kinds.Count >= 2 && player.Offenses.Count >= 3)
                why = $"threat {player.ThreatScore}% from {player.Offenses.Count} flags by {kinds.Count} different checks";
            if (why == null) return false;

            ShowNoticeBanner($"Auto-kicked {player.PlayerName}: {why}");
            LobbyLogger.Record("AUTOKICK", $"{player.PlayerName} (actor {player.ActorNumber}) | {why}");
            ExecuteKick(player, AutoActionBans(ConfigAutoKickAction));
            return true;
        }

        // Detectors that fire on a command the game itself would never send, so one of them is already clear evidence.
        private static bool IsNetworkCheatDetector(string displayName)
        {
            foreach (string id in new[] { Detectors.DetectorIds.SpawnRequest, Detectors.DetectorIds.SelfWarp, Detectors.DetectorIds.Puppeteer,
                                          Detectors.DetectorIds.HostKick, Detectors.DetectorIds.HostTimer, Detectors.DetectorIds.HostOnlySpawn })
                if (Detectors.DetectorIds.DisplayName(id) == displayName) return true;
            return false;
        }

        // Cheat-mod users have no flags, so the flag path never reaches TryAutoKick for them: check them here.
        internal static void KickCheatModUsers()
        {
            if (CheatModUsers.Count == 0 || !PhotonNetwork.IsMasterClient) return;
            foreach (int actor in new List<int>(CheatModUsers.Keys))
                if (Players.TryGetValue(actor, out PlayerData? p) && p != null) TryAutoKick(p);
        }

        public static void ShowNoticeBanner(string message)
        {
            latestWarning = message;
            latestWarningUntil = Time.time + 6f;
        }

        private static string GetCompactWarningCause(string detector, string description)
        {
            switch (detector)
            {
                case "Item Flood":
                    return description
                        .Replace(" item spawns in 500 ms", " spawns/500ms")
                        .Replace(" inventory additions in 500 ms", " inventory adds/500ms")
                        .Replace(" item drops in 500 ms", " drops/500ms");
                default:
                    return description;
            }
        }

        public static void LogMonitoringStarted(string playerName, int actorNum)
        {
            Instance?.Logger.LogInfo($"Monitoring {playerName} (actor {actorNum}) from CharacterSyncer packets.");
            LobbyNote("MONITOR", $"{playerName} (actor {actorNum}) | movement monitoring started");
        }

        public static void LogMovementDetectorFailure(Exception exception)
        {
            if (Instance != null) Instance.Logger.LogError($"Movement sync detector failed: {exception}");
        }
    }
}
