using System;
using System.Collections.Generic;
using System.Reflection;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// Watches incoming RPCs for things the game itself never sends ("proof" and "strong" network signals).
    /// It works on the host and on clients: the sender of every RPC is known while Photon executes it, so the check
    /// runs on whichever machine receives the RPC. Lenient safeguards:
    ///  - nothing is judged for 10 s after joining a room (buffered RPCs replayed to a late joiner);
    ///  - senders who already left the room are ignored;
    ///  - a player who was the host in the last 30 s still counts as host (host migration);
    ///  - self-warps are held for 3 s and dropped if other players warped at the same moment (level change).
    /// </summary>
    internal static class NetworkRuleEngine
    {
        private const double JoinGraceSeconds = 10.0;
        private const double HostGraceSeconds = 30.0;
        private const double WarpItemMemorySeconds = 60.0;
        private const double GroupWarpSeconds = 3.0;
        private const float MinSelfWarpDistance = 10f;
        private const float SpawnPointRadius = 20f;

        private struct PendingWarp
        {
            public int Actor;
            public Hit Hit;
            public double Due;
        }

        private static readonly Dictionary<int, double> HostedAt = new Dictionary<int, double>();
        private static readonly Dictionary<int, double> LastWarpAt = new Dictionary<int, double>();
        private static readonly Dictionary<int, double> WarpItemSeenAt = new Dictionary<int, double>();
        private static readonly List<PendingWarp> PendingWarps = new List<PendingWarp>();
        // Who a scout warped and when, to catch one scout teleporting several others at once (no item does that).
        private static readonly Dictionary<int, List<KeyValuePair<double, int>>> WarpedOthers = new Dictionary<int, List<KeyValuePair<double, int>>>();
        private const double MassWarpSeconds = 2.0;
        private const int MassWarpTargets = 3;
        private static object? roomRef;
        private static double roomSeenAt = double.NegativeInfinity;
        private static int lastMaster;
        private static string? segment;
        private static double segmentChangedAt = double.NegativeInfinity;
        private static double lastSlowTick;
        private static Type? mapHandlerType;
        private static bool mapHandlerLooked;
        private static PropertyInfo? grappleItemProperty;
        private static bool grappleLooked;

        private static readonly string[] NetworkIds =
        {
            DetectorIds.Puppeteer, DetectorIds.ForcedMute, DetectorIds.ForceWin, DetectorIds.HostKick,
            DetectorIds.HostTimer, DetectorIds.HugeForce, DetectorIds.SelfWarp, DetectorIds.SpawnRequest
        };

        private static bool AnyEnabled()
        {
            foreach (string id in NetworkIds)
                if (ExtraDetectorEngine.IsEnabled(id)) return true;
            return false;
        }

        // ---- Per-frame bookkeeping (called from ExtraDetectorEngine.Tick) -------------------------------------

        internal static void Tick(double now)
        {
            object? room = PhotonNetwork.CurrentRoom;
            if (!ReferenceEquals(room, roomRef))
            {
                roomRef = room;
                roomSeenAt = now;
                HostedAt.Clear();
                LastWarpAt.Clear();
                WarpItemSeenAt.Clear();
                PendingWarps.Clear();
                WarpedOthers.Clear();
                KickWindowUntil.Clear();
                lastMaster = 0;
            }

            Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
            int masterActor = master != null ? master.ActorNumber : 0;
            if (masterActor != lastMaster)
            {
                if (lastMaster > 0) HostedAt[lastMaster] = now;
                lastMaster = masterActor;
            }

            for (int i = PendingWarps.Count - 1; i >= 0; i--)
            {
                PendingWarp pending = PendingWarps[i];
                if (now < pending.Due) continue;
                PendingWarps.RemoveAt(i);
                bool group = false;
                foreach (KeyValuePair<int, double> other in LastWarpAt)
                {
                    if (other.Key != pending.Actor && Math.Abs(other.Value - pending.Hit.Time) <= GroupWarpSeconds) { group = true; break; }
                }
                if (group)
                {
                    BadScoutWatcherPlugin.LogExtraInfo($"[Extra] Dropped SelfWarp for actor {pending.Actor}: other players warped at the same moment.");
                    BadScoutWatcherPlugin.LogSkip(pending.Actor, "Self warp", "other players warped at the same moment");
                    continue;
                }
                ExtraDetectorEngine.SubmitNetworkHit(pending.Actor, pending.Hit);
            }

            if (now - lastSlowTick >= 1.0)
            {
                lastSlowTick = now;
                string? current = ReadSegment();
                if (current != null && segment != null && current != segment) segmentChangedAt = now;
                if (current != null) segment = current;
            }
        }

        /// <summary>Remembers that a player held a warp item, so a later self-warp is explained.</summary>
        internal static void NoteCharacter(ExtraPlayerState st, double now)
        {
            Character? character = st.Character;
            if (character == null || !GameFields.Alive(character)) return;
            object? item = GameFields.Get(character.data, "currentItem");
            if (!GameFields.Alive(item)) return;
            string name = item!.GetType().Name + " " + ((item as UnityEngine.Object)?.name ?? string.Empty);
            string lower = name.ToLowerInvariant();
            bool warpItem = lower.Contains("warp") || lower.Contains("teleport") || lower.Contains("portal");
            if (!warpItem && item is Component component) warpItem = component.GetComponent<Peak.WarpOnThrow>() != null;
            if (warpItem) WarpItemSeenAt[st.Actor] = now;
        }

        private static readonly HashSet<long> BlockedStateTraced = new HashSet<long>();

        private static void TraceBlockedState(int sender, int targetOwner, object[]? args)
        {
            try
            {
                if (!BlockedStateTraced.Add(((long)sender << 32) | (uint)targetOwner)) return;
                string values = args == null ? "no arguments" : string.Join(", ", System.Array.ConvertAll(args, a => a == null ? "null" : a.GetType().Name + "=" + a));
                BadScoutWatcherPlugin.LogExtraInfo($"[RpcTrace] RPC_SetBlockedState | from actor {sender} | target owner actor {targetOwner} | {values}");
                BadScoutWatcherPlugin.LobbyNote("RPC", $"RPC_SetBlockedState | from actor {sender} | target owner actor {targetOwner} | {values}");
            }
            catch { }
        }

        internal static void Forget(int actor)
        {
            HostedAt.Remove(actor);
            LastWarpAt.Remove(actor);
            WarpItemSeenAt.Remove(actor);
            PendingWarps.RemoveAll(p => p.Actor == actor);
        }

        internal static void Shutdown()
        {
            BlockedStateTraced.Clear();
            HostedAt.Clear();
            LastWarpAt.Clear();
            WarpItemSeenAt.Clear();
            PendingWarps.Clear();
            KickWindowUntil.Clear();
            BlockedWarps.Clear();
            roomRef = null;
        }

        // ---- RPC input -------------------------------------------------------------------------------------

        /// <summary>Called from a Harmony prefix, before the RPC takes effect, so the facts describe the state it was sent in.</summary>
        internal static void OnRpc(object instance, string method, object[]? args)
        {
            if (!ExtraDetectorEngine.MasterEnabled || !AnyEnabled()) return;
            try
            {
                int sender = BadScoutWatcherPlugin.CurrentRpcSenderActorNumber;
                Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
                Photon.Realtime.Room? room = PhotonNetwork.CurrentRoom;
                if (sender <= 0 || local == null || room == null || sender == local.ActorNumber) return;
                ExtraDetectorEngine.RpcsSeen++;
                double now = WatchClock.Now;
                if (now - roomSeenAt < JoinGraceSeconds) return;
                if (room.Players == null || !room.Players.ContainsKey(sender)) return; // buffered RPC from someone who left

                Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
                ExtraPlayerState st = ExtraDetectorEngine.GetState(sender);

                Character? target = ResolveCharacter(instance);
                PhotonView? view = target != null ? target.photonView : null;
                Photon.Realtime.Player? owner = view != null ? view.Owner : null;
                if (target == null && instance.GetType().Name == "Player")
                {
                    view = GameFields.Get(instance, "view") as PhotonView;
                    owner = view != null ? view.Owner : null;
                }

                var facts = new RpcFacts
                {
                    Time = now,
                    Method = method,
                    SenderActor = sender,
                    SenderIsHost = master != null && master.ActorNumber == sender,
                    SenderWasHostRecently = HostedAt.TryGetValue(sender, out double hostedAt) && now - hostedAt < HostGraceSeconds,
                    TargetOwnerActor = owner != null ? owner.ActorNumber : 0,
                    TargetIsCharacter = target != null,
                    TargetName = owner != null && !string.IsNullOrEmpty(owner.NickName) ? owner.NickName : "another scout"
                };

                switch (method)
                {
                    case "RPCA_Die":
                    case "RPCA_PassOut":
                    case "RPC_PetrifyInstantly":
                    case "RPCA_Stick":
                        if (target == null) return;
                        // Lenient: if the game says this scout may be eaten, a death sent by someone else is not proof.
                        facts.CannibalismPossible = GameFields.Bool(target.data, "cannibalismPermitted");
                        Submit(sender, NetRules.Puppeteer(in facts));
                        break;

                    case "WarpPlayerRPC":
                        if (target == null || args == null || args.Length < 1 || !(args[0] is Vector3 destination)) return;
                        HandleWarp(st, target, facts, destination, now);
                        break;

                    case "RPC_SetBlockedState":
                        // Checked in the current Assembly-CSharp.dll: the game has no code that sends this RPC. A lobby log
                        // still showed every player sending it to another at join, so something else (most likely a mod all
                        // of them run) sends it. That makes it useless as proof: only recorded, once per sender and target,
                        // so the arguments can be checked from a log.
                        TraceBlockedState(sender, facts.TargetOwnerActor, args);
                        break;

                    case "SyncInventoryRPC":
                        // Trace only. The game itself sends someone else's inventory when a scout takes an item out of a worn
                        // backpack, so a sender who is not the owner is not proof. The lines let a log show what a real
                        // "give items" cheat looks like before a rule is written.
                        if (!facts.SenderIsHost && facts.TargetOwnerActor > 0 && facts.TargetOwnerActor != sender)
                            BadScoutWatcherPlugin.LobbyNote("RPC", $"SyncInventoryRPC | from actor {sender} onto the inventory of actor {facts.TargetOwnerActor} (not the owner, not the host) | forced: {(args != null && args.Length > 1 ? args[1] : "?")}",
                                "inv" + sender + ">" + facts.TargetOwnerActor, 30f);
                        break;

                    case "RPCEndGame_ForceWin":
                        Submit(sender, NetRules.NeverSent(in facts));
                        break;

                    case "RPC_GetKicked":
                    case "RPC_SyncTime":
                    case "RPCA_SyncTime":
                        Submit(sender, NetRules.HostOnly(in facts, 0.6f));
                        break;

                    case "RPCA_AddForceToBodyPart":
                    case "RPCA_AddForceAtPosition":
                    case "RPCA_Fall":
                        if (target == null || args == null) return;
                        // RPCA_AddForceToBodyPart(part, force, torque) -> force is arg 1; RPCA_AddForceAtPosition(force, position, radius)
                        // -> force is arg 0; RPCA_Fall(seconds, shake) -> seconds is arg 0 (checked in Assembly-CSharp.dll).
                        if (method == "RPCA_AddForceToBodyPart" && args.Length >= 2 && args[1] is Vector3 bodyForce) facts.ForceMagnitude = bodyForce.magnitude;
                        else if (method == "RPCA_AddForceAtPosition" && args.Length >= 1 && args[0] is Vector3 positionForce) facts.ForceMagnitude = positionForce.magnitude;
                        else if (method == "RPCA_Fall" && args.Length >= 1 && args[0] is float fall) facts.FallSeconds = fall;
                        else return;
                        ExtraDetectorEngine.ForceExemptions(st, target, out bool hook, out bool held);
                        facts.SenderHoldingRescueHook = hook;
                        facts.TargetHeldByCreature = held;
                        Submit(sender, NetRules.ImpossibleForce(in facts, 0.7f));
                        break;

                    case "RPC_SpawnItemInHandMaster":
                        if (args == null || args.Length < 1 || !(args[0] is string itemName) || string.IsNullOrEmpty(itemName)) return;
                        facts.Detail = itemName;
                        facts.SpawnItemAllowed = SpawnInHandAllowed(itemName);
                        Submit(sender, NetRules.SpawnInHand(in facts, 0.6f));
                        break;
                }
            }
            catch (Exception ex)
            {
                BadScoutWatcherPlugin.LogExtraWarning($"[Extra] Network rule check failed for {method}: {ex.Message}");
            }
        }

        private static void Submit(int sender, Hit? hit)
        {
            if (hit != null) ExtraDetectorEngine.SubmitNetworkHit(sender, hit);
        }

        private static Character? ResolveCharacter(object instance)
        {
            if (instance is Character character) return character;
            string typeName = instance.GetType().Name;
            if (typeName == "CharacterAfflictions") return GameFields.Get(instance, "character") as Character;
            return null;
        }

        // ---- Warps -------------------------------------------------------------------------------------------

        private static void HandleWarp(ExtraPlayerState st, Character target, RpcFacts facts, Vector3 destination, double now)
        {
            int sender = facts.SenderActor;
            Vector3 before = target.transform.position;

            // Someone warping another scout: a thrown warp item is the only legitimate way.
            if (facts.TargetOwnerActor != sender)
            {
                if (!facts.SenderIsHost && facts.TargetOwnerActor > 0)
                {
                    if (!WarpedOthers.TryGetValue(sender, out List<KeyValuePair<double, int>>? recent) || recent == null)
                    {
                        recent = new List<KeyValuePair<double, int>>();
                        WarpedOthers[sender] = recent;
                    }
                    recent.RemoveAll(old => now - old.Key > MassWarpSeconds);
                    recent.Add(new KeyValuePair<double, int>(now, facts.TargetOwnerActor));
                    var distinct = new HashSet<int>();
                    foreach (KeyValuePair<double, int> entry in recent) distinct.Add(entry.Value);
                    if (distinct.Count >= MassWarpTargets)
                    {
                        recent.Clear();
                        Submit(sender, new Hit(DetectorIds.Puppeteer, 1f,
                            $"teleported {distinct.Count} scouts at once (sent WarpPlayerRPC on scouts they don't control)",
                            $"method=WarpPlayerRPC targets={distinct.Count} within {MassWarpSeconds:0}s", now, proof: true));
                        return;
                    }
                }
                bool ownsThrown = OwnsThrownWarpItem(sender, target);
                bool anyItem = !ownsThrown && AnyWarpItemInScene();
                facts.SenderOwnsThrownWarpItemOfTarget = ownsThrown || anyItem;
                if (anyItem) BadScoutWatcherPlugin.LogSkip(sender, "Puppeteer", $"sent WarpPlayerRPC on {facts.TargetName}, but a warp item exists somewhere in the scene, so it counts as explained");
                Submit(sender, NetRules.Puppeteer(in facts));
                return;
            }

            // Warping yourself: record it first so other players' warps at the same moment can be matched.
            LastWarpAt[sender] = now;
            if (!ExtraDetectorEngine.IsEnabled(DetectorIds.SelfWarp)) return;
            float distance = Vector3.Distance(before, destination);
            if (distance < MinSelfWarpDistance || !PeakContext.InRun()) return;

            object? data = target.data;
            facts.WarpDistance = distance;
            facts.SenderUsedWarpItemRecently = AnyWarpItemInScene() ||
                                               (WarpItemSeenAt.TryGetValue(sender, out double seen) && now - seen < WarpItemMemorySeconds);
            facts.RecentSegmentChange = now - segmentChangedAt < 120.0;
            facts.TargetNearSpawnPoint = NearSpawnPoint(before) || NearSpawnPoint(destination);
            facts.SenderRescued = PeakContext.BeingHauled(target) || GameFields.Bool(data, "dead") || GameFields.Bool(data, "passedOut") ||
                                  GameFields.Bool(data, "fullyPassedOut") || GameFields.Bool(data, "isCarried") || GameFields.Bool(target, "inAirport");

            Hit? hit = NetRules.SelfWarp(in facts, 0.5f);
            if (hit != null) PendingWarps.Add(new PendingWarp { Actor = sender, Hit = hit, Due = now + GroupWarpSeconds });
        }

        private static bool AnyWarpItemInScene()
        {
            try { return UnityEngine.Object.FindObjectsByType<Peak.WarpOnThrow>(FindObjectsSortMode.None).Length > 0; }
            catch { return true; } // cannot tell -> treat as explained
        }

        private static bool OwnsThrownWarpItem(int senderActor, Character target)
        {
            try
            {
                foreach (Peak.WarpOnThrow warp in UnityEngine.Object.FindObjectsByType<Peak.WarpOnThrow>(FindObjectsSortMode.None))
                {
                    if (warp == null) continue;
                    Item? item = warp.GetComponent<Item>();
                    if (item == null || item.photonView == null || item.photonView.Owner == null) continue;
                    if (item.photonView.Owner.ActorNumber == senderActor && (GameFields.Get(item, "lastThrownCharacter") as Character) == target) return true;
                }
            }
            catch { return true; }
            return false;
        }

        private static bool NearSpawnPoint(Vector3 position)
        {
            try
            {
                foreach (SpawnPoint point in SpawnPoint.allSpawnPoints)
                {
                    if (point != null && (point.transform.position - position).sqrMagnitude <= SpawnPointRadius * SpawnPointRadius) return true;
                }
            }
            catch { return true; }
            return false;
        }

        // ---- Blocking ------------------------------------------------------------------------------------------

        private static readonly Dictionary<int, double> KickWindowUntil = new Dictionary<int, double>();
        private static PropertyInfo? kickModeProperty;
        private static bool kickModeLooked;
        private static bool blockedWarpPending;
        internal static int BlockedCount;
        private const double KickWindowSeconds = 3.0;

        /// <summary>True once after a WarpPlayerRPC was dropped, so the warp postfix does not count it as a warp.</summary>
        internal static bool ConsumeBlockedWarp()
        {
            bool value = blockedWarpPending;
            blockedWarpPending = false;
            return value;
        }

        private static bool KickModeOn(object instance)
        {
            try
            {
                if (!kickModeLooked)
                {
                    kickModeLooked = true;
                    kickModeProperty = instance.GetType().GetProperty("isKickMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (kickModeProperty == null) return true; // cannot tell -> allow
                if (kickModeProperty.GetValue(instance) is bool on && on) return true;
                // The game's own check reads the default settings while a scout is in the airport / ending area, so it can say
                // "off" while the host's run really has kick mode on. Also read the run's own value (second argument true).
                return RunKickValueIsOn();
            }
            catch { return true; }
        }

        private static MethodInfo? runSettingsGetValue;
        private static string? kickSettingKey;
        private static bool runSettingsLooked;

        // The game's own getter is RunSettings.GetValue<SETTINGTYPE>(value 10200, false); the settings are stored by the enum member's
        // NAME (Dictionary<string, RunSetting>), so the run's own value is read with GetValue(string, true).
        private static bool RunKickValueIsOn()
        {
            try
            {
                if (!runSettingsLooked)
                {
                    runSettingsLooked = true;
                    foreach (System.Reflection.Assembly assembly in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (assembly.GetName().Name?.StartsWith("Assembly-CSharp", System.StringComparison.Ordinal) != true) continue;
                        System.Type? t = assembly.GetType("RunSettings");
                        if (t == null) continue;
                        runSettingsGetValue = t.GetMethod("GetValue", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string), typeof(bool) }, null);
                        System.Type? settingType = assembly.GetType("SETTINGTYPE");
                        if (settingType != null && settingType.IsEnum) kickSettingKey = System.Enum.GetName(settingType, System.Enum.ToObject(settingType, 10200));
                        break;
                    }
                    if (runSettingsGetValue == null || kickSettingKey == null)
                        LobbyLogger.Record("KICKRULE", "cannot read the lobby's kick setting (RunSettings.GetValue or SETTINGTYPE 10200 not found); kicks are allowed");
                }
                if (runSettingsGetValue == null || kickSettingKey == null) return true; // cannot tell -> allow
                return runSettingsGetValue.Invoke(null, new object[] { kickSettingKey, true }) is int v && v == 1;
            }
            catch { return true; }
        }

        /// <summary>The ending scene (everyone placed around x 16-23, z -373) is not judged: the kick setting is unreliable there.</summary>
        private static bool InEndingArea(object instance)
        {
            try
            {
                Character? c = ResolveCharacter(instance);
                if (c == null) return false;
                Vector3 pos = c.transform.position;
                return pos.z < -300f && pos.y < 50f && pos.x > 0f && pos.x < 40f;
            }
            catch { return false; }
        }

        // Actor number of the player who owns the object an RPC runs on (a character, or the game's Player object); 0 if unknown.
        private static int OwnerActorOf(object instance, Character? character)
        {
            try
            {
                PhotonView? view = character != null ? character.photonView : null;
                if (view == null && instance is MonoBehaviourPun pun) view = pun.photonView;
                if (view == null) view = GameFields.Get(instance, "view") as PhotonView;
                if (view == null && GameFields.Get(instance, "character") is Character c) view = c.photonView;
                return view != null && view.Owner != null ? view.Owner.ActorNumber : 0;
            }
            catch { return 0; }
        }

        // ---- Shield bypass: a teleport we dropped that happened anyway ---------------------------------------------

        private sealed class BlockedWarpWatch
        {
            public int Sender;
            public Character Target = null!;
            public Vector3 From;
            public Vector3 Destination;
            public double Until;
        }

        private static readonly List<BlockedWarpWatch> BlockedWarps = new List<BlockedWarpWatch>();
        private static double nextBypassCheck;

        private static void WatchBlockedWarp(int sender, Character target, Vector3 destination, double now)
        {
            if (BlockedWarps.Count > 20) BlockedWarps.RemoveAt(0);
            BlockedWarps.Add(new BlockedWarpWatch { Sender = sender, Target = target, From = target.transform.position, Destination = destination, Until = now + 4.0 });
        }

        /// <summary>Called every frame. If the scout we protected ended up at the destination of a warp we dropped, the shield did not hold.</summary>
        internal static void CheckBypass()
        {
            if (BlockedWarps.Count == 0) return;
            double now = WatchClock.Now;
            if (now < nextBypassCheck) return;
            nextBypassCheck = now + 0.25;
            for (int i = BlockedWarps.Count - 1; i >= 0; i--)
            {
                BlockedWarpWatch w = BlockedWarps[i];
                try
                {
                    if (w.Target == null || now > w.Until) { BlockedWarps.RemoveAt(i); continue; }
                    Vector3 pos = w.Target.transform.position;
                    if (Vector3.Distance(w.From, w.Destination) < 6f || Vector3.Distance(pos, w.Destination) > 3f) continue;
                    BlockedWarps.RemoveAt(i);
                    string who = BadScoutWatcherPlugin.Players.TryGetValue(w.Sender, out BadScoutWatcherPlugin.PlayerData? p) && p != null ? p.PlayerName : "actor " + w.Sender;
                    string id = p != null ? p.PlayerId : string.Empty;
                    BadScoutWatcherPlugin.LobbyNote("RPC", $"SHIELD BYPASSED | {who} (actor {w.Sender}) | a teleport that was blocked still happened | the scout now stands at the blocked destination", "byp" + w.Sender, 5f);
                    BadScoutWatcherPlugin.FlagPlayer(w.Sender, who, id, "RPC shield bypass", "High risk",
                        "a teleport that the RPC shield dropped still happened (the cheat reaches the game by another route)", 100, true);
                }
                catch { BlockedWarps.RemoveAt(i); }
            }
        }

        private static bool Deny(int sender, string method, string reason, string detail)
        {
            BlockedCount++;
            string who = BadScoutWatcherPlugin.Players.TryGetValue(sender, out BadScoutWatcherPlugin.PlayerData? p) && p != null ? p.PlayerName : "actor " + sender;
            BadScoutWatcherPlugin.LobbyNote("RPC", $"BLOCKED {method} | {who} (actor {sender}) | {reason} | {detail}", "blk" + sender + method, 2f);
            BadScoutWatcherPlugin.LogExtraWarning($"[Block] {method} from {who} (actor {sender}) dropped: {reason}");
            return false;
        }

        /// <summary>
        /// Decides whether an incoming RPC may run. Only clear-cut cases are dropped; anything uncertain is allowed (the checks above
        /// still flag it). The sender is never the local player, the host, or a player who was the host in the last 30 s.
        /// </summary>
        internal static bool Authorize(object instance, string method, object[]? args)
        {
            try
            {
                if (!BadScoutWatcherPlugin.BlockRpcsOn) return true;
                int sender = BadScoutWatcherPlugin.CurrentRpcSenderActorNumber;
                Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
                Photon.Realtime.Room? room = PhotonNetwork.CurrentRoom;
                if (sender <= 0 || local == null || room == null || sender == local.ActorNumber) return true;
                double now = WatchClock.Now;
                if (now - roomSeenAt < JoinGraceSeconds) return true;
                if (room.Players == null || !room.Players.ContainsKey(sender)) return true;
                Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
                if (master != null && master.ActorNumber == sender) return true;
                if (HostedAt.TryGetValue(sender, out double hostedAt) && now - hostedAt < HostGraceSeconds) return true;

                switch (method)
                {
                    case "RPC_GetKicked":
                    case "RPC_SyncTime":
                    case "RPCA_SyncTime":
                    case "RPCEndGame_ForceWin":
                    case "RPC_SyncAscent":
                    case "RPC_SyncRunSettings":
                    case "RPC_WarpToSegment":
                    case "RPCUpdateTimer":
                    case "SetRopeToClients":
                    case "RPCA_SpawnEruption":
                    case "RPC_SyncLava":
                    case "RPCA_ToggleWind":
                    case "RPC_NewPlayerSpawn":
                    case "RPC_MiniRunPlayerSpawn":
                    case "BeginIslandLoadRPC":
                    case "BeginAirportLoadRPC":
                        return Deny(sender, method, "a host-only command sent by a player who is not the host", "-");

                    case "RPCA_Die":
                    case "RPCA_PassOut":
                    case "RPC_PetrifyInstantly":
                    case "RPCA_Stick":
                    {
                        // Same rule as the Puppeteer check: only the scout's own game (or the host) sends these about that scout.
                        Character? victim = ResolveCharacter(instance);
                        int victimOwner = OwnerActorOf(instance, victim);
                        if (victim == null || victimOwner <= 0 || victimOwner == sender) return true;
                        if (method == "RPCA_Die" && GameFields.Bool(victim.data, "cannibalismPermitted")) return true;
                        return Deny(sender, method, "a command that only the scout's own game sends, sent for another scout", "target actor " + victimOwner);
                    }

                    // Changing another scout's afflictions, movement, look, held item or inventory: their own game is the only sender.
                    case "SyncStatusesRPC":
                    case "SyncAfflictionsRPC":
                    case "SyncThornsRPC_Remote":
                    case "RPCA_SetCrouch":
                    case "JumpRpc":
                    case "JetpackRPC":
                    case "RocketRPC":
                    case "RocketExplodeRPC":
                    case "CharacterDied":
                    case "CharacterPassedOut":
                    case "SetCharacterIdle_RPC":
                    case "EquipSlotRpc":
                    case "RPC_InitHoldingItem":
                    case "RefreshAllCharacterCarryWeightRPC":
                    case "RPCRemoveItemFromSlot":
                    case "RPC_SetInventory":
                    {
                        int ownerActor = OwnerActorOf(instance, ResolveCharacter(instance));
                        if (ownerActor <= 0 || ownerActor == sender) return true;
                        return Deny(sender, method, "a command that only the scout's own game sends, sent for another scout", "target actor " + ownerActor);
                    }

                    case "RPCA_Kick":
                    case "RPCA_KickImpact":
                    {
                        if (KickModeOn(instance) || BadScoutWatcherPlugin.IsEndCutscene() || InEndingArea(instance)) return true;
                        KickWindowUntil[sender] = now + KickWindowSeconds;
                        if (method == "RPCA_Kick")
                            Submit(sender, new Hit(DetectorIds.Puppeteer, 1f, "kicked while kick mode is off in this run", "method=RPCA_Kick", now, proof: true));
                        return Deny(sender, method, "kick mode is off in this run", "the kick animation and its push are dropped");
                    }

                    case "RPCA_Fall":
                    case "RPCA_AddForceAtPosition":
                    case "RPCA_AddForceToBodyPart":
                    {
                        // The push of a kick that was just dropped: the kicker's game sends it as separate RPCs a moment later.
                        if (!KickWindowUntil.TryGetValue(sender, out double until) || now >= until) return true;
                        Character? victim = ResolveCharacter(instance);
                        int victimOwner = victim != null && victim.photonView != null && victim.photonView.Owner != null ? victim.photonView.Owner.ActorNumber : 0;
                        if (victimOwner <= 0 || victimOwner == sender) return true;
                        return Deny(sender, method, "push from a kick that is not allowed in this run", "victim actor " + victimOwner);
                    }

                    case "WarpPlayerRPC":
                    {
                        Character? target = ResolveCharacter(instance);
                        if (target == null || args == null || args.Length < 1 || !(args[0] is Vector3 destination)) return true;
                        int targetOwner = target.photonView != null && target.photonView.Owner != null ? target.photonView.Owner.ActorNumber : 0;
                        if (targetOwner <= 0) return true;
                        if (targetOwner != sender)
                        {
                            if (OwnsThrownWarpItem(sender, target) || AnyWarpItemInScene()) return true;
                            blockedWarpPending = true;
                            WatchBlockedWarp(sender, target, destination, now);
                            return Deny(sender, method, "teleported another scout with no warp item", $"target actor {targetOwner} to ({destination.x:F1}, {destination.y:F1}, {destination.z:F1})");
                        }
                        // Warping yourself: only judged in the airport. In a run it can be a checkpoint, a level change or a rescue,
                        // which the SelfWarp check handles after the fact.
                        if (PeakContext.InRun()) return true;
                        if (Vector3.Distance(target.transform.position, destination) < MinSelfWarpDistance) return true;
                        object? data = target.data;
                        if (PeakContext.BeingHauled(target) || GameFields.Bool(data, "dead") || GameFields.Bool(data, "passedOut") ||
                            GameFields.Bool(data, "fullyPassedOut") || GameFields.Bool(data, "isCarried")) return true;
                        if (AnyWarpItemInScene()) return true;
                        blockedWarpPending = true;
                        WatchBlockedWarp(sender, target, destination, now);
                        Submit(sender, new Hit(DetectorIds.SelfWarp, 0.8f, "teleported themselves in the airport with no warp item", "method=WarpPlayerRPC", now));
                        return Deny(sender, method, "teleported themselves in the airport with no warp item", $"to ({destination.x:F1}, {destination.y:F1}, {destination.z:F1})");
                    }

                    case "RPC_SpawnItemInHandMaster":
                    {
                        if (args == null || args.Length < 1 || !(args[0] is string itemName) || string.IsNullOrEmpty(itemName)) return true;
                        if (SpawnInHandAllowed(itemName)) return true;
                        return Deny(sender, method, "asked the host to put an item in their hand that the game would not", itemName);
                    }
                }
            }
            catch (Exception ex)
            {
                BadScoutWatcherPlugin.LogExtraWarning($"[Block] Authorize failed for {method}: {ex.Message}");
            }
            return true;
        }

        // ---- Spawn requests ----------------------------------------------------------------------------------

        private static bool SpawnInHandAllowed(string itemName)
        {
            try
            {
                if (!grappleLooked)
                {
                    grappleLooked = true;
                    Type? settings = typeof(Character).Assembly.GetType("RunSettings");
                    grappleItemProperty = settings?.GetProperty("GRAPPLE_MODE_ITEM", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (grappleItemProperty != null && grappleItemProperty.GetValue(null) as string == itemName) return true;
                foreach (SpawnItemInHand spawner in UnityEngine.Object.FindObjectsByType<SpawnItemInHand>(FindObjectsSortMode.None))
                {
                    if (spawner != null && spawner.item != null && spawner.item.gameObject.name == itemName) return true;
                }
            }
            catch { return true; }
            return false;
        }

        // ---- Segment tracking --------------------------------------------------------------------------------

        private static string? ReadSegment()
        {
            try
            {
                if (!mapHandlerLooked)
                {
                    mapHandlerLooked = true;
                    mapHandlerType = typeof(Character).Assembly.GetType("MapHandler");
                }
                if (mapHandlerType == null) return null;
                const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
                object? instance = mapHandlerType.GetProperty("Instance", flags)?.GetValue(null) ?? mapHandlerType.GetField("Instance", flags)?.GetValue(null);
                if (!GameFields.Alive(instance)) return null;
                MethodInfo? method = mapHandlerType.GetMethod("GetCurrentSegment", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return method?.Invoke(instance, null)?.ToString();
            }
            catch { return null; }
        }
    }
}
