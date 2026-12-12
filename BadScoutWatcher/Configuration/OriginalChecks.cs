using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    // The original checks (Item Flood, Airborne, Velocity, Teleport, Landing) share the same controls and safeguards as the
    // extra detectors: an on/off switch in Settings > Extra Detectors, their points in the config file, no flags while the
    // lobby is lagging, and no flags right after a warp / revive.
    public partial class BadScoutWatcherPlugin
    {
        public struct OriginalCheck
        {
            public string Key;
            public string Name;
            public string Description;
            public int DefaultPoints;
        }

        public static readonly OriginalCheck[] OriginalChecks =
        {
            new OriginalCheck { Key = "ItemFlood", Name = "Item Flood", Description = "One player dumping a pile of items.", DefaultPoints = 30 },
            new OriginalCheck { Key = "Airborne", Name = "Airborne", Description = "Stayed in the air for 10 seconds without landing.", DefaultPoints = 15 },
            new OriginalCheck { Key = "Velocity", Name = "Velocity", Description = "Unusually high network speed.", DefaultPoints = 10 },
            new OriginalCheck { Key = "Teleport", Name = "Teleport (original)", Description = "Moved over 50 m between two checks.", DefaultPoints = 10 },
            new OriginalCheck { Key = "Landing", Name = "Landing / Fall", Description = "Landed a long fall without injury.", DefaultPoints = 5 }
        };

        public static readonly Dictionary<string, ConfigEntry<bool>> ConfigOriginalEnabled = new Dictionary<string, ConfigEntry<bool>>();
        public static readonly Dictionary<string, ConfigEntry<int>> ConfigOriginalPoints = new Dictionary<string, ConfigEntry<int>>();

        private void BindOriginalChecksConfig()
        {
            foreach (OriginalCheck check in OriginalChecks)
            {
                ConfigOriginalEnabled[check.Key] = Config.Bind("Original Checks", check.Name, false, $"{check.Name}: {check.Description} Off by default.");
                ConfigOriginalPoints[check.Key] = Config.Bind("Original Checks", check.Name + " Points", check.DefaultPoints,
                    new ConfigDescription($"Danger points one {check.Name} flag adds (0-100).", new AcceptableValueRange<int>(0, 100)));
            }
        }

        // Every original flag goes through here: switch, safeguards, then the normal FlagPlayer path.
        internal static void FlagOriginal(string key, int actorNum, string name, string id, string detector, string severity, string desc)
        {
            if (ConfigOriginalEnabled.TryGetValue(key, out ConfigEntry<bool>? enabled) && enabled != null && !enabled.Value) return;

            if (key == "Airborne" || key == "Landing")
            {
                if (HasHoverItem(actorNum)) return;
                LogLoadout(actorNum, detector);
            }

            if (key != "ItemFlood")
            {
                if (IsEndCutscene()) { LogSkip(actorNum, detector, "the ending cutscene / credits is playing"); return; }
                if (IsLagging()) { LogSkip(actorNum, detector, "the lobby is lagging (high ping or a game hitch)"); return; }
                if (Detectors.ExtraDetectorEngine.TeleportedRecently(actorNum, 1.5)) { LogSkip(actorNum, detector, "they warped / were revived a moment ago"); return; }
            }

            int points = 0;
            foreach (OriginalCheck check in OriginalChecks) if (check.Key == key) points = check.DefaultPoints;
            if (ConfigOriginalPoints.TryGetValue(key, out ConfigEntry<int>? configured) && configured != null) points = configured.Value;
            if (points <= 0) return;

            FlagPlayer(actorNum, name, id, detector, severity, desc, points);
        }
    }
}
