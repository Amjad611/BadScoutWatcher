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
        public static Dictionary<int, PlayerData> Players = new Dictionary<int, PlayerData>();

        private static Character? ResolvePlayerCharacter(Component? component)
        {
            if (component == null) return null;
            if (component is Character character) return character;

            object? linkedCharacter = AccessTools.Field(component.GetType(), "character")?.GetValue(component);
            if (linkedCharacter is Character linked) return linked;
            return component.GetComponent<Character>() ?? component.GetComponentInParent<Character>();
        }

        private static void PollPhotonLobbyPlayers()
        {
            if (!PhotonNetwork.IsConnected) return;

            Photon.Realtime.Player[] netPlayers = PhotonNetwork.PlayerList;
            if (netPlayers == null) return;

            float timeNow = Time.time;

            foreach (Photon.Realtime.Player netPlayer in netPlayers)
            {
                if (netPlayer == null) continue;
                if (netPlayer.IsLocal && netPlayer.ActorNumber <= 0) continue;

                int actorNum = netPlayer.ActorNumber;
                string? rawNick = netPlayer.NickName;
                string? rawUserId = netPlayer.UserId;

                string pName = !string.IsNullOrEmpty(rawNick) ? rawNick : $"Scout #{actorNum}";
                string pId = !string.IsNullOrEmpty(rawUserId) ? rawUserId : "0";

                if (!Players.TryGetValue(actorNum, out PlayerData? p) || p == null)
                {
                    p = new PlayerData
                    {
                        PlayerName = pName,
                        PlayerId = pId,
                        ActorNumber = actorNum,
                        NetPlayer = netPlayer,
                        LastDecayTime = timeNow,
                        LastCheckTime = timeNow
                    };
                    Players[actorNum] = p;
                }
                else
                {
                    if (!string.IsNullOrEmpty(rawNick)) p.PlayerName = rawNick;
                    p.PlayerId = pId;
                    p.NetPlayer = netPlayer;
                }

                if (p.PlayerComponent != null)
                {
                    Transform t = p.PlayerComponent.transform;
                    Vector3 currentPos = t.position;
                    float timeDelta = timeNow - p.LastCheckTime;

                    if (timeDelta >= 0.5f)
                    {
                        float distance = Vector3.Distance(currentPos, p.LastPosition);
                        if (distance > 50.0f && timeDelta < 2.0f && !IsRecentlyWarped(p.PlayerComponent))
                        {
                            FlagOriginal("Teleport", actorNum, p.PlayerName, p.PlayerId, "Teleport", "Low risk", $"Moved {distance:F1} m in {timeDelta:F1} s");
                        }

                        bool isGrounded = TryGetPeakGrounded(p.PlayerComponent, out bool grounded) ? grounded : true;
                        bool hasInjury = TryGetPeakInjury(p.PlayerComponent, out float injury);
                        float currentY = currentPos.y;

                        if (!isGrounded)
                        {
                            if (!p.IsAirborneForLanding)
                            {
                                p.IsAirborneForLanding = true;
                                p.LandingPeakY = currentY;
                                p.LandingGroundY = float.NaN;
                                p.HasLandingGroundSample = false;
                                p.LandingStartedAt = timeNow;
                                p.LandingAirborneDuration = 0f;
                                p.LandingCandidateHeight = 0f;
                                p.InjuryBeforeLanding = hasInjury ? injury : 0f;
                                p.LandingMaxInjury = p.InjuryBeforeLanding;
                                p.LandingDamageObserved = false;
                                p.InjuryEventsAtLandingStart = p.InjuryEventCount;
                                p.LandingExempt = IsLandingExempt(p.PlayerComponent);
                                p.LandingCheckPending = false;
                            }
                            else if (currentY > p.LandingPeakY)
                            {
                                p.LandingPeakY = currentY;
                            }
                            if (p.LandingStartedAt >= 0f)
                                p.LandingAirborneDuration = timeNow - p.LandingStartedAt;
                            if (hasInjury)
                            {
                                p.LandingMaxInjury = Mathf.Max(p.LandingMaxInjury, injury);
                                if (injury > p.InjuryBeforeLanding + 0.001f)
                                {
                                    p.LandingDamageObserved = true;
                                    p.AirborneInjuryObserved = true;
                                }
                            }
                            if (p.InjuryEventCount > p.InjuryEventsAtLandingStart)
                                p.LandingDamageObserved = true;
                        }
                        else
                        {
                            if (p.IsAirborneForLanding)
                            {
                                float landingY = p.HasLandingGroundSample && !float.IsNaN(p.LandingGroundY) ? p.LandingGroundY : currentY;
                                float peakY = float.IsNegativeInfinity(p.LandingPeakY) ? currentY : p.LandingPeakY;
                                float fallHeight = Mathf.Max(0f, peakY - landingY);
                                float airborneDuration = p.LandingStartedAt >= 0f ? timeNow - p.LandingStartedAt : p.LandingAirborneDuration;
                                p.IsAirborneForLanding = false;
                                p.LandingStartedAt = -1f;
                                p.HasLandingGroundSample = false;
                                if (hasInjury && injury > p.InjuryBeforeLanding + 0.001f)
                                {
                                    p.LandingDamageObserved = true;
                                    p.AirborneInjuryObserved = true;
                                }
                                if (p.InjuryEventCount > p.InjuryEventsAtLandingStart)
                                    p.LandingDamageObserved = true;
                                if (fallHeight >= SafeLandingMinFallHeightMeters && !p.LandingExempt && hasInjury)
                                {
                                    p.LandingAt = timeNow;
                                    p.LandingCheckPending = true;
                                    p.LandingCandidateHeight = fallHeight;
                                    p.LandingCandidatePeakY = peakY;
                                    p.LandingCandidateLandingY = landingY;
                                    p.LandingAirborneDuration = airborneDuration;
                                    p.LandingMaxInjury = Mathf.Max(p.LandingMaxInjury, injury);
                                    Instance?.Logger.LogInfo($"Landing check started for actor {actorNum}: fall {fallHeight:F1}m; waiting 1.5s to confirm no injury.");
                                }
                            }
                        }

                        if (p.LandingCheckPending && hasInjury)
                        {
                            p.LandingMaxInjury = Mathf.Max(p.LandingMaxInjury, injury);
                            if (injury > p.InjuryBeforeLanding + 0.001f || p.InjuryEventCount > p.InjuryEventsAtLandingStart)
                            {
                                p.LandingDamageObserved = true;
                                p.AirborneInjuryObserved = true;
                            }
                            if (timeNow - p.LandingAt >= 1.5f)
                            {
                                if (!p.LandingDamageObserved && p.LandingMaxInjury <= p.InjuryBeforeLanding + 0.001f && timeNow - p.LastLandingFlagTime >= 5f)
                                {
                                    p.LastLandingFlagTime = timeNow;
                                    FlagOriginal("Landing", actorNum, p.PlayerName, p.PlayerId, "Landing / Height Damageable Fall", "Low risk", $"Fell {p.LandingCandidateHeight:F1} m in {p.LandingAirborneDuration:F1} s, no injury; {p.LandingCandidatePeakY:F1} m");
                                }
                                p.LandingCheckPending = false;
                            }
                        }

                        p.LastPosition = currentPos;
                        p.LastCheckTime = timeNow;
                    }
                }
            }
        }

        private static Photon.Realtime.Player? GetNetPlayerByActor(int actorNum)
        {
            Photon.Realtime.Player[]? roomPlayers = PhotonNetwork.PlayerList;
            if (roomPlayers == null) return null;
            foreach (Photon.Realtime.Player? roomPlayer in roomPlayers)
                if (roomPlayer != null && roomPlayer.ActorNumber == actorNum)
                    return roomPlayer;
            return null;
        }

        private static PlayerData GetOrCreatePlayerData(Photon.Realtime.Player owner)
        {
            int actorNum = owner.ActorNumber;
            if (!Players.TryGetValue(actorNum, out PlayerData? p) || p == null)
            {
                p = new PlayerData
                {
                    PlayerName = string.IsNullOrEmpty(owner.NickName) ? $"Scout #{actorNum}" : owner.NickName,
                    PlayerId = string.IsNullOrEmpty(owner.UserId) ? "0" : owner.UserId,
                    ActorNumber = actorNum,
                    NetPlayer = owner,
                    LastDecayTime = Time.time,
                    LastCheckTime = Time.time
                };
                Players[actorNum] = p;
            }
            else
            {
                if (!string.IsNullOrEmpty(owner.NickName)) p.PlayerName = owner.NickName;
                p.PlayerId = string.IsNullOrEmpty(owner.UserId) ? "0" : owner.UserId;
                p.NetPlayer = owner;
            }
            return p;
        }

        private static PlayerData? GetPlayerDataByActor(int actorNum)
        {
            if (Players.TryGetValue(actorNum, out PlayerData? existing) && existing != null) return existing;
            Photon.Realtime.Player[]? roomPlayers = PhotonNetwork.PlayerList;
            if (roomPlayers == null) return null;
            foreach (Photon.Realtime.Player? player in roomPlayers)
                if (player != null && player.ActorNumber == actorNum)
                    return GetOrCreatePlayerData(player);
            return null;
        }

        private static void CleanupDisconnectedPlayers()
        {
            if (!PhotonNetwork.IsConnected) return;

            List<int> keysToRemove = new List<int>();
            foreach (var kvp in Players)
            {
                PlayerData p = kvp.Value;
                if (p.NetPlayer != null && (p.NetPlayer.IsInactive || !Array.Exists(PhotonNetwork.PlayerList, np => np.ActorNumber == p.ActorNumber)))
                {
                    keysToRemove.Add(kvp.Key);
                }
                else if (p.PlayerComponent == null && p.NetPlayer == null)
                {
                    keysToRemove.Add(kvp.Key);
                }
            }
            foreach (int key in keysToRemove)
            {
                Players.Remove(key);
                AntiCheatRpcShieldPatch.ForgetActor(key);
                Detectors.ExtraDetectorEngine.Forget(key);
            }
        }
    }
}
