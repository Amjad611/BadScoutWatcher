using System;
using UnityEngine;

namespace BadScoutWatcher
{
    // The Airborne flag is raised after 10 s in the air, when the peak height is still low. The same entry is kept up to
    // date while the scout stays up, and finished (history entry, lobby log and banner) when they come down, so the
    // number shown is the highest point reached before the drop.
    public partial class BadScoutWatcherPlugin
    {
        // The time is the air time when the flag was raised and stays fixed while the scout is still up; only the height
        // keeps following them. The landing summary (total = true) shows the full air time once.
        // The most the highest point can rise between two position samples; more than this is a teleport.
        internal const float MaxClimbStep = 40f;

        private static float CurrentAirborneHeight(PlayerData p)
        {
            // Height: the larger of the climb since the last ground contact and the highest distance above the floor below.
            float climb = float.IsNaN(p.GroundRefY) || float.IsNegativeInfinity(p.ClimbPeakY) ? 0f : Mathf.Max(0f, p.ClimbPeakY - p.GroundRefY);
            return Mathf.Max(climb, p.FloorHeightPeak);
        }

        // Both numbers (time and height) are fixed when the flag is raised and never change afterwards.
        private static string AirborneText(PlayerData p, bool total = false)
        {
            bool frozen = p.AirborneFlagSeconds > 0f;
            float seconds = frozen ? p.AirborneFlagSeconds : p.AirborneTimer;
            float height = frozen && p.AirborneFlagHeight >= 0f ? p.AirborneFlagHeight : CurrentAirborneHeight(p);
            return $"Airborne {seconds:F1} s, no ground contact; {height:F1} m";
        }

        // Measures the distance to the floor below the scout (at most 4 times a second) and keeps its highest value.
        internal static void SampleAirborneHeight(PlayerData p, bool airborne)
        {
            if (!airborne)
            {
                p.FloorHeightPeak = 0f;
                p.FloorHeightNow = -1f;
                return;
            }
            float now = Time.time;
            if (now - p.FloorSampledAt < 0.25f) return;
            p.FloorSampledAt = now;
            try
            {
                if (p.PlayerComponent == null || !TryGetCharacterData(p.PlayerComponent, out object? character, out _)) return;
                if (!(character is Character peakCharacter)) return;
                float distance = Detectors.GameSampler.HeightAboveFloor(peakCharacter);
                p.FloorHeightNow = distance;
                if (distance > p.FloorHeightPeak) p.FloorHeightPeak = distance;
            }
            catch { }
        }

        // Starts the air time over from now (the clock keeps running from the same instant, so it works with either time source).
        private static void RestartAirClock(PlayerData p)
        {
            if (p.AirborneStartedAt >= 0f) p.AirborneStartedAt += p.AirborneTimer;
            p.AirborneTimer = 0f;
        }

        internal static void FlagAirborne(PlayerData p, int actorNum)
        {
            // "Not grounded" while the floor is right under the scout's feet is a ground-detection glitch (for example a
            // lobby floor), not flying: nothing to flag. Only a measured floor close below counts; no floor found = high up.
            SampleAirborneHeight(p, true);
            // A warp, respawn or revive moves the scout: the 10 s have to be counted from there, not from before it.
            if (Detectors.ExtraDetectorEngine.TeleportedRecently(actorNum, AirborneFlagThresholdSeconds))
            {
                RestartAirClock(p);
                LogSkip(actorNum, "Airborne", "they warped / respawned less than 10 s ago: the air time is counted again from now");
                return;
            }
            // No floor found and no climb either (0.0 m, as in real lobby logs) is the same glitch seen through a failed floor check.
            bool onFloor = p.FloorHeightNow >= 0f && p.FloorHeightNow < 1.0f && p.FloorHeightPeak < 1.0f;
            bool noFloorNoClimb = p.FloorHeightNow < 0f && CurrentAirborneHeight(p) < 1.0f;
            if (onFloor || noFloorNoClimb)
            {
                // Try again on the next packet (the scout may rise later); log at most every 10 s.
                p.AirborneFlagged = false;
                RestartAirClock(p);
                if (Time.time - p.AirborneReportAt >= 10f)
                {
                    p.AirborneReportAt = Time.time;
                    Instance?.Logger.LogInfo($"[Airborne] {p.PlayerName}: not grounded for {p.AirborneTimer:F1} s but standing on the floor ({p.FloorHeightNow:F1} m); not flagged.");
                    LogSkip(actorNum, "Airborne", onFloor
                        ? $"not grounded for {p.AirborneTimer:F1} s but standing on the floor ({p.FloorHeightNow:F1} m)"
                        : $"not grounded for {p.AirborneTimer:F1} s, no floor found below and no climb (0.0 m): ground check glitch");
                }
                return;
            }

            // Always shown as the threshold (10.0 s), never a long air time that built up before the flag could be raised.
            p.AirborneFlagSeconds = Mathf.Min(p.AirborneTimer, AirborneFlagThresholdSeconds);
            p.AirborneFlagHeight = CurrentAirborneHeight(p);
            Offense? before = p.Offenses.Count > 0 ? p.Offenses[0] : null;
            FlagOriginal("Airborne", actorNum, p.PlayerName, p.PlayerId, "Airborne", "High risk", AirborneText(p));
            bool added = p.Offenses.Count > 0 && !ReferenceEquals(p.Offenses[0], before) && p.Offenses[0].Detector == "Airborne";
            p.AirborneOffense = added ? p.Offenses[0] : null;
            p.AirborneReportAt = Time.time;
            // The banner now showing is this flag; it will follow the scout while they stay in the air.
            p.AirborneBannerText = added && latestWarning.Contains(" · Airborne") ? latestWarning : string.Empty;
        }

        internal static void UpdateAirborneReport(PlayerData p, bool final)
        {
            Offense? offense = p.AirborneOffense;
            if (offense == null) return;
            // The numbers are fixed at flag time, so nothing changes while the scout is still up.
            if (!final) return;
            p.AirborneReportAt = Time.time;
            string text = AirborneText(p, true);
            offense.Description = text;
            p.AirborneOffense = null;
            p.AirborneFlagSeconds = 0f;
            p.AirborneFlagHeight = -1f;
            p.AirborneBannerText = string.Empty;
            ShowNoticeBanner($"{p.PlayerName} · Airborne\n{text}  (landed)");
            LobbyLogger.Record("FLAG", $"{p.PlayerName} (actor {p.ActorNumber}) | Airborne | final | {text}");
        }
    }
}
