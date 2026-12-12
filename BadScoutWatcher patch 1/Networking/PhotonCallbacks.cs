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
        private void OnEnable() { PhotonNetwork.AddCallbackTarget(this); }
        private void OnDisable()
        {
            PhotonNetwork.RemoveCallbackTarget(this);
            RestoreAllAntiFlingCollisions();
        }

        public void OnPlayerEnteredRoom(Photon.Realtime.Player newPlayer)
        {
            if (newPlayer == null) return;
            float now = Time.time;
            int actor = newPlayer.ActorNumber;
            string name = !string.IsNullOrEmpty(newPlayer.NickName) ? newPlayer.NickName : $"Scout #{actor}";
            if (!Players.TryGetValue(actor, out PlayerData? player) || player == null)
            {
                Players[actor] = new PlayerData
                {
                    PlayerName = name,
                    PlayerId = string.IsNullOrEmpty(newPlayer.UserId) ? "0" : newPlayer.UserId,
                    ActorNumber = actor,
                    NetPlayer = newPlayer,
                    LastDecayTime = now,
                    LastCheckTime = now
                };
            }
            LobbyLogger.PlayerJoined(newPlayer);
            BlacklistTick();
        }
        public void OnPlayerLeftRoom(Photon.Realtime.Player otherPlayer)
        {
            LobbyLogger.PlayerLeft(otherPlayer);
            if (otherPlayer != null && Players.ContainsKey(otherPlayer.ActorNumber))
            {
                Players.Remove(otherPlayer.ActorNumber);
            }
            if (otherPlayer != null) AntiCheatRpcShieldPatch.ForgetActor(otherPlayer.ActorNumber);
            if (otherPlayer != null) Detectors.ExtraDetectorEngine.Forget(otherPlayer.ActorNumber);
        }
        public void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged) { }
        public void OnPlayerPropertiesUpdate(Photon.Realtime.Player targetPlayer, ExitGames.Client.Photon.Hashtable changedProps) { }
        public void OnMasterClientSwitched(Photon.Realtime.Player newMasterClient) { }
    }
}
