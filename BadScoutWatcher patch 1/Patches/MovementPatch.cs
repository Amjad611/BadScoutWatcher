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
    [HarmonyPatch(typeof(CharacterSyncer), "OnDataReceived")]
    public class AntiCheatMovementPatch
    {
        [HarmonyPostfix]
        public static void Postfix(CharacterSyncer __instance, CharacterSyncData __0)
        {
            if (__instance == null) return;

            try
            {
                // Sample the same network movement packet used by PEAK for remote characters.
                // A CharacterMovement.Update patch does not reliably run for every remote sample.
                Character? character = __instance.GetComponent<Character>();
                if (character == null || character.IsLocal || !character.IsPlayerControlled) return;

                PhotonView? view = character.photonView;
                Photon.Realtime.Player? owner = view != null ? view.Owner : null;
                if (owner == null || owner.IsLocal || owner.ActorNumber <= 0) return;
                if (PlayerHandler.GetPlayerCharacter(owner) != character) return;

                int actorNum = owner.ActorNumber;
                float now = Time.time;
                string playerName = !string.IsNullOrEmpty(owner.NickName) ? owner.NickName : $"Scout #{actorNum}";
                string playerId = !string.IsNullOrEmpty(owner.UserId) ? owner.UserId : "0";
                if (!BadScoutWatcherPlugin.Players.TryGetValue(actorNum, out BadScoutWatcherPlugin.PlayerData? p) || p == null)
                {
                    p = new BadScoutWatcherPlugin.PlayerData
                    {
                        PlayerName = playerName,
                        PlayerId = playerId,
                        ActorNumber = actorNum,
                        NetPlayer = owner,
                        LastDecayTime = now,
                        LastCheckTime = now
                    };
                    BadScoutWatcherPlugin.Players[actorNum] = p;
                }
                else
                {
                    p.PlayerName = playerName;
                    p.PlayerId = playerId;
                    p.NetPlayer = owner;
                }

                CharacterMovement? movement = character.GetComponent<CharacterMovement>();
                Component trackedComponent = movement != null ? movement : character;
                BadScoutWatcherPlugin.SampleHoverEffects(p.ActorNumber, character);
                if (p.PlayerComponent != trackedComponent)
                {
                    p.PlayerComponent = trackedComponent;
                    p.LastPosition = character.transform.position;
                    p.LastObservedPosition = character.transform.position;
                    p.HasLastObservedPosition = true;
                    p.LastGroundedPosition = Vector3.zero;
                    p.HasLastGroundedPosition = false;
                    p.FlingAirborneSuspected = false;
                    p.AirborneSnapbackActive = false;
                    p.AirborneSnapbackApplied = false;
                    p.AirborneSnapbackWarned = false;
                    p.LastCheckTime = now;
                    p.LastFramePosition = p.LastPosition;
                    p.HasLastFramePosition = true;
                    p.LastSyncSampleTime = -1f;
                    p.LastSpeedSampleFrame = -1;
                    p.RecentSpeeds.Clear();
                    p.AirborneTimer = 0f;
                    p.StationaryUngroundedTimer = 0f;
                    p.AirborneStartedAt = -1f;
                    p.AirborneFlagged = false;
                    p.AirborneInjuryObserved = false;
                    p.IsFlinging = false;
                    p.FlingingUntil = -1f;
                    BadScoutWatcher.Detectors.ExtraDetectorEngine.ResetPlayer(actorNum);
                    if (p.IsMuted) BadScoutWatcherPlugin.ApplyVoiceMuteState(p);
                    BadScoutWatcherPlugin.LogMonitoringStarted(playerName, actorNum);
                }

                float syncDeltaTime = p.LastSyncSampleTime >= 0f ? Mathf.Clamp(now - p.LastSyncSampleTime, 0f, 0.5f) : 0f;
                Vector3 previousPacketPosition = p.LastObservedPosition;
                bool hadPreviousPacketPosition = p.HasLastObservedPosition;
                p.LastSyncSampleTime = now;
                Vector3 packetPosition = character.transform.position;
                p.LastObservedPosition = packetPosition;
                p.HasLastObservedPosition = true;
                bool grounded = __0.isGrounded;
                // The network movement packet is the authoritative remote-player state;
                // local CharacterData climbing flags can lag behind on the host.
                bool packetClimbing = __0.isClimbing || __0.ropeClimbing;
                bool flightExempt = movement == null || packetClimbing || BadScoutWatcherPlugin.IsFlightExempt(movement);
                float packetY = packetPosition.y;

                // Some biome/weather combinations leave the replicated grounded bit false
                // while the character is stationary at ground level. Treat a stable packet
                // as contact only after sustained vertical stability near the last known
                // ground height; this prevents false airborne timers without masking real
                // rising/falling movement or climbing.
                bool stableNearGround = !grounded && !flightExempt && hadPreviousPacketPosition &&
                    syncDeltaTime > 0f &&
                    Mathf.Abs(packetY - previousPacketPosition.y) <= Mathf.Max(0.04f, syncDeltaTime * 0.2f) &&
                    p.HasLastGroundedPosition && Mathf.Abs(packetY - p.LastGroundedPosition.y) <= 2f;
                if (stableNearGround)
                    p.StationaryUngroundedTimer += syncDeltaTime;
                else
                    p.StationaryUngroundedTimer = 0f;
                if (p.StationaryUngroundedTimer >= 0.75f)
                    grounded = true;

                // Keep the landing peak and the first confirmed landing position at
                // network-packet frequency; the slower lobby poll can miss the apex.
                if (!grounded)
                {
                    if (!p.IsAirborneForLanding)
                    {
                        p.IsAirborneForLanding = true;
                        p.LandingPeakY = packetY;
                        p.LandingGroundY = float.NaN;
                        p.HasLandingGroundSample = false;
                        p.LandingStartedAt = now;
                        p.LandingAirborneDuration = 0f;
                        p.LandingCandidateHeight = 0f;
                        p.InjuryBeforeLanding = BadScoutWatcherPlugin.TryGetPeakInjury(trackedComponent, out float startingInjury) ? startingInjury : 0f;
                        p.LandingMaxInjury = p.InjuryBeforeLanding;
                        p.LandingDamageObserved = false;
                        p.InjuryEventsAtLandingStart = p.InjuryEventCount;
                        p.LandingExempt = flightExempt || BadScoutWatcherPlugin.IsLandingExempt(trackedComponent);
                        p.LandingCheckPending = false;
                    }
                    else if (packetY > p.LandingPeakY)
                    {
                        p.LandingPeakY = packetY;
                    }

                    if (p.LandingStartedAt >= 0f)
                        p.LandingAirborneDuration = now - p.LandingStartedAt;
                    p.HasLandingGroundSample = false;
                }
                else if (p.IsAirborneForLanding && !p.HasLandingGroundSample)
                {
                    p.LandingGroundY = packetY;
                    p.HasLandingGroundSample = true;
                }

                if (grounded)
                {
                    p.GroundRefY = packetY;
                    p.ClimbPeakY = packetY;
                }
                else if (float.IsNaN(p.GroundRefY))
                {
                    p.GroundRefY = packetY;
                    p.ClimbPeakY = packetY;
                }
                else if (packetY > p.ClimbPeakY + BadScoutWatcherPlugin.MaxClimbStep)
                {
                    // A jump this big in one packet is a teleport, not a climb.
                    p.GroundRefY = packetY;
                    p.ClimbPeakY = packetY;
                }
                else if (packetY > p.ClimbPeakY)
                {
                    p.ClimbPeakY = packetY;
                }

                if (grounded)
                {
                    p.StationaryUngroundedTimer = 0f;
                    // Refresh the rollback point on every confirmed ground-contact packet.
                    if (!p.AirborneSnapbackActive)
                    {
                        p.LastGroundedPosition = character.Center;
                        p.HasLastGroundedPosition = true;
                    }
                    p.FlingAirborneSuspected = false;
                    if (!p.AirborneSnapbackActive)
                    {
                        p.AirborneSnapbackApplied = false;
                        p.AirborneSnapbackWarned = false;
                    }
                }

                BadScoutWatcherPlugin.SampleAirborneHeight(p, !grounded);

                if (grounded || flightExempt)
                {
                    if (p.AirborneFlagged) BadScoutWatcherPlugin.UpdateAirborneReport(p, true);
                    p.AirborneTimer = 0f;
                    p.AirborneStartedAt = -1f;
                    p.AirborneFlagged = false;
                    p.AirborneInjuryObserved = false;
                    p.AirborneStartY = float.NaN;
                    p.AirbornePeakY = float.NegativeInfinity;
                    if (flightExempt && !grounded && !p.AirborneSnapbackActive)
                    {
                        p.FlingAirborneSuspected = false;
                        p.AirborneSnapbackActive = false;
                        p.AirborneSnapbackApplied = false;
                        p.AirborneSnapbackWarned = false;
                    }
                }
                else
                {
                    if (p.AirborneStartedAt < 0f)
                    {
                        p.AirborneStartedAt = now;
                        p.AirborneInjuryObserved = false;
                        p.AirborneStartY = packetY;
                        p.AirbornePeakY = packetY;
                    }
                    else if (packetY > p.AirbornePeakY)
                    {
                        p.AirbornePeakY = packetY;
                    }
                    p.AirborneTimer = Mathf.Max(0f, now - p.AirborneStartedAt);
                    if (p.AirborneFlagged) BadScoutWatcherPlugin.UpdateAirborneReport(p, false);
                    if (p.AirborneTimer >= BadScoutWatcherPlugin.AirborneFlagThresholdSeconds && !p.AirborneFlagged && !p.AirborneInjuryObserved)
                    {
                        p.AirborneFlagged = true;
                        BadScoutWatcherPlugin.FlagAirborne(p, actorNum);
                    }
                }

                // Extra detectors: fed from the same packet, never allowed to break the checks below.
                BadScoutWatcher.Detectors.ExtraDetectorEngine.OnMovementPacket(character, p, __0, __0.isGrounded, grounded, flightExempt, trackedComponent);

                object packet = __0;
                object? velocity = packet.GetType().GetField("averageVelocity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(packet);
                if (velocity == null) return;
                float velocityX = Convert.ToSingle(velocity.GetType().GetField("x", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(velocity) ?? 0f);
                float velocityZ = Convert.ToSingle(velocity.GetType().GetField("z", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(velocity) ?? 0f);
                float horizontalSpeed = Mathf.Sqrt(velocityX * velocityX + velocityZ * velocityZ);
                if (p.LastSpeedSampleFrame != Time.frameCount)
                {
                    p.LastSpeedSampleFrame = Time.frameCount;
                    p.RecentSpeeds.Enqueue(horizontalSpeed);
                    while (p.RecentSpeeds.Count > 3) p.RecentSpeeds.Dequeue();
                    if (p.RecentSpeeds.Count == 3)
                    {
                        float averageSpeed = p.RecentSpeeds.Average();
                        if (averageSpeed > 28f)
                        {
                            p.IsFlinging = true;
                            p.FlingingUntil = now + 1.25f;
                            if (!grounded && !flightExempt)
                                p.FlingAirborneSuspected = true;
                            if (now - p.LastVelocityFlagTime >= 5f)
                            {
                                p.LastVelocityFlagTime = now;
                                BadScoutWatcherPlugin.FlagOriginal("Velocity", actorNum, p.PlayerName, p.PlayerId, "Velocity", "Medium risk", $"Speed {averageSpeed:F1} m/s sustained over 3 frames");
                            }
                        }
                    }
                }

                if (!grounded && !flightExempt && p.HasLastGroundedPosition &&
                    p.FlingAirborneSuspected && !BadScoutWatcherPlugin.HasHoverItem(actorNum) &&
                    p.AirborneTimer >= BadScoutWatcherPlugin.AntiFlingAirborneRecoverySeconds)
                {
                    BadScoutWatcher.BadScoutWatcherPlugin.ActivateAntiFlingSnapback(p);
                }
            }
            catch (Exception ex)
            {
                BadScoutWatcherPlugin.LogMovementDetectorFailure(ex);
            }
        }

    }
}
