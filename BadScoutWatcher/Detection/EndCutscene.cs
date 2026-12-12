using System;
using System.Reflection;
using UnityEngine;

namespace BadScoutWatcher
{
    // The ending cutscene and the credits move every player to fixed spots (around x 16-23, z -373) and hold them there for
    // minutes, so every movement and air check fires on people who are simply part of the scene. The game marks this with
    // PeakHandler.isPlayingCinematic (set by PrepareEndCutscene, which both EndCutscene and EndCutsceneFinal call).
    // Movement and air flags are held back while it is true. Item, mod and network checks are not affected.
    public partial class BadScoutWatcherPlugin
    {
        private static Type? peakHandlerType;
        private static FieldInfo? cinematicField;
        private static bool cinematicLookupDone;
        private static UnityEngine.Object? peakHandlerObject;
        private static float nextCinematicCheck;
        private static bool cinematicNow;
        private static bool cinematicLogged;
        private static float lastCinematicAt = -1000f;
        // After the ending the game sends everyone back to the airport. The scene change destroys the handler, so the cutscene
        // is over, but the scouts "fall" from the ending void (y 5000) to the airport floor a moment later: that is not a real fall.
        private const float AfterEndGraceSeconds = 60f;

        internal static bool IsEndCutscene()
        {
            try
            {
                float now = Time.realtimeSinceStartup;
                if (now < nextCinematicCheck) return cinematicNow;
                nextCinematicCheck = now + 0.5f;

                if (!cinematicLookupDone)
                {
                    cinematicLookupDone = true;
                    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (assembly.GetName().Name?.StartsWith("Assembly-CSharp", StringComparison.Ordinal) != true) continue;
                        peakHandlerType = assembly.GetType("PeakHandler");
                        if (peakHandlerType != null) break;
                    }
                    cinematicField = peakHandlerType?.GetField("isPlayingCinematic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (peakHandlerType == null || cinematicField == null) return cinematicNow = false;
                if (peakHandlerObject == null && now - lastCinematicAt < AfterEndGraceSeconds) return cinematicNow = true;

                if (peakHandlerObject == null) peakHandlerObject = UnityEngine.Object.FindFirstObjectByType(peakHandlerType);
                bool playing = peakHandlerObject != null && cinematicField.GetValue(peakHandlerObject) is bool b && b;
                if (playing && !cinematicLogged)
                {
                    cinematicLogged = true;
                    LobbyLogger.Record("NOTE", "ending cutscene / credits started | movement and air flags are held back until the lobby ends");
                }
                if (!playing) cinematicLogged = false;
                if (playing) lastCinematicAt = now;
                return cinematicNow = playing || now - lastCinematicAt < AfterEndGraceSeconds;
            }
            catch { return cinematicNow = false; }
        }
    }
}
