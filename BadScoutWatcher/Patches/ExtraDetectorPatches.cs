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

// Feeds the extra detectors (Detection/ExtraDetectors). Each patch is skipped, instead of failing PatchAll, when the
// game method cannot be found or is ambiguous, so a game update can never break the other patches.
internal static class ExtraPatchTargets
{
    public static MethodBase? Find(Type type, string name)
    {
        try { return AccessTools.Method(type, name); }
        catch { return null; }
    }
}

[HarmonyPatch]
public static class AntiCheatJumpRpcPatch
{
    private static bool Prepare() => ExtraPatchTargets.Find(typeof(CharacterMovement), "JumpRpc") != null;

    private static MethodBase TargetMethod() => ExtraPatchTargets.Find(typeof(CharacterMovement), "JumpRpc")!;

    [HarmonyPostfix]
    public static void Postfix(CharacterMovement __instance)
    {
        BadScoutWatcher.Detectors.ExtraDetectorEngine.OnJumpRpc(__instance);
    }
}

[HarmonyPatch]
public static class AntiCheatWarpRpcPatch
{
    private static bool Prepare() => ExtraPatchTargets.Find(typeof(Character), "WarpPlayerRPC") != null;

    private static MethodBase TargetMethod() => ExtraPatchTargets.Find(typeof(Character), "WarpPlayerRPC")!;

    private static bool? gameChecksSender;

    private static bool RejectedByGame()
    {
        try
        {
            gameChecksSender ??= ExtraPatchTargets.Find(typeof(Character), "WarpPlayerRPC")?.GetParameters().Length >= 3;
            if (gameChecksSender != true) return false;
            int sender = BadScoutWatcher.BadScoutWatcherPlugin.CurrentRpcSenderActorNumber;
            if (sender <= 0) return false;
            Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
            return master != null && master.ActorNumber != sender;
        }
        catch { return false; }
    }

    [HarmonyPostfix]
    public static void Postfix(Character __instance)
    {
        // A warp that was just dropped did not move anyone, so it must not count as a warp / revive.
        if (BadScoutWatcher.Detectors.NetworkRuleEngine.ConsumeBlockedWarp()) return;
        // Newer game builds reject a WarpPlayerRPC that does not come from the host (the method returns early), so nobody moved.
        if (RejectedByGame()) return;
        BadScoutWatcher.Detectors.ExtraDetectorEngine.OnTeleportEvent(__instance);
    }
}

[HarmonyPatch]
public static class AntiCheatReviveRpcPatch
{
    private static bool Prepare() => ExtraPatchTargets.Find(typeof(Character), "RPCA_ReviveAtPosition") != null;

    private static MethodBase TargetMethod() => ExtraPatchTargets.Find(typeof(Character), "RPCA_ReviveAtPosition")!;

    [HarmonyPostfix]
    public static void Postfix(Character __instance)
    {
        BadScoutWatcher.Detectors.ExtraDetectorEngine.OnTeleportEvent(__instance);
    }
}

[HarmonyPatch]
public static class AntiCheatForceBodyPartRpcPatch
{
    private static bool Prepare() => ExtraPatchTargets.Find(typeof(Character), "RPCA_AddForceToBodyPart") != null;

    private static MethodBase TargetMethod() => ExtraPatchTargets.Find(typeof(Character), "RPCA_AddForceToBodyPart")!;

    [HarmonyPostfix]
    public static void Postfix(Character __instance)
    {
        BadScoutWatcher.Detectors.ExtraDetectorEngine.OnForceRpc(__instance, "RPCA_AddForceToBodyPart");
    }
}

[HarmonyPatch]
public static class AntiCheatForceAtPositionRpcPatch
{
    private static bool Prepare() => ExtraPatchTargets.Find(typeof(Character), "RPCA_AddForceAtPosition") != null;

    private static MethodBase TargetMethod() => ExtraPatchTargets.Find(typeof(Character), "RPCA_AddForceAtPosition")!;

    [HarmonyPostfix]
    public static void Postfix(Character __instance)
    {
        BadScoutWatcher.Detectors.ExtraDetectorEngine.OnForceRpc(__instance, "RPCA_AddForceAtPosition");
    }
}

