using System;
using BepInEx.Configuration;

namespace BadScoutWatcher.Detectors
{
    /// <summary>Which extra detectors exist, their defaults and how their hits are scored.</summary>
    internal static class ExtraDetectorCatalog
    {
        // Order shown in the Settings page.
        public static readonly string[] Implemented =
        {
            DetectorIds.Teleport, DetectorIds.Fling, DetectorIds.GroundedInAir, DetectorIds.DefyGravity,
            DetectorIds.ForceSpam, DetectorIds.Replay, DetectorIds.Earrape, DetectorIds.Speed,
            DetectorIds.SuperJump, DetectorIds.Flight, DetectorIds.Landing, DetectorIds.Stamina,
            DetectorIds.Hunger, DetectorIds.ColdHeat, DetectorIds.Noclip, DetectorIds.NotSpeech,
            DetectorIds.Nonstop, DetectorIds.VoidPosition, DetectorIds.HostOnlySpawn,
            // Network rules (RPCs the game never sends / sends only from the host).
            DetectorIds.Puppeteer, DetectorIds.ForcedMute, DetectorIds.ForceWin, DetectorIds.HostKick,
            DetectorIds.HostTimer, DetectorIds.HugeForce, DetectorIds.SelfWarp, DetectorIds.SpawnRequest
        };

        // Every extra detector starts enabled. The false-flag safeguards (exemptions, lag pause, 0.6 s warp hold,
        // repeat-before-flag for weaker checks, per-player cooldowns) stay active; each switch can still be turned off.
        public static bool DefaultOn(string id)
        {
            return true;
        }

        public static string Describe(string id)
        {
            switch (id)
            {
                case DetectorIds.Teleport: return "Moved a huge distance in a single update.";
                case DetectorIds.Fling: return "Jittered back and forth across large distances (fling cheat).";
                case DetectorIds.GroundedInAir: return "Game reports 'on the ground' while high above any floor.";
                case DetectorIds.DefyGravity: return "Kept rising or floated in the air instead of falling.";
                case DetectorIds.ForceSpam: return "Rapidly shoved another player many times.";
                case DetectorIds.Replay: return "Played the same voice clip again (soundboard / replay).";
                case DetectorIds.Earrape: return "Blasted clipping-loud audio over voice chat.";
                case DetectorIds.Speed: return "Ran faster than possible on the ground.";
                case DetectorIds.SuperJump: return "Jumped far higher than a normal jump from flat ground.";
                case DetectorIds.Flight: return "Stayed airborne without falling (overlaps Airborne).";
                case DetectorIds.Landing: return "Survived a very long fall unhurt (overlaps Landing check).";
                case DetectorIds.Stamina: return "Stamina never dropped while sprinting or climbing.";
                case DetectorIds.Hunger: return "Hunger never rose for several minutes.";
                case DetectorIds.ColdHeat: return "Cold/heat never rose while nearby scouts were freezing/overheating.";
                case DetectorIds.Noclip: return "Moved through solid terrain (experimental).";
                case DetectorIds.NotSpeech: return "Voice chat audio with no speech rhythm.";
                case DetectorIds.Nonstop: return "Microphone never paused.";
                case DetectorIds.VoidPosition: return "Their position stays far below the map (hidden in the void, an invisibility cheat). Not flagged if they were warped there.";
                case DetectorIds.HostOnlySpawn: return "Created an object only the host may create (ghost ball or petrified scout).";
                case DetectorIds.Puppeteer: return "Controlled another scout: made them die, pass out, turn to stone, stick or teleport.";
                case DetectorIds.ForcedMute: return "Disabled: the game now sends the block-state command itself, so it is only logged.";
                case DetectorIds.ForceWin: return "Sent the developer command that ends the run and deletes saves.";
                case DetectorIds.HostKick: return "Tried to kick a player without being the host.";
                case DetectorIds.HostTimer: return "Changed the run timer or the time of day without being the host.";
                case DetectorIds.HugeForce: return "Shoved or knocked down another scout with a force the game never uses.";
                case DetectorIds.SelfWarp: return "Teleported themselves with no warp item, checkpoint or level change.";
                case DetectorIds.SpawnRequest: return "Asked the host to spawn an item in their hand that the game would not.";
                default: return DetectorIds.DisplayName(id);
            }
        }

