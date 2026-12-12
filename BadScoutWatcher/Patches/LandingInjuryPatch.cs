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

[HarmonyPatch]
public static class AntiCheatLandingInjuryPatch
{
    private static MethodBase TargetMethod()
    {
        return AccessTools.Method(typeof(CharacterAfflictions), "AddStatus")!;
    }

    [HarmonyPostfix]
    public static void Postfix(CharacterAfflictions __instance, object[] __args, bool __result)
    {
        try
        {
            // PEAK STATUSTYPE.Injury is enum value 0. Catching the status event is
            // more reliable than waiting for remote injury values to replicate.
            if (!__result || __instance == null || __args == null || __args.Length < 2 || Convert.ToInt32(__args[0]) != 0)
                return;
            if (Convert.ToSingle(__args[1]) <= 0.001f)
                return;

            object? rawCharacter = AccessTools.Field(typeof(CharacterAfflictions), "character")?.GetValue(__instance);
            Character? character = rawCharacter as Character;
            if (character == null) return;

            Photon.Realtime.Player? owner = character.IsLocal
                ? PhotonNetwork.LocalPlayer
                : character.photonView != null ? character.photonView.Owner : null;
            if (owner == null || owner.ActorNumber <= 0) return;

            int actorNum = owner.ActorNumber;
            float now = Time.time;
            if (!BadScoutWatcher.BadScoutWatcherPlugin.Players.TryGetValue(actorNum, out BadScoutWatcher.BadScoutWatcherPlugin.PlayerData? p) || p == null)
            {
                p = new BadScoutWatcher.BadScoutWatcherPlugin.PlayerData
                {
                    PlayerName = !string.IsNullOrEmpty(owner.NickName) ? owner.NickName : $"Scout #{actorNum}",
                    PlayerId = !string.IsNullOrEmpty(owner.UserId) ? owner.UserId : "0",
                    ActorNumber = actorNum,
                    NetPlayer = owner,
                    LastDecayTime = now,
                    LastCheckTime = now
                };
                BadScoutWatcher.BadScoutWatcherPlugin.Players[actorNum] = p;
            }

            p.InjuryEventCount++;
            if (p.AirborneStartedAt >= 0f)
            {
                p.AirborneInjuryObserved = true;
                p.FlingAirborneSuspected = false;
            }
            if (p.IsAirborneForLanding || p.LandingCheckPending)
                p.LandingDamageObserved = true;
        }
        catch
        {
            // Damage observation must never interfere with PEAK's affliction flow.
        }
    }
}