// Feeds the network rules (Detection/ExtraDetectors/Engine/NetworkRuleEngine.cs). One prefix covers every watched RPC;
// it only observes (returns nothing, never skips the original), so game behaviour is unchanged. Each target is looked up
// by name and skipped when missing, so a game update cannot break PatchAll.
[HarmonyPatch]
public static class AntiCheatNetworkRulePatch
{
    private static readonly (string Type, string Method)[] Targets =
    {
        ("Character", "RPCA_Die"), ("Character", "RPCA_PassOut"), ("CharacterAfflictions", "RPC_PetrifyInstantly"),
        ("Character", "RPCA_Stick"), ("Character", "WarpPlayerRPC"), ("Character", "RPC_SetBlockedState"),
        ("Character", "RPCEndGame_ForceWin"), ("Player", "RPC_GetKicked"), ("RunManager", "RPC_SyncTime"), ("DayNightManager", "RPCA_SyncTime"),
        ("Character", "RPCA_AddForceToBodyPart"), ("Character", "RPCA_AddForceAtPosition"), ("Character", "RPCA_Fall"),
        ("CharacterItems", "RPC_SpawnItemInHandMaster"), ("Player", "SyncInventoryRPC"),
        ("CharacterGrabbing", "RPCA_Kick"), ("CharacterGrabbing", "RPCA_KickImpact"),
        // Commands only a scout's own game sends about itself (blocked when someone else sends them, see NetworkRuleEngine.Authorize)
        ("CharacterAfflictions", "SyncStatusesRPC"), ("CharacterAfflictions", "SyncAfflictionsRPC"), ("CharacterAfflictions", "SyncThornsRPC_Remote"),
        ("CharacterMovement", "RPCA_SetCrouch"), ("CharacterMovement", "JumpRpc"), ("CharacterMovement", "JetpackRPC"),
        ("CharacterMovement", "RocketRPC"), ("CharacterMovement", "RocketExplodeRPC"),
        ("CharacterCustomization", "CharacterDied"), ("CharacterCustomization", "CharacterPassedOut"), ("CharacterCustomization", "SetCharacterIdle_RPC"),
        ("CharacterItems", "EquipSlotRpc"), ("CharacterItems", "RPC_InitHoldingItem"), ("CharacterItems", "RefreshAllCharacterCarryWeightRPC"),
        ("Player", "RPCRemoveItemFromSlot"), ("Player", "RPC_SetInventory"),
        // Host-only commands
        ("GameUtils", "RPC_SyncAscent"), ("GameUtils", "RPC_SyncRunSettings"), ("GameUtils", "RPC_WarpToSegment"),
        ("PeakSequence", "RPCUpdateTimer"), ("PeakSequence", "SetRopeToClients"), ("EruptionSpawner", "RPCA_SpawnEruption"),
        ("LavaRising", "RPC_SyncLava"), ("WindChillZone", "RPCA_ToggleWind"), ("CharacterSpawner", "RPC_NewPlayerSpawn"),
        ("CharacterSpawner", "RPC_MiniRunPlayerSpawn"), ("AirportCheckInKiosk", "BeginIslandLoadRPC"), ("GameOverHandler", "BeginAirportLoadRPC")
    };

    private static bool Prepare() => TargetMethods().Any();

    private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
    {
        // "Player" must be the game's own class, not Photon.Realtime.Player, so types are resolved from Assembly-CSharp by name.
        Assembly game = typeof(Character).Assembly;
        foreach ((string typeName, string methodName) in Targets)
        {
            MethodBase? method = null;
            try
            {
                Type? type = game.GetType(typeName);
                if (type != null) method = AccessTools.Method(type, methodName);
            }
            catch { }
            if (method != null) yield return method;
        }
    }

    // Runs before any other mod's prefix (Priority.First), so a mod that blocks the same RPC first cannot hide it from the checks.
    // Returns false to drop an RPC the game never lets that player send (see NetworkRuleEngine.Authorize).
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    public static bool Prefix(object __instance, MethodBase __originalMethod, object[] __args)
    {
        BadScoutWatcher.Detectors.NetworkRuleEngine.OnRpc(__instance, __originalMethod.Name, __args);
        return BadScoutWatcher.Detectors.NetworkRuleEngine.Authorize(__instance, __originalMethod.Name, __args);
    }
}