        // Strong / Proof hits count on the first sighting (except the three listed below); Medium / Weak hits and those
        // three must repeat within two minutes.
        public static int SightingsNeeded(string id)
        {
            // Lenient: these run without being able to see every legitimate cause (wind, props, soundboards in
            // a loop), so they too must repeat before a flag is raised.
            if (id == DetectorIds.DefyGravity || id == DetectorIds.GroundedInAir || id == DetectorIds.Replay ||
                id == DetectorIds.SelfWarp || id == DetectorIds.SpawnRequest || id == DetectorIds.HostTimer) return 2;
            string reliability = DetectorIds.Reliability(id);
            return reliability == "Strong" || reliability == "Proof" ? 1 : 2;
        }

        public static double CooldownSeconds(string id)
        {
            string reliability = DetectorIds.Reliability(id);
            return reliability == "Strong" || reliability == "Proof" ? 5.0 : 20.0;
        }

        public static string Severity(string id)
        {
            switch (DetectorIds.Reliability(id))
            {
                case "Proof":
                case "Strong": return "High risk";
                case "Medium": return "Medium risk";
                default: return "Low risk";
            }
        }

        // Default weights per detector.
        public static float DefaultWeight(string id)
        {
            switch (id)
            {
                case DetectorIds.Puppeteer: case DetectorIds.HostKick: case DetectorIds.ForcedMute: case DetectorIds.ForceWin: return 1f;
                case DetectorIds.ForceSpam: case DetectorIds.SelfWarp: case DetectorIds.Stamina: case DetectorIds.Hunger:
                case DetectorIds.Replay: case DetectorIds.DefyGravity: return 0.5f;
                case DetectorIds.Flight: return 0.15f;
                case DetectorIds.Noclip: case DetectorIds.Earrape: case DetectorIds.NotSpeech: case DetectorIds.Speed: return 0.3f;
                case DetectorIds.Teleport: return 0.35f;
                case DetectorIds.Landing: case DetectorIds.ColdHeat: return 0.4f;
                case DetectorIds.Nonstop: return 0.25f;
                case DetectorIds.SuperJump: return 0.25f;
                case DetectorIds.HostTimer: case DetectorIds.SpawnRequest: case DetectorIds.Fling: case DetectorIds.GroundedInAir: return 0.6f;
                case DetectorIds.HugeForce: return 0.7f;
                case DetectorIds.HostOnlySpawn: return 0.7f;
                case DetectorIds.VoidPosition: return 0.6f;
                default: return 0.5f;
            }
        }

        // A hit's own weight, scaled by how far the configured weight is from the default (so the default changes nothing).
        public static int PointsFor(string id, float hitWeight)
        {
            float factor = 1f;
            if (BadScoutWatcherPlugin.ConfigDetectorWeights.TryGetValue(id, out ConfigEntry<float>? entry) && entry != null)
            {
                float baseline = DefaultWeight(id);
                if (baseline > 0f) factor = entry.Value / baseline;
            }
            int points = Points(hitWeight * factor);
            // Cold/heat, Hunger, Stamina and Replayed clip are worth 10 instead of 15.
            if (points == 15 && (id == DetectorIds.ColdHeat || id == DetectorIds.Hunger || id == DetectorIds.Stamina || id == DetectorIds.Replay)) points = 10;
            return points;
        }

        public static int Points(float weight)
        {
            // Two sizes, 5 or 15: weight x 20 rounded to the nearest multiple of 5 would give 5, 10 or 15, and the 10 step is raised to 15.
            int steps = (int)Math.Round(weight * 20f / 5f, MidpointRounding.AwayFromZero);
            return Math.Max(1, Math.Min(3, steps)) == 1 ? 5 : 15;
        }

        public static bool IsNetwork(string id)
        {
            return id == DetectorIds.Puppeteer || id == DetectorIds.ForcedMute || id == DetectorIds.ForceWin ||
                   id == DetectorIds.HostKick || id == DetectorIds.HostTimer || id == DetectorIds.HugeForce ||
                   id == DetectorIds.SelfWarp || id == DetectorIds.SpawnRequest || id == DetectorIds.HostOnlySpawn;
        }

        /// <summary>Flags that take the threat meter straight to 100%: the network ones above, and Noclip (a movement check, still held back during lag and cutscenes).</summary>
        public static bool FullThreat(string id) => IsNetwork(id) || id == DetectorIds.Noclip;

        public static bool IsVoice(string id)
        {
            return id == DetectorIds.Replay || id == DetectorIds.Earrape || id == DetectorIds.NotSpeech || id == DetectorIds.Nonstop;
        }
    }
}
