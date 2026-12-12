using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Name and account checks, written to the lobby log only (nobody is flagged or kicked): a player who changes their name
    // while in the lobby, and two players who report the same account id. Account ids are compared in memory and never
    // written anywhere; the log only names the players.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigIdentityChecks;
        private static readonly Dictionary<int, string> FirstNames = new Dictionary<int, string>();
        private static readonly Dictionary<int, string> LastNames = new Dictionary<int, string>();
        private static readonly HashSet<string> IdentityReported = new HashSet<string>();
        private static string identityRoom = string.Empty;
        private static float nextIdentityScan;

        private void BindIdentityConfig()
        {
            ConfigIdentityChecks = Config.Bind("Logging", "IdentityChecks", true,
                "Write a lobby-log line when a player renames themselves mid-game or two players report the same account. Log only: nobody is flagged or kicked.");
        }

        internal static void IdentityTick()
        {
            if (ConfigIdentityChecks != null && !ConfigIdentityChecks.Value) return;
            if (!PhotonNetwork.InRoom || Time.realtimeSinceStartup < nextIdentityScan) return;
            nextIdentityScan = Time.realtimeSinceStartup + 5f;
            try
            {
                string room = PhotonNetwork.CurrentRoom?.Name ?? string.Empty;
                if (room != identityRoom)
                {
                    identityRoom = room;
                    FirstNames.Clear();
                    LastNames.Clear();
                    IdentityReported.Clear();
                }

                var ownerOf = new Dictionary<string, Photon.Realtime.Player>();
                foreach (Photon.Realtime.Player player in PhotonNetwork.PlayerList)
                {
                    if (player == null) continue;
                    string name = CleanName(player.NickName ?? string.Empty);

                    if (!FirstNames.TryGetValue(player.ActorNumber, out string? first))
                    {
                        FirstNames[player.ActorNumber] = name;
                        LastNames[player.ActorNumber] = name;
                    }
                    else if (LastNames[player.ActorNumber] != name)
                    {
                        LastNames[player.ActorNumber] = name;
                        LobbyNote("IDENTITY", $"{name} (actor {player.ActorNumber}) | renamed themselves mid-game (first seen as '{first}')");
                    }

                    if (player.CustomProperties != null && player.CustomProperties.TryGetValue("UserID", out object? value) &&
                        value is string account && account.Length > 0)
                    {
                        if (ownerOf.TryGetValue(account, out Photon.Realtime.Player? other) && other != null &&
                            IdentityReported.Add(Math.Min(player.ActorNumber, other.ActorNumber) + "|" + Math.Max(player.ActorNumber, other.ActorNumber)))
                        {
                            LobbyNote("IDENTITY", $"{name} (actor {player.ActorNumber}) and {CleanName(other.NickName ?? string.Empty)} (actor {other.ActorNumber}) | report the same account (possible impersonation)");
                        }
                        else if (other == null) ownerOf[account] = player;
                    }
                }
            }
            catch { }
        }
    }
}
