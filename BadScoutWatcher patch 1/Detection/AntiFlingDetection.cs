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
        private static readonly Dictionary<int, AntiFlingCollisionState> AntiFlingCollisionStates = new Dictionary<int, AntiFlingCollisionState>();

        private sealed class AntiFlingCollisionPair
        {
            public Collider? Local;
            public Collider? Remote;
        }

        private sealed class AntiFlingCollisionState
        {
            public readonly List<AntiFlingCollisionPair> Pairs = new List<AntiFlingCollisionPair>();
            public readonly HashSet<long> PairKeys = new HashSet<long>();
        }

        private void UpdateLocalAntiFlingRecovery()
        {
            bool antiFlingEnabled = ConfigAntiFlingEnabled != null && ConfigAntiFlingEnabled.Value;

            Character? localCharacter = Character.localCharacter;
            if (localCharacter == null) return;
            CharacterMovement? movement = localCharacter.GetComponent<CharacterMovement>();
            if (movement == null || !TryGetPeakGrounded(movement, out bool grounded)) return;

            Photon.Realtime.Player? localPlayer = PhotonNetwork.LocalPlayer;
            int actorNumber = localPlayer != null && localPlayer.ActorNumber > 0 ? localPlayer.ActorNumber : -1;
            float now = Time.time;
            Vector3 position = localCharacter.transform.position;
            // The body centre follows the scout when physics moves them (explosions, falls); the root transform can stay behind.
            float bodyY = localCharacter.Center.y;
            string playerName = localPlayer != null && !string.IsNullOrEmpty(localPlayer.NickName) ? localPlayer.NickName : "Local player";
            string playerId = localPlayer != null && !string.IsNullOrEmpty(localPlayer.UserId) ? localPlayer.UserId : "0";

            if (!Players.TryGetValue(actorNumber, out PlayerData? player) || player == null)
            {
                player = new PlayerData
                {
                    PlayerName = playerName,
                    PlayerId = playerId,
                    ActorNumber = actorNumber,
                    NetPlayer = localPlayer,
                    LastDecayTime = now,
                    LastCheckTime = now
                };
                Players[actorNumber] = player;
            }

            player.PlayerName = playerName;
            player.PlayerId = playerId;
            player.NetPlayer = localPlayer;
            if (player.PlayerComponent != movement)
            {
                player.PlayerComponent = movement;
                player.LastFramePosition = position;
                player.LastPosition = position;
                player.LastObservedPosition = position;
                player.HasLastFramePosition = true;
                player.HasLastObservedPosition = true;
                player.LastSyncSampleTime = now;
                player.LastGroundedPosition = Vector3.zero;
                player.HasLastGroundedPosition = false;
                player.AirborneStartedAt = -1f;
                player.AirborneTimer = 0f;
                player.AirborneFlagged = false;
                player.AirborneStartY = float.NaN;
                player.AirbornePeakY = float.NegativeInfinity;
                player.StationaryUngroundedTimer = 0f;
                player.AirborneInjuryObserved = false;
                player.FlingAirborneSuspected = false;
                player.AirborneSnapbackActive = false;
                player.AirborneSnapbackApplied = false;
                player.AirborneSnapbackWarned = false;
                player.RecentSpeeds.Clear();
            }

            float currentInjury = 0f;
            bool hasInjury = TryGetPeakInjury(movement, out currentInjury);
            bool flightExempt = IsFlightExempt(movement);
            if (!player.LocalMovementMonitorLogged)
            {
                player.LocalMovementMonitorLogged = true;
                Logger.LogInfo($"Local movement checks active for {playerName}: grounded data available; injury status {(hasInjury ? "available" : "unavailable")}; Anti-Fling {(antiFlingEnabled ? "enabled" : "disabled")}.");
            }
            player.LastObservedPosition = position;
            player.HasLastObservedPosition = true;

            if (grounded || float.IsNaN(player.GroundRefY))
            {
                player.GroundRefY = bodyY;
                player.ClimbPeakY = bodyY;
            }
            else if (bodyY > player.ClimbPeakY + MaxClimbStep)
            {
                // A jump this big in one step is a teleport (for example a cheater warping you), not a climb.
                player.GroundRefY = bodyY;
                player.ClimbPeakY = bodyY;
            }
            else if (bodyY > player.ClimbPeakY)
            {
                player.ClimbPeakY = bodyY;
            }

            SampleAirborneHeight(player, !grounded);

            if (grounded)
            {
                player.LastGroundedPosition = localCharacter.Center;
                player.HasLastGroundedPosition = true;
                player.AirborneStartedAt = -1f;
                player.AirborneTimer = 0f;
                player.AirborneFlagged = false;
                player.AirborneStartY = float.NaN;
                player.AirbornePeakY = float.NegativeInfinity;
                player.AirborneInjuryObserved = false;
                player.FlingAirborneSuspected = false;
                player.AirborneSnapbackActive = false;
                player.AirborneSnapbackApplied = false;
                player.AirborneSnapbackWarned = false;
            }
            else if (flightExempt)
            {
                player.AirborneStartedAt = -1f;
                player.AirborneTimer = 0f;
                player.AirborneFlagged = false;
                player.AirborneStartY = float.NaN;
                player.AirbornePeakY = float.NegativeInfinity;
                player.AirborneInjuryObserved = false;
                player.FlingAirborneSuspected = false;
                player.AirborneSnapbackActive = false;
                player.AirborneSnapbackApplied = false;
                player.AirborneSnapbackWarned = false;
            }
            else
            {
                if (player.AirborneStartedAt < 0f)
                {
                    player.AirborneStartedAt = now;
                    player.AirborneInjuryObserved = false;
                    player.InjuryBeforeLanding = hasInjury ? currentInjury : 0f;
                    player.AirborneStartY = bodyY;
                    player.AirbornePeakY = bodyY;
                }
                else
                {
                    player.AirbornePeakY = Mathf.Max(player.AirbornePeakY, bodyY);
                    if (hasInjury && currentInjury > player.InjuryBeforeLanding + 0.001f)
                    {
                        player.AirborneInjuryObserved = true;
                        player.FlingAirborneSuspected = false;
                    }
                }

                player.AirborneTimer = Mathf.Max(0f, now - player.AirborneStartedAt);
                if (PhotonNetwork.InRoom && actorNumber > 0 && !player.AirborneFlagged &&
                    player.AirborneTimer >= AirborneFlagThresholdSeconds && !player.AirborneInjuryObserved)
                {
                    player.AirborneFlagged = true;
                    FlagAirborne(player, actorNumber);
                }

                if (antiFlingEnabled && player.HasLastGroundedPosition &&
                    player.AirborneTimer >= AntiFlingAirborneRecoverySeconds && !HasHoverItem(actorNumber))
                {
                    ActivateAntiFlingSnapback(player);
                }
            }

            player.LastFramePosition = position;
            player.LastSyncSampleTime = now;
        }

        public static void ActivateAntiFlingSnapback(PlayerData player)
        {
            if (player == null || !player.HasLastGroundedPosition) return;
            if (ConfigAntiFlingEnabled == null || !ConfigAntiFlingEnabled.Value) return;

            Character? character = ResolvePlayerCharacter(player.PlayerComponent);
            // A client cannot authoritatively reposition another player's network avatar.
            // Only the room host may request a shared correction for a remote player.
            if (character != null && !character.IsLocal && !PhotonNetwork.IsMasterClient) return;

            if (!player.AirborneSnapbackActive)
            {
                player.AirborneSnapbackPosition = player.LastGroundedPosition;
                player.AirborneSnapbackApplied = false;
            }
            player.AirborneSnapbackActive = true;
            if (player.AirborneSnapbackWarned) return;

            player.AirborneSnapbackWarned = true;
            string name = string.IsNullOrEmpty(player.PlayerName) ? "Player" : player.PlayerName;
            ShowNoticeBanner($"Anti-Fling: {name} returned to last ground point after {player.AirborneTimer:F0}s airborne");
        }

        private static long GetAntiFlingPairKey(Collider local, Collider remote)
        {
            unchecked { return ((long)local.GetInstanceID() << 32) | (uint)remote.GetInstanceID(); }
        }

        private static void UpdateAntiFlingCollisionGuard()
        {
            bool guardEnabled = ConfigAntiFlingEnabled != null && ConfigAntiFlingEnabled.Value;
            Character? localCharacter = guardEnabled ? Character.localCharacter : null;
            UpdateAirborneSnapbacks(guardEnabled && localCharacter != null);
            HashSet<int> activeActors = new HashSet<int>();

            if (localCharacter != null)
            {
                Collider[] localColliders = localCharacter.GetComponentsInChildren<Collider>(true);
                foreach (KeyValuePair<int, PlayerData> entry in Players)
                {
                    PlayerData p = entry.Value;
                    if (p == null) continue;
                    if (p.IsFlinging && Time.time >= p.FlingingUntil)
                        p.IsFlinging = false;

                    if (!p.IsFlinging) continue;
                    Character? remoteCharacter = ResolvePlayerCharacter(p.PlayerComponent);
                    if (remoteCharacter == null || remoteCharacter == localCharacter || remoteCharacter.IsLocal) continue;

                    Collider[] remoteColliders = remoteCharacter.GetComponentsInChildren<Collider>(true);
                    if (remoteColliders.Length == 0) continue;

                    activeActors.Add(entry.Key);
                    if (!AntiFlingCollisionStates.TryGetValue(entry.Key, out AntiFlingCollisionState? state) || state == null)
                    {
                        state = new AntiFlingCollisionState();
                        AntiFlingCollisionStates[entry.Key] = state;
                    }

                    foreach (Collider localCollider in localColliders)
                    {
                        if (localCollider == null || !localCollider.enabled || !localCollider.gameObject.activeInHierarchy || localCollider.isTrigger) continue;
                        foreach (Collider remoteCollider in remoteColliders)
                        {
                            if (remoteCollider == null || !remoteCollider.enabled || !remoteCollider.gameObject.activeInHierarchy || remoteCollider.isTrigger) continue;
                            long pairKey = GetAntiFlingPairKey(localCollider, remoteCollider);
                            if (!state.PairKeys.Add(pairKey)) continue;

                            try
                            {
                                // Keep any collision exclusions already owned by PEAK or another mod.
                                if (Physics.GetIgnoreCollision(localCollider, remoteCollider)) continue;
                                Physics.IgnoreCollision(localCollider, remoteCollider, true);
                                state.Pairs.Add(new AntiFlingCollisionPair { Local = localCollider, Remote = remoteCollider });
                            }
                            catch { }
                        }
                    }
                }
            }

            List<int> actorsToRestore = new List<int>();
            foreach (int actor in AntiFlingCollisionStates.Keys)
                if (!activeActors.Contains(actor)) actorsToRestore.Add(actor);
            foreach (int actor in actorsToRestore)
                RestoreAntiFlingCollisions(actor);
        }

        private static void RestoreAntiFlingCollisions(int actor)
        {
            if (!AntiFlingCollisionStates.TryGetValue(actor, out AntiFlingCollisionState? state) || state == null) return;
            foreach (AntiFlingCollisionPair pair in state.Pairs)
            {
                try
                {
                    if (pair.Local != null && pair.Remote != null)
                        Physics.IgnoreCollision(pair.Local, pair.Remote, false);
                }
                catch { }
            }
            AntiFlingCollisionStates.Remove(actor);
        }

        private static void RestoreAllAntiFlingCollisions()
        {
            List<int> actors = new List<int>(AntiFlingCollisionStates.Keys);
            foreach (int actor in actors)
                RestoreAntiFlingCollisions(actor);
        }
    }
}
