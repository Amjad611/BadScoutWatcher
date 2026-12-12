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

[HarmonyPatch(typeof(Item), "SetItemInstanceDataRPC")]
public static class AntiCheatItemOriginPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item __instance, ItemInstanceData __0)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorItemInstanceData(__instance, __0);
    }
}

[HarmonyPatch]
public static class AntiCheatItemSpawnPatch
{
    private static MethodBase TargetMethod()
    {
        return AccessTools.Method(typeof(PhotonNetwork), "NetworkInstantiate", new Type[] { typeof(ExitGames.Client.Photon.Hashtable), typeof(Photon.Realtime.Player) })!;
    }

    [HarmonyPrefix]
    public static void Prefix(ExitGames.Client.Photon.Hashtable __0, Photon.Realtime.Player __1)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorSpawnMessage(__0, __1);
    }

    [HarmonyPostfix]
    public static void Postfix(ExitGames.Client.Photon.Hashtable __0, Photon.Realtime.Player __1, GameObject __result)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorNetworkInstantiation(__1, __result);
    }
}

public struct AntiCheatDropSlotState
{
    public bool HadItem;
    public ItemInstanceData? ItemData;
}

[HarmonyPatch(typeof(CharacterItems), "DropItemRpc")]
public static class AntiCheatDropItemRpcPatch
{
    [HarmonyPrefix]
    public static void Prefix(CharacterItems __instance, ref bool __state)
    {
        __state = BadScoutWatcher.BadScoutWatcherPlugin.HasItemToDrop(__instance);
    }

    [HarmonyPostfix]
    public static void Postfix(CharacterItems __instance, bool __state, ItemInstanceData __5)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorDropFromCharacterItems(__instance, __state, __5);
    }
}

[HarmonyPatch(typeof(CharacterItems), "DropItemFromSlotRPC")]
public static class AntiCheatDropItemFromSlotPatch
{
    [HarmonyPrefix]
    public static void Prefix(CharacterItems __instance, byte __0, ref AntiCheatDropSlotState __state)
    {
        __state.HadItem = BadScoutWatcher.BadScoutWatcherPlugin.HasItemInDropSlot(__instance, __0);
        __state.ItemData = BadScoutWatcher.BadScoutWatcherPlugin.GetItemDataInDropSlot(__instance, __0);
    }

    [HarmonyPostfix]
    public static void Postfix(CharacterItems __instance, AntiCheatDropSlotState __state)
    {
        BadScoutWatcher.BadScoutWatcherPlugin.MonitorDropFromCharacterItems(__instance, __state.HadItem, __state.ItemData);
    }
}
