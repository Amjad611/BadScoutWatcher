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
        public static ConfigEntry<bool>? ConfigExtraDetectors;
        public static readonly Dictionary<string, ConfigEntry<bool>> ConfigDetectors = new Dictionary<string, ConfigEntry<bool>>();
        public static readonly Dictionary<string, ConfigEntry<float>> ConfigDetectorWeights = new Dictionary<string, ConfigEntry<float>>();

        // Called from Awake: one on/off setting per extra detector (BepInEx config section "Extra Detectors").
        private void BindDetectorConfig()
        {
            ConfigExtraDetectors = Config.Bind("Extra Detectors", "Enabled", true,
                "Master switch for the extra detectors (movement, voice and shoving checks).");
            foreach (string id in Detectors.ExtraDetectorCatalog.Implemented)
            {
                ConfigDetectors[id] = Config.Bind("Extra Detectors", id,
                    Detectors.ExtraDetectorCatalog.DefaultOn(id),
                    $"{Detectors.DetectorIds.DisplayName(id)} ({Detectors.DetectorIds.Reliability(id)}): {Detectors.ExtraDetectorCatalog.Describe(id)}");
                // "Weight": strength of one hit, 0-1. Points per flag: 5 for a weight under about 0.38, otherwise 15 (10 for Cold/heat, Hunger, Stamina and Replayed clip).
                ConfigDetectorWeights[id] = Config.Bind("Extra Detectors", id + " Weight",
                    Detectors.ExtraDetectorCatalog.DefaultWeight(id),
                    new ConfigDescription($"Strength of one {Detectors.DetectorIds.DisplayName(id)} flag, 0-1 (a flag is worth 5 points at a low weight and 15 at a higher one). The default is shown.",
                        new AcceptableValueRange<float>(0f, 1f)));
            }
        }

        internal static void LogExtraInfo(string message)
        {
            Instance?.Logger.LogInfo(message);
        }

        internal static void LogExtraWarning(string message)
        {
            Instance?.Logger.LogWarning(message);
        }
    }
}
