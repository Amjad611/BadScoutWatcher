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
public static class AntiCheatRpcShieldPatch
{
    private const int MaxRpcCallsPerSecond = 60;
    private const float RpcRateWindowSeconds = 1f;
    private const float BlockLogCooldownSeconds = 5f;

    private sealed class RpcRateWindow
    {
        public readonly Queue<float> AcceptedCalls = new Queue<float>();
        public float NextWarningAt;
    }

    private static readonly Dictionary<int, RpcRateWindow> RateWindows = new Dictionary<int, RpcRateWindow>();
    private static readonly Dictionary<int, float> NextBlockLogAt = new Dictionary<int, float>();

    private static MethodBase TargetMethod()
    {
        return AccessTools.Method(typeof(PhotonNetwork), "ExecuteRpc", new Type[]
        {
            typeof(ExitGames.Client.Photon.Hashtable),
            typeof(Photon.Realtime.Player)
        })!;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    public static bool Prefix(ExitGames.Client.Photon.Hashtable? __0, Photon.Realtime.Player? __1, ref int __state)
    {
        __state = BadScoutWatcher.BadScoutWatcherPlugin.CurrentRpcSenderActorNumber;
        BadScoutWatcher.BadScoutWatcherPlugin.CurrentRpcSenderActorNumber = __1 != null ? __1.ActorNumber : 0;
        BadScoutWatcher.BadScoutWatcherPlugin.OnModRpc(__1, __0);

        // Optional (off by default): drop commands that are neither the game's nor from a mod you have installed.
        if (BadScoutWatcher.BadScoutWatcherPlugin.BlockUnidentifiedOn && __1 != null && !__1.IsLocal &&
            BadScoutWatcher.BadScoutWatcherPlugin.IsUnidentifiedRpc(__0, out string unidentifiedName))
        {
            BadScoutWatcher.BadScoutWatcherPlugin.LobbyNote("RPC",
                $"BLOCKED-UNIDENTIFIED {unidentifiedName} | {BadScoutWatcher.BadScoutWatcherPlugin.CleanName(__1.NickName ?? string.Empty)} (actor {__1.ActorNumber}) | not the game's and not from a mod you have installed",
                "unid" + __1.ActorNumber + unidentifiedName, 30f);
            return false;
        }

        if (BadScoutWatcher.BadScoutWatcherPlugin.ConfigShieldEnabled == null || !BadScoutWatcher.BadScoutWatcherPlugin.ConfigShieldEnabled.Value)
            return true;

        try
        {
            Photon.Realtime.Player? sender = __1;
            if (sender == null)
                return Reject(0, "unknown sender", "missing sender");

            // Locally owned RPCs are not remote input and should never be rate-limited.
            if (sender.IsLocal)
                return true;

            int actorNumber = sender.ActorNumber;
            string senderName = !string.IsNullOrEmpty(sender.NickName) ? BadScoutWatcher.BadScoutWatcherPlugin.CleanName(sender.NickName) : $"actor {actorNumber}";
            if (actorNumber <= 0)
                return Reject(actorNumber, senderName, "invalid actor number");

            ExitGames.Client.Photon.Hashtable? rpcData = __0;
            if (rpcData == null)
                return Reject(actorNumber, senderName, "missing payload");

            // Match PUN's RPC payload fields before it tries to unbox or cast them.
            if (!rpcData.ContainsKey((byte)0) || rpcData[(byte)0] is not int viewId || viewId <= 0)
                return Reject(actorNumber, senderName, "invalid view id");

            if (rpcData.ContainsKey((byte)1) && rpcData[(byte)1] is not short)
                return Reject(actorNumber, senderName, "invalid view prefix");

            if (rpcData.ContainsKey((byte)5))
            {
                if (rpcData[(byte)5] is not byte)
                    return Reject(actorNumber, senderName, "invalid RPC method index");
            }
            else if (!rpcData.ContainsKey((byte)3) || rpcData[(byte)3] is not string methodName || methodName.Length == 0)
            {
                return Reject(actorNumber, senderName, "missing RPC method name");
            }

            if (rpcData.ContainsKey((byte)4) && rpcData[(byte)4] != null && rpcData[(byte)4] is not object[])
                return Reject(actorNumber, senderName, "invalid RPC argument list");

            return AllowWithinRate(actorNumber, senderName);
        }
        catch (Exception ex)
        {
            // Fail open if this guard encounters an unexpected game or Photon type.
            Debug.LogWarning($"[BadScoutWatcher] RPC Shield inspection skipped after an error: {ex.Message}");
            return true;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, int __state)
    {
        // Restore the previous sender even when a nested RPC is rejected or throws.
        BadScoutWatcher.BadScoutWatcherPlugin.CurrentRpcSenderActorNumber = __state;
        return __exception;
    }

    private static bool AllowWithinRate(int actorNumber, string senderName)
    {
        float now = Time.unscaledTime;
        if (!RateWindows.TryGetValue(actorNumber, out RpcRateWindow? window) || window == null)
        {
            window = new RpcRateWindow();
            RateWindows[actorNumber] = window;
        }

        while (window.AcceptedCalls.Count > 0 && now - window.AcceptedCalls.Peek() >= RpcRateWindowSeconds)
            window.AcceptedCalls.Dequeue();

        if (window.AcceptedCalls.Count >= MaxRpcCallsPerSecond)
        {
            if (now >= window.NextWarningAt)
            {
                Debug.LogWarning(
                    $"[BadScoutWatcher] RPC Shield observed a high RPC rate from {senderName} (actor {actorNumber}); valid game RPCs are still being allowed.");
                window.NextWarningAt = now + BlockLogCooldownSeconds;
            }
            // A blanket cap can drop movement, spectating, or gameplay RPCs and desync
            // characters. Keep observing the rate, but never discard a structurally valid
            // game RPC here.
            return true;
        }

        window.AcceptedCalls.Enqueue(now);
        return true;
    }

    private static bool Reject(int actorNumber, string senderName, string reason)
    {
        float now = Time.unscaledTime;
        if (!NextBlockLogAt.TryGetValue(actorNumber, out float nextWarningAt) || now >= nextWarningAt)
        {
            Debug.LogWarning(
                $"[BadScoutWatcher] RPC Shield blocked malformed incoming RPC from {senderName} (actor {actorNumber}): {reason}.");
            NextBlockLogAt[actorNumber] = now + BlockLogCooldownSeconds;
        }
        return false;
    }

    public static void ForgetActor(int actorNumber)
    {
        RateWindows.Remove(actorNumber);
        NextBlockLogAt.Remove(actorNumber);
    }
}
