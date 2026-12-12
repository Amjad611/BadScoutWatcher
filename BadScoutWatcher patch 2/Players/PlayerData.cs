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
        public class Offense
        {
            public string Detector { get; set; } = string.Empty;
            public string Severity { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string Timestamp { get; set; } = string.Empty;
            public int Points { get; set; }
        }

        public class PlayerData
        {
            private string playerName = string.Empty;
            // Plain name (markup removed) for logs, sorting and comparisons; RawName keeps a colored nickname's markup.
            public string PlayerName
            {
                get => playerName;
                set { RawName = value ?? string.Empty; playerName = CleanName(value); }
            }
            public string RawName { get; private set; } = string.Empty;
            public string PlayerId { get; set; } = string.Empty;
            public int ActorNumber = -1;
            public Photon.Realtime.Player? NetPlayer { get; set; }
            public int ThreatScore = 0;
            public List<Offense> Offenses = new List<Offense>();
            public List<float> ProofTimes = new List<float>();
            public bool ShowEvidenceHistory;
            public bool IsTrusted = false;
            public bool IsMuted = false;
            public Vector3 LastPosition;
            public float LastCheckTime = 0f;
            public float AirborneTimer = 0f;
            public float StationaryUngroundedTimer = 0f;
            public float AirborneStartedAt = -1f;
            public bool AirborneFlagged = false;
            public Offense? AirborneOffense;
            public float AirborneReportAt = 0f;
            public string AirborneBannerText = string.Empty;
            public float AirborneFlagSeconds;
            public float AirborneFlagHeight = -1f;
            // Height meter: the height of the last ground contact and the highest point reached since, kept across the
            // short resets caused by hover effects so the climb before the timer started still counts.
            public float FloorHeightPeak = 0f;   // highest distance above the floor below seen since the last ground contact
            public float FloorHeightNow = -1f;   // latest distance above the floor below (-1 = nothing solid found)
            public float FloorSampledAt = -999f;
            public float GroundRefY = float.NaN;
            public float ClimbPeakY = float.NegativeInfinity;
            public bool AirborneInjuryObserved = false;
            public float AirborneStartY = float.NaN;
            public float AirbornePeakY = float.NegativeInfinity;
            public Vector3 LastGroundedPosition;
            public bool HasLastGroundedPosition = false;
            public Vector3 LastObservedPosition;
            public bool HasLastObservedPosition = false;
            public bool FlingAirborneSuspected = false;
            public bool AirborneSnapbackActive = false;
            public bool AirborneSnapbackApplied = false;
            public bool AirborneSnapbackWarned = false;
            public Vector3 AirborneSnapbackPosition;
            public float FlingingUntil = -1f;
            public int SuspiciousFrameBuffer = 0;
            public readonly Queue<float> RecentSpeeds = new Queue<float>();
            public float LastVelocityFlagTime = -999f;
            public Vector3 LastFramePosition;
            public bool HasLastFramePosition = false;
            public float LastAirborneFlagTime = -999f;
            public float LandingPeakY = float.NegativeInfinity;
            public float LandingGroundY = float.NaN;
            public bool HasLandingGroundSample = false;
            public float LandingStartedAt = -1f;
            public float LandingAirborneDuration = 0f;
            public float LandingCandidateHeight = 0f;
            public float LandingCandidatePeakY = float.NegativeInfinity;
            public float LandingCandidateLandingY = float.NaN;
            public float InjuryBeforeLanding = 0f;
            public float LandingMaxInjury = 0f;
            public bool LandingDamageObserved = false;
            public int InjuryEventCount = 0;
            public int InjuryEventsAtLandingStart = 0;
            public float LandingAt = -1f;
            public bool IsAirborneForLanding = false;
            public bool LandingCheckPending = false;
            public bool LandingExempt = false;
            public float LastLandingFlagTime = -999f;
            public int SpawnedItemsCount = 0;
            public int DroppedItemsCount = 0;
            public bool ItemActivityObserved = false;
            public bool InventoryActivityObserved = false;
            public bool InventoryBaselineInitialized = false;
            public bool LocalMovementMonitorLogged = false;
            public readonly Queue<float> ItemSpawnTimes = new Queue<float>();
            public readonly Queue<float> ItemDropTimes = new Queue<float>();
            public readonly Dictionary<string, Queue<float>> SameItemSpawnTimes = new Dictionary<string, Queue<float>>();
            public readonly Queue<float> InventoryAddTimes = new Queue<float>();
            public readonly Queue<float> UnattributedInventoryTimes = new Queue<float>();
            public readonly Dictionary<int, float> RecentItemInstanceIds = new Dictionary<int, float>();
            public readonly Dictionary<int, float> RecentItemDropIds = new Dictionary<int, float>();
            public int InventoryAddedItemsCount = 0;
            public float LastItemFloodFlagTime = -999f;
            public float FloodDeleteUntil = -1f;
            public int FloodDeletedCount = 0;
            public readonly Queue<FloodItemRef> RecentFloodItems = new Queue<FloodItemRef>();
            public float LastItemDeleteLogTime = -999f;
            public float LastItemThresholdLogTime = -999f;
            public float LastInventoryThresholdLogTime = -999f;
            public float LastTrustedSuppressionLogTime = -999f;
            public float LastMuteRefreshTime = -999f;
            public float LastDecayTime = 0f;
            public float LastSyncSampleTime = -1f;
            public int LastSpeedSampleFrame = -1;
            public Component? PlayerComponent;
            public bool IsFlinging = false;
        }
    }
}
