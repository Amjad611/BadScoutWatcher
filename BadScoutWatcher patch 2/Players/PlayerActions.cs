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
        public static bool IsPlayerHost(PlayerData player)
        {
            if (!PhotonNetwork.IsConnected || PhotonNetwork.MasterClient == null) return false;
            if (player.NetPlayer != null) return player.NetPlayer.Equals(PhotonNetwork.MasterClient);
            return player.ActorNumber == PhotonNetwork.MasterClient.ActorNumber;
        }

        public static void ApplyVoiceMuteState(PlayerData player)
        {
            if (player == null) return;

            Character? character = ResolvePlayerCharacter(player.PlayerComponent);
            if (character == null && player.NetPlayer != null)
            {
                try { character = PlayerHandler.GetPlayerCharacter(player.NetPlayer); }
                catch { }
            }
            if (character == null) return;

            // Muting is for remote players only; never touch the local character.
            if (character.IsLocal) return;

            // Scope guard: the resolved character must be owned by this exact Photon player.
            PhotonView? view = character.photonView;
            if (view == null || view.Owner == null || view.Owner.ActorNumber != player.ActorNumber) return;

            // PEAK's CharacterVoiceHandler.Update() runs every frame and sets the voice
            // AudioSource.mute from CharacterData.isMuted (isMuted || isBlocked) of its own
            // character, so flipping this one bool is all that is needed. Nothing is
            // reflected, and no AudioSource, Speaker or mixer is touched.
            CharacterData? data = character.data;
            if (data == null) return;
            if (data.isMuted != player.IsMuted) data.isMuted = player.IsMuted;
        }

        private static float nextCheatModKickCheck;

        private static void RefreshMutedPlayers()
        {
            float now = Time.time;
            if (now >= nextCheatModKickCheck) { nextCheatModKickCheck = now + 1f; try { KickCheatModUsers(); } catch { } }
            foreach (PlayerData player in Players.Values)
            {
                if (player == null || !player.IsMuted || now - player.LastMuteRefreshTime < POLL_INTERVAL) continue;
                player.LastMuteRefreshTime = now;
                ApplyVoiceMuteState(player);
            }
        }

        [PunRPC]
        public void RPC_KickPlayerCommand()
        {
            // Executed on the kicked client's machine to force them out of the room cleanly
            if (!PhotonNetwork.IsMasterClient)
            {
                Debug.LogWarning("[BadScoutWatcher] Received kick command from host. Leaving room...");
                if (PhotonNetwork.InRoom)
                {
                    PhotonNetwork.LeaveRoom();
                }
            }
        }

        /// <summary>ban = true: the game's own host kick (also blocks rejoining this lobby). ban = false: only disconnect the player.</summary>
        public static void ExecuteKick(PlayerData player, bool ban)
        {
            string verb = ban ? "BAN" : "KICK";
            if (player == null) return;
            if (!PhotonNetwork.IsMasterClient)
            {
                Debug.LogWarning("[BadScoutWatcher] Kick action failed: you are not the room host.");
                LobbyLogger.Record(verb, $"FAILED for {player.PlayerName} (actor {player.ActorNumber}): you are not the room host");
                return;
            }
            if (player.NetPlayer == null || player.NetPlayer.IsLocal || player.NetPlayer.IsMasterClient)
            {
                Debug.LogWarning($"[BadScoutWatcher] Kick action failed: no kickable room player for actor {player.ActorNumber}.");
                return;
            }

            try
            {
                // Ban: PEAK's own host kick path (marks the player banned for this lobby). Kick: skip it, so the player can rejoin.
                if (ban) PlayerHandler.Kick(player.ActorNumber);
                bool closed = PhotonNetwork.CloseConnection(player.NetPlayer);
                Debug.Log($"[BadScoutWatcher] {verb} requested for {player.PlayerName} (actor {player.ActorNumber}); Photon close accepted: {closed}.");
                LobbyLogger.Record(verb, $"{player.PlayerName} (actor {player.ActorNumber}) | threat {player.ThreatScore}% | Photon close accepted: {closed}");
                Players.Remove(player.ActorNumber);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[BadScoutWatcher] Host kick failed: {ex}");
            }
        }
    }
}
