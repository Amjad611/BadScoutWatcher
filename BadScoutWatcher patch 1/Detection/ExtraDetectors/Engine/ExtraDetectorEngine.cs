using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// Runs the extra detectors (movement, voice, shoving) for every remote player and turns their hits into
    /// BadScoutWatcher flags. Safeguards against false flags:
    ///  - hits are held for 0.6 s and dropped if a warp / revive / checkpoint teleport arrives meanwhile;
    ///  - lag hitches and long packet gaps reset the movement detectors instead of feeding them;
    ///  - Medium / Weak detectors must see the behaviour twice within two minutes before anything is flagged;
    ///  - every detector has a per-player cooldown and can be switched off in Settings.
    /// </summary>
    internal static class ExtraDetectorEngine
    {
        private const double DeferSeconds = 0.6;
        private const double SightingWindowSeconds = 120.0;

        private static readonly Dictionary<int, ExtraPlayerState> States = new Dictionary<int, ExtraPlayerState>();
        private static readonly List<ExtraPlayerState> Scratch = new List<ExtraPlayerState>();
        private static readonly List<int> StaleActors = new List<int>();
        private static readonly List<float> PeerRises = new List<float>();
        private static double lastMaintenance;
        private static double lastStatusWindow;
        private static bool failureLogged;
        private static double lastStatusLog;
        internal static int PacketsSeen, RpcsSeen, HitsQueued, FlagsRaised;

        public static bool MasterEnabled =>
            BadScoutWatcherPlugin.ConfigExtraDetectors == null || BadScoutWatcherPlugin.ConfigExtraDetectors.Value;

        public static bool IsEnabled(string id)
        {
            return BadScoutWatcherPlugin.ConfigDetectors.TryGetValue(id, out ConfigEntry<bool>? entry) && entry != null && entry.Value;
        }

        internal static ExtraPlayerState GetState(int actor)
        {
            if (!States.TryGetValue(actor, out ExtraPlayerState? state) || state == null)
            {
                state = new ExtraPlayerState(actor);
                States[actor] = state;
            }
            return state;
        }

        private static int ActorOf(Character? character)
        {
            if (character == null) return 0;
            PhotonView? view = character.photonView;
            return view != null && view.Owner != null ? view.Owner.ActorNumber : 0;
        }

        // ---- Inputs ----------------------------------------------------------------------------------------

        internal static void OnMovementPacket(Character character, BadScoutWatcherPlugin.PlayerData p, CharacterSyncData packet,
            bool rawGrounded, bool grounded, bool flightExempt, Component tracked)
        {
            if (!MasterEnabled) return;
            try
            {
                ExtraPlayerState st = GetState(p.ActorNumber);
                st.Character = character;
                double now = WatchClock.Now;
                double gap = double.IsNaN(st.LastPacketAt) ? 0.0 : now - st.LastPacketAt;
                if (!double.IsNaN(st.LastPacketAt) && gap < 0.004) return; // same packet seen twice in one frame
                st.LastPacketAt = now;
                PacketsSeen++;
                // A hitch makes Photon deliver old packets in a burst; a large gap makes every detector reset.
                if (BadScoutWatcherPlugin.IsLagging()) gap = Math.Max(gap, 1.0);

                bool anyEnabled = false;
                foreach (ISampleDetector detector in st.SampleDetectors)
                {
                    if (IsEnabled(detector.Id)) { anyEnabled = true; break; }
                }
                if (!anyEnabled) return;

                Sample sample = GameSampler.Build(character, st, packet, grounded, flightExempt, tracked, now, (float)gap,
                    IsEnabled(DetectorIds.GroundedInAir), IsEnabled(DetectorIds.Noclip), IsEnabled(DetectorIds.Landing), p.InjuryEventCount);

                foreach (ISampleDetector detector in st.SampleDetectors)
                {
                    if (!IsEnabled(detector.Id)) continue;
                    Sample input = sample;
                    // "Walking on air" needs the packet's own grounded bit, not the smoothed one used elsewhere.
                    if (detector.Id == DetectorIds.GroundedInAir) input.Grounded = rawGrounded;
                    Hit? hit = detector.Observe(input);
                    if (hit != null) Queue(st, hit, DeferSeconds);
                }
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        internal static void OnJumpRpc(CharacterMovement movement)
        {
            try
            {
                Character? character = GameFields.Get(movement, "character") as Character;
                int actor = ActorOf(character);
                if (actor > 0 && States.TryGetValue(actor, out ExtraPlayerState? st) && st != null)
                    st.LastJumpRpcAt = WatchClock.Now;
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        internal static void OnTeleportEvent(Character character)
        {
            try
            {
                int actor = ActorOf(character);
                if (actor <= 0 || !States.TryGetValue(actor, out ExtraPlayerState? st) || st == null) return;
                st.LastTeleportEventAt = WatchClock.Now;
                st.ResetMotion();
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        private static readonly Dictionary<int, List<KeyValuePair<double, int>>> ForceCrowd = new Dictionary<int, List<KeyValuePair<double, int>>>();

        private static bool CrowdPush(int targetActor, int sender, double now)
        {
            if (!ForceCrowd.TryGetValue(targetActor, out List<KeyValuePair<double, int>>? list) || list == null)
            {
                list = new List<KeyValuePair<double, int>>();
                ForceCrowd[targetActor] = list;
            }
            list.Add(new KeyValuePair<double, int>(now, sender));
            list.RemoveAll(e => now - e.Key > 2.0);
            var senders = new HashSet<int>();
            foreach (KeyValuePair<double, int> e in list) senders.Add(e.Value);
            return senders.Count >= 3;
        }

        internal static void OnForceRpc(Character target, string method)
        {
            if (!MasterEnabled || !IsEnabled(DetectorIds.ForceSpam)) return;
            try
            {
                int sender = BadScoutWatcherPlugin.CurrentRpcSenderActorNumber;
                Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
                if (sender <= 0 || local == null || sender == local.ActorNumber) return;

                ExtraPlayerState st = GetState(sender);
                // A dead scout (a ghost) cannot shove anyone, so a force that "comes from" one is the game's own doing.
                if (st.Character != null && GameFields.Alive(st.Character) && GameFields.Bool(st.Character.data, "dead")) return;
                PhotonView? view = target.photonView;
                Photon.Realtime.Player? owner = view != null ? view.Owner : null;
                Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
                ForceExemptions(st, target, out bool rescueHook, out bool heldByOther);

                var facts = new RpcFacts
                {
                    Time = WatchClock.Now,
                    Method = method,
                    SenderActor = sender,
                    SenderIsHost = master != null && master.ActorNumber == sender,
                    TargetOwnerActor = owner != null ? owner.ActorNumber : 0,
                    TargetIsCharacter = true,
                    TargetName = owner != null && !string.IsNullOrEmpty(owner.NickName) ? owner.NickName : "another scout",
                    SenderHoldingRescueHook = rescueHook,
                    TargetHeldByCreature = heldByOther
                };
                // Several different players pushing the same scout at the same moment is a game event every client runs
                // (a trap, a creature, a break), not one player spamming force.
                if (CrowdPush(facts.TargetOwnerActor, sender, facts.Time)) return;
                if (!st.NewForceFrame(facts.TargetOwnerActor, Time.frameCount)) return;
                Hit? hit = st.ForceSpamFor(facts.TargetOwnerActor).Observe(in facts);
                if (hit != null) Queue(st, hit, 0.0);
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        /// <summary>Whether the sender may be holding a rescue / grapple tool, and whether the target is being held, carried or trapped.</summary>
        internal static void ForceExemptions(ExtraPlayerState st, Character target, out bool senderHoldsHook, out bool targetHeld)
        {
            object? targetData = target.data;
            object? afflictions = GameFields.Get(GameFields.Get(target, "refs"), "afflictions");
            senderHoldsHook = SenderHoldsHelperItem(st) || (st.Character != null && GameFields.Alive(st.Character) && PeakContext.HoldingRescueHook(st.Character));
            // Friends pulling or carrying each other, creatures, webs and traps all push players legitimately.
            targetHeld = GameFields.Has(targetData, "grabbingPlayer") || GameFields.Has(targetData, "grabbedPlayer") ||
                         GameFields.Has(targetData, "carrier") || GameFields.Has(targetData, "carriedPlayer") ||
                         GameFields.Bool(targetData, "isCarried") || GameFields.Bool(afflictions, "isWebbed") ||
                         GameFields.Bool(afflictions, "isFlyTrapped") || PeakContext.BeingHauled(target);
        }

        /// <summary>Queues a hit found by the network rules; it is flagged through the same cooldown / sighting rules as the others.</summary>
        internal static void SubmitNetworkHit(int senderActor, Hit hit)
        {
            if (!MasterEnabled || !IsEnabled(hit.Detector)) return;
            Queue(GetState(senderActor), hit, 0.0);
        }

        private static bool SenderHoldsHelperItem(ExtraPlayerState sender)
        {
            Character? character = sender.Character;
            if (character == null || !GameFields.Alive(character)) return false;
            object? item = GameFields.Get(character.data, "currentItem");
            if (!GameFields.Alive(item)) return false;
            string name = item!.GetType().Name + " " + ((item as UnityEngine.Object)?.name ?? string.Empty);
            string lower = name.ToLowerInvariant();
            return lower.Contains("hook") || lower.Contains("rescue") || lower.Contains("rope") || lower.Contains("grapple") || lower.Contains("launch");
        }

        // ---- Per-frame work --------------------------------------------------------------------------------

        internal static void Tick()
        {
            if (!MasterEnabled) return;
            try
            {
                double now = WatchClock.Now;
                NetworkRuleEngine.Tick(now);
                if (now - lastStatusLog >= 30.0)
                {
                    lastStatusLog = now;
                    if (PhotonNetwork.InRoom)
                        BadScoutWatcherPlugin.LogExtraInfo($"[Extra] status: {(PhotonNetwork.IsMasterClient ? "host" : "client")}, watching {States.Count} remote player(s), " +
                            $"{PacketsSeen} movement packets, {RpcsSeen} watched RPCs, {HitsQueued} hits, {FlagsRaised} flags raised.");
                }
                Scratch.Clear();
                Scratch.AddRange(States.Values);
                foreach (ExtraPlayerState st in Scratch)
                {
                    DrainVoice(st, now);
                    FlushPending(st, now);
                }
                if (now - lastMaintenance >= 1.0) { lastMaintenance = now; Maintain(); }
                if (now - lastStatusWindow >= 10.0) { lastStatusWindow = now; RunStatusWindow(now); }
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        private static void DrainVoice(ExtraPlayerState st, double now)
        {
            VoiceTap? tap = st.Tap;
            if (tap == null || !GameFields.Alive(tap)) return;
            int guard = 0;
            while (guard++ < 600 && tap.Blocks.TryDequeue(out VoiceBlock block))
            {
                foreach (IVoiceDetector detector in st.VoiceDetectors)
                {
                    if (!IsEnabled(detector.Id)) continue;
                    Hit? hit = detector.Observe(block);
                    if (hit != null) Queue(st, hit, 0.0);
                }
            }
            foreach (IVoiceDetector detector in st.VoiceDetectors)
            {
                if (!IsEnabled(detector.Id)) continue;
                Hit? hit = detector.Tick(now);
                if (hit != null) Queue(st, hit, 0.0);
            }
        }

        private static void Queue(ExtraPlayerState st, Hit hit, double deferSeconds)
        {
            HitsQueued++;
            st.Pending.Add(new ExtraPlayerState.PendingHit { Hit = hit, Due = WatchClock.Now + deferSeconds });
        }

        private static void FlushPending(ExtraPlayerState st, double now)
        {
            for (int i = st.Pending.Count - 1; i >= 0; i--)
            {
                ExtraPlayerState.PendingHit pending = st.Pending[i];
                if (now < pending.Due) continue;
                st.Pending.RemoveAt(i);

                bool motionHit = !ExtraDetectorCatalog.IsVoice(pending.Hit.Detector) && !ExtraDetectorCatalog.IsNetwork(pending.Hit.Detector) &&
                                 pending.Hit.Detector != DetectorIds.ForceSpam && pending.Hit.Detector != DetectorIds.ColdHeat &&
                                 pending.Hit.Detector != DetectorIds.HostOnlySpawn;
                if (motionHit && BadScoutWatcherPlugin.IsEndCutscene())
                {
                    BadScoutWatcherPlugin.LogSkip(st.Actor, DetectorIds.DisplayName(pending.Hit.Detector), "the ending cutscene / credits is playing | " + pending.Hit.Raw);
                    continue;
                }
                if (motionHit && st.LastTeleportEventAt >= pending.Hit.Time - 1.5)
                {
                    BadScoutWatcherPlugin.LogExtraInfo($"[Extra] Dropped {pending.Hit.Detector} for actor {st.Actor}: a warp / revive happened at the same moment.");
                    BadScoutWatcherPlugin.LogSkip(st.Actor, DetectorIds.DisplayName(pending.Hit.Detector), "a warp / revive happened at the same moment | " + pending.Hit.Raw);
                    continue;
                }
                Emit(st, pending.Hit);
            }
        }

        private static void Emit(ExtraPlayerState st, Hit hit)
        {
            string id = hit.Detector;
            if (!MasterEnabled || !IsEnabled(id)) return;
            if (!BadScoutWatcherPlugin.Players.TryGetValue(st.Actor, out BadScoutWatcherPlugin.PlayerData? p) || p == null) return;

            double now = WatchClock.Now;
            if (st.LastFlagAt.TryGetValue(id, out double lastFlag) && now - lastFlag < ExtraDetectorCatalog.CooldownSeconds(id)) return;

            // Hovering items (see HoverItems.cs) explain every check that looks at time in the air.
            if (id == DetectorIds.Flight || id == DetectorIds.DefyGravity || id == DetectorIds.GroundedInAir ||
                id == DetectorIds.SuperJump || id == DetectorIds.Landing)
            {
                if (BadScoutWatcherPlugin.HasHoverItem(st.Actor)) return;
                // Flying or floating with the floor under their feet (under 1 m) is the ground-check glitch seen at the airport
                // spawn area in several lobby logs, not flight. Same rule the Airborne check already uses.
                if ((id == DetectorIds.Flight || id == DetectorIds.DefyGravity) && p.FloorHeightNow >= 0f && p.FloorHeightNow < 1.0f && p.FloorHeightPeak < 1.0f)
                {
                    BadScoutWatcherPlugin.LogSkip(st.Actor, DetectorIds.DisplayName(id), $"floor is only {p.FloorHeightNow:F1} m below them: ground check glitch, not flight | {hit.Raw}");
                    return;
                }
                BadScoutWatcherPlugin.LogLoadout(st.Actor, DetectorIds.DisplayName(id));
            }

            string name = DetectorIds.DisplayName(id);
            int needed = ExtraDetectorCatalog.SightingsNeeded(id);
            if (needed > 1)
            {
                if (!st.Sightings.TryGetValue(id, out List<double>? times) || times == null)
                {
                    times = new List<double>();
                    st.Sightings[id] = times;
                }
                times.RemoveAll(t => now - t > SightingWindowSeconds);
                times.Add(now);
                if (times.Count < needed)
                {
                    string note = $"{p.PlayerName} (actor {st.Actor}) | {name} noted, waiting for a second sighting | {hit.Reason} [{hit.Raw}]";
                    BadScoutWatcherPlugin.LogExtraInfo("[Extra] " + note);
                    LobbyLogger.Record("NOTE", note);
                    return;
                }
                // Several scouts showing the same cold / heat result at the same moment is the weather or a campfire, not
                // several cheaters: skip when two or more others had their first sighting within 5 s of this one.
                if (id == DetectorIds.ColdHeat && times.Count > 0)
                {
                    int together = 0;
                    foreach (KeyValuePair<int, ExtraPlayerState> other in States)
                    {
                        if (other.Key == st.Actor || other.Value == null) continue;
                        if (other.Value.Sightings.TryGetValue(id, out List<double>? theirs) && theirs != null &&
                            theirs.Exists(t => Math.Abs(t - times[0]) <= 5.0)) together++;
                    }
                    if (together >= 2)
                    {
                        times.Clear();
                        BadScoutWatcherPlugin.LogSkip(st.Actor, name, $"{together + 1} scouts showed the same result within 5 s: weather or a campfire, not a cheat | {hit.Raw}");
                        return;
                    }
                }
                times.Clear();
            }

            st.LastFlagAt[id] = now;
            FlagsRaised++;
            BadScoutWatcherPlugin.LogExtraInfo($"[Extra] Evidence for {p.PlayerName}: {name} [{hit.Raw}]");
            BadScoutWatcherPlugin.LobbyNote("EVIDENCE", $"{p.PlayerName} (actor {st.Actor}) | {name} confirmed | {hit.Reason} [{hit.Raw}]");
            BadScoutWatcherPlugin.FlagPlayer(st.Actor, p.PlayerName, p.PlayerId, name, ExtraDetectorCatalog.Severity(id),
                hit.Reason, ExtraDetectorCatalog.FullThreat(id) ? 100 : ExtraDetectorCatalog.PointsFor(id, hit.Weight), hit.Proof);
        }

        // ---- Housekeeping ----------------------------------------------------------------------------------

        private static void Maintain()
        {
            StaleActors.Clear();
            bool voiceWanted = false;
            foreach (string id in ExtraDetectorCatalog.Implemented)
            {
                if (ExtraDetectorCatalog.IsVoice(id) && IsEnabled(id)) { voiceWanted = true; break; }
            }

            foreach (KeyValuePair<int, ExtraPlayerState> pair in States)
            {
                ExtraPlayerState st = pair.Value;
                if (!BadScoutWatcherPlugin.Players.ContainsKey(pair.Key)) { StaleActors.Add(pair.Key); continue; }
                if (st.Character != null && !GameFields.Alive(st.Character)) st.Character = null;
                if (st.Tap != null && !GameFields.Alive(st.Tap)) st.Tap = null;
                if (st.Character == null) continue;
                NetworkRuleEngine.NoteCharacter(st, lastMaintenance);
                if (st.Tap == null && voiceWanted) st.Tap = AttachTap(st.Character);
                if (st.Tap != null) st.Tap.Active = voiceWanted;
            }
            foreach (int actor in StaleActors) Forget(actor);
        }

        private static VoiceTap? AttachTap(Character character)
        {
            try
            {
                // PEAK keeps the remote voice AudioSource on the CharacterVoiceHandler object (refs.voice).
                object? voice = GameFields.Get(GameFields.Get(character, "refs"), "voice");
                if (voice is Component component)
                {
                    VoiceTap? tap = component.GetComponent<VoiceTap>();
                    if (tap == null) tap = component.gameObject.AddComponent<VoiceTap>();
                    return tap;
                }
            }
            catch (Exception ex) { LogFailure(ex); }
            return null;
        }

        private const float HuddleDistance = 3.2f; // the wiki's huddling range: scouts within 3.2 m of each other lose cold

        private static void RunStatusWindow(double now)
        {
            bool enabled = IsEnabled(DetectorIds.ColdHeat);
            Scratch.Clear();
            Scratch.AddRange(States.Values);

            var hadPrevious = new Dictionary<int, bool>();
            foreach (ExtraPlayerState st in Scratch)
            {
                if (!enabled || st.Character == null || !GameFields.Alive(st.Character)) { st.StatusPrevValid = false; continue; }
                object? afflictions = GameFields.Get(GameFields.Get(st.Character, "refs"), "afflictions");
                float cold = GameSampler.ReadCold(afflictions);
                float hot = GameSampler.ReadHot(afflictions);
                hadPrevious[st.Actor] = st.StatusPrevValid;
                st.StatusRise[0] = st.StatusPrevValid ? cold - st.StatusPrev[0] : 0f;
                st.StatusRise[1] = st.StatusPrevValid ? hot - st.StatusPrev[1] : 0f;
                st.StatusPrev[0] = cold;
                st.StatusPrev[1] = hot;
                st.StatusPrevValid = true;
            }
            if (!enabled) return;

            foreach (ExtraPlayerState target in Scratch)
            {
                if (!hadPrevious.TryGetValue(target.Actor, out bool had) || !had || target.Character == null) continue;
                object? data = target.Character.data;
                bool exempt = GameFields.Bool(data, "dead") || GameFields.Bool(data, "passedOut") || GameFields.Bool(data, "isCarried") ||
                              GameFields.Bool(data, "isInvincible") || GameFields.Bool(target.Character, "inAirport") ||
                              now - target.LastTeleportEventAt < 30.0 || !PeakContext.InRun();
                Vector3 targetPosition = target.Character.transform.position;

                // Huddling: scouts within 3.2 m of another scout have cold removed every second, so they are not expected to freeze.
                bool huddled = false;
                foreach (ExtraPlayerState other in Scratch)
                {
                    if (other == target || other.Character == null || !GameFields.Alive(other.Character)) continue;
                    if ((other.Character.transform.position - targetPosition).sqrMagnitude <= HuddleDistance * HuddleDistance) { huddled = true; break; }
                }
                if (!huddled)
                {
                    Character? me = Character.localCharacter;
                    if (me != null && GameFields.Alive(me) && me != target.Character && (me.transform.position - targetPosition).sqrMagnitude <= HuddleDistance * HuddleDistance) huddled = true;
                }

                // Lit lanterns, portable stoves, geysers and hot springs take cold away from everyone inside their zone.
                bool warmZone = !huddled && PeakContext.InColdRemovingField(target.Character);

                for (int slot = 0; slot < 2; slot++)
                {
                    PeerRises.Clear();
                    foreach (ExtraPlayerState peer in Scratch)
                    {
                        if (peer == target || peer.Character == null || !hadPrevious.TryGetValue(peer.Actor, out bool peerHad) || !peerHad) continue;
                        if ((peer.Character.transform.position - targetPosition).sqrMagnitude > 25f * 25f) continue;
                        PeerRises.Add(peer.StatusRise[slot]);
                    }
                    // Rules for "no reason to expect this status to rise" (sunscreen, parasol, invincibility ...).
                    bool slotExempt = exempt || (slot == 0 && (huddled || warmZone)) || (slot == 0
                        ? PeakContext.ColdProtected(target.Character, target.StatusPrev[1])
                        : PeakContext.HeatProtected(target.Character, target.StatusPrev[0]));
                    Hit? hit = target.StatusPeer.Observe(now, slot == 0 ? "Cold" : "Hot", target.StatusRise[slot], target.StatusPrev[slot], PeerRises, slotExempt);
                    if (hit != null) Queue(target, hit, 0.0);
                }
            }
        }

        /// <summary>True if a warp / revive reached this player within the last <paramref name="seconds"/> seconds.</summary>
        internal static bool TeleportedRecently(int actor, double seconds)
        {
            return States.TryGetValue(actor, out ExtraPlayerState? st) && st != null && WatchClock.Now - st.LastTeleportEventAt < seconds;
        }

        internal static void ResetPlayer(int actor)
        {
            if (States.TryGetValue(actor, out ExtraPlayerState? st) && st != null) st.ResetMotion();
        }

        internal static void Forget(int actor)
        {
            if (!States.TryGetValue(actor, out ExtraPlayerState? st) || st == null) return;
            States.Remove(actor);
            NetworkRuleEngine.Forget(actor);
            DestroyTap(st);
        }

        internal static void Shutdown()
        {
            foreach (ExtraPlayerState st in States.Values) DestroyTap(st);
            States.Clear();
            NetworkRuleEngine.Shutdown();
        }

        private static void DestroyTap(ExtraPlayerState st)
        {
            try
            {
                if (st.Tap != null && GameFields.Alive(st.Tap))
                {
                    st.Tap.Active = false;
                    UnityEngine.Object.Destroy(st.Tap);
                }
            }
            catch { }
            st.Tap = null;
        }

        private static void LogFailure(Exception ex)
        {
            if (failureLogged) return;
            failureLogged = true;
            BadScoutWatcherPlugin.LogExtraWarning($"[Extra] An extra detector failed and will keep failing quietly: {ex}");
        }
    }
}
