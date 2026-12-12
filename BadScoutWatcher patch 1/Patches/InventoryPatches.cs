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

[HarmonyPatch(typeof(Player), "AddItem")]
public static class AntiCheatInventoryAddPatch
{
    [HarmonyPostfix]
    public static void Postfix(Player __instance, bool __result, ItemInstanceData __1, ref ItemSlot __2)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorInventoryAdd(__instance, __result, __1, __2);
    }
}

[HarmonyPatch(typeof(Player), "SyncInventoryRPC")]
public static class AntiCheatInventorySyncPatch
{
    [HarmonyPrefix]
    public static void Prefix(Player __instance, ref HashSet<Guid> __state)
    {
        __state = BadScoutWatcher.BadScoutWatcherPlugin.CaptureInventoryItemGuids(__instance);
    }

    [HarmonyPostfix]
    public static void Postfix(Player __instance, HashSet<Guid> __state)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorInventorySync(__instance, __state);
    }
}
