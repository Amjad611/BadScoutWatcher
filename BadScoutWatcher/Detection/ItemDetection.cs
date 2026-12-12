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
        private static readonly Dictionary<Guid, ItemOriginRecord> ItemOrigins = new Dictionary<Guid, ItemOriginRecord>();
        private static readonly Dictionary<Guid, float> RecentInventoryGuids = new Dictionary<Guid, float>();
        private static readonly Dictionary<Guid, float> BackpackContentIgnoreUntil = new Dictionary<Guid, float>();
        private static readonly Dictionary<int, ItemOriginRecord> RecentItemInstanceCreators = new Dictionary<int, ItemOriginRecord>();

        // Item trace: writes one log line per item spawn / drop / inventory addition by another player, with the item name
        // and who created it. It only logs (no scoring), so a cheater's pattern can be read from the BepInEx log.
        public static ConfigEntry<bool>? ConfigItemTrace;
        private static readonly Dictionary<Guid, string> ItemNames = new Dictionary<Guid, string>();

        private void BindItemTraceConfig()
        {
            ConfigItemTrace = Config.Bind("Debug", "ItemTrace", true, "Log every item spawn, drop and inventory addition by other players ([ItemTrace] lines in LogOutput.log). Logging only; never flags anyone.");
        }

        private static string ItemNameFor(Guid guid, GameObject? obj = null)
        {
            if (obj != null)
            {
                Item? item = obj.GetComponent<Item>() ?? obj.GetComponentInChildren<Item>(true);
                if (item != null) return item.gameObject.name.Replace("(Clone)", "").Trim();
            }
            return guid != Guid.Empty && ItemNames.TryGetValue(guid, out string? known) ? known : "?";
        }

        private static void ItemTrace(string kind, int actorNum, string itemName, Guid guid, string extra)
        {
            if (ConfigItemTrace == null || !ConfigItemTrace.Value || Instance == null) return;
            try
            {
                if (PhotonNetwork.LocalPlayer != null && actorNum == PhotonNetwork.LocalPlayer.ActorNumber) return;
                string who = Players.TryGetValue(actorNum, out PlayerData? p) && p != null ? p.PlayerName : "actor " + actorNum;
                string origin = "none";
                if (TryGetItemOrigin(guid, out int originActor)) origin = originActor.ToString();
                string host = IsRoomHost(actorNum) ? " (host)" : "";
                string guidText = guid == Guid.Empty ? "-" : guid.ToString().Substring(0, 8);
                Instance.Logger.LogInfo($"[ItemTrace] {kind} | {who} (actor {actorNum}){host} | {itemName} | id {guidText} | created by {origin} | {extra}");
                if (kind == "spawn" && IsRoomHost(actorNum)) CountHostSpawn(itemName);
                else if (ConfigLogItemEvents == null || ConfigLogItemEvents.Value)
                    LobbyNote("ITEM", $"{kind} | {who} (actor {actorNum}){host} | {itemName} | id {guidText} | created by {origin} | {extra}");
            }
            catch { }
        }

        private sealed class ItemOriginRecord
        {
            public int ActorNumber;
            public float LastSeenAt;
        }

        // Objects only the room host creates. Only names seen in a real cheater lobby (Peak Sentinel refused both as "only the
        // host may spawn it"); bee swarms, zombies and Bing Bong effects are left out because a normal player can cause them
        // (a broken hive, a mushroom, an item). Your own spawns and the host's are never checked.
        private static readonly HashSet<string> HostOnlyPrefabNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "GhostBall", "PetrifiedScout",
            // World hazards a cheater spawned in a real lobby (Smiley, 2026-11-15): the game's own pool could not even load them on a
            // client without those prefabs, so they are read from the spawn message itself (see MonitorSpawnMessage).
            "Peak_Eruption", "Peak_Waterfall", "Peak_TornadoSpawner", "Peak_FrameBeacon"
        };

        private static void CheckHostOnlySpawn(Photon.Realtime.Player owner, GameObject instantiated)
        {
            try
            {
                if (owner.IsLocal || owner.IsMasterClient) return;
                string name = instantiated.name;
                if (name.EndsWith("(Clone)", StringComparison.Ordinal)) name = name.Substring(0, name.Length - "(Clone)".Length).Trim();
                if (!HostOnlyPrefabNames.Contains(name)) return;
                Detectors.ExtraDetectorEngine.SubmitNetworkHit(owner.ActorNumber, new Detectors.Hit(Detectors.DetectorIds.HostOnlySpawn, 0.7f,
                    $"created '{name}', an object only the host may create", $"prefab={name}", Detectors.WatchClock.Now));
            }
            catch { }
        }

        // Runs before the game creates the object, with the prefab name straight from the Photon spawn message (key 0), so a hazard
        // is still seen when this client cannot load the prefab and nothing appears. This replaces the
        // old check that ran after the object existed, so one spawn is reported once.
        public static void MonitorSpawnMessage(ExitGames.Client.Photon.Hashtable? data, Photon.Realtime.Player? owner)
        {
            try
            {
                if (data == null || owner == null || owner.ActorNumber <= 0 || owner.IsLocal || owner.IsMasterClient) return;
                if (!(data[(byte)0] is string name)) return;
                if (!HostOnlyPrefabNames.Contains(name)) return;
                Detectors.ExtraDetectorEngine.SubmitNetworkHit(owner.ActorNumber, new Detectors.Hit(Detectors.DetectorIds.HostOnlySpawn, 0.7f,
                    $"created '{name}', an object only the host may create", $"prefab={name}", Detectors.WatchClock.Now));
            }
            catch { }
        }

        public static void MonitorPlayerInstantiation(PhotonView pv, GameObject instantiatedObj)
        {
            if (pv == null || pv.Owner == null) return;
            MonitorNetworkInstantiation(pv.Owner, instantiatedObj);
        }

        public static void MonitorNetworkInstantiation(Photon.Realtime.Player owner, GameObject instantiatedObj)
        {
            if (owner == null || instantiatedObj == null || owner.ActorNumber <= 0) return;
            // Host-only names are now checked before the object is created (MonitorSpawnMessage), so a spawn is not counted twice here.
            if (instantiatedObj.GetComponentInChildren<Item>(true) == null) return;

            int actorNum = owner.ActorNumber;
            int masterActor = PhotonNetwork.MasterClient != null ? PhotonNetwork.MasterClient.ActorNumber : -1;
            int rpcSenderActor = CurrentRpcSenderActorNumber;
            if (actorNum == masterActor && rpcSenderActor > 0 && rpcSenderActor != masterActor)
            {
                Photon.Realtime.Player? rpcSender = GetNetPlayerByActor(rpcSenderActor);
                if (rpcSender != null)
                {
                    // Some host-side game RPC paths instantiate items under the host's
                    // Photon owner. When a remote player's authenticated RPC is active,
                    // attribute the resulting item to that sender instead.
                    owner = rpcSender;
                    actorNum = rpcSenderActor;
                }
            }

            Guid spawnedGuid = GetItemGuid(instantiatedObj);
            RememberItemOrigin(actorNum, spawnedGuid, overwrite: false);
            if (spawnedGuid != Guid.Empty) ItemNames[spawnedGuid] = ItemNameFor(spawnedGuid, instantiatedObj);
            ItemTrace("spawn", actorNum, ItemNameFor(spawnedGuid, instantiatedObj), spawnedGuid, "rpc sender " + rpcSenderActor);
            float creatorNow = Time.time;
            foreach (Item spawnedItem in instantiatedObj.GetComponentsInChildren<Item>(true))
            {
                RecentItemInstanceCreators[spawnedItem.GetInstanceID()] = new ItemOriginRecord { ActorNumber = actorNum, LastSeenAt = creatorNow };
                RememberBackpackContents(GetItemInstanceData(spawnedItem), actorNum, overwrite: false);
            }
            List<int> expiredCreators = new List<int>();
            foreach (KeyValuePair<int, ItemOriginRecord> pair in RecentItemInstanceCreators)
                if (creatorNow - pair.Value.LastSeenAt > 30f) expiredCreators.Add(pair.Key);
            foreach (int expiredId in expiredCreators) RecentItemInstanceCreators.Remove(expiredId);

            if (Instance != null)
                Instance.StartCoroutine(RecordSpawnAfterBackpackData(owner, actorNum, instantiatedObj, creatorNow));
            else if (!IsRecentBackpackContent(spawnedGuid))
                RecordItemActivity(GetOrCreatePlayerData(owner), actorNum, instantiatedObj, scorePlayer: true, creatorNow);
        }

        private static IEnumerator RecordSpawnAfterBackpackData(Photon.Realtime.Player owner, int actorNum, GameObject spawnedObject, float eventTime)
        {
            // PEAK may apply a backpack's serialized contents just after NetworkInstantiate.
            // Wait briefly so child item GUIDs can be marked as packed before counting.
            yield return new WaitForSeconds(0.15f);
            if (spawnedObject == null) yield break;

            foreach (Item item in spawnedObject.GetComponentsInChildren<Item>(true))
                RememberBackpackContents(GetItemInstanceData(item), actorNum, overwrite: false);

            if (IsRecentBackpackContent(GetItemGuid(spawnedObject))) yield break;
            PlayerData playerData = GetOrCreatePlayerData(owner);
            RecordItemActivity(playerData, actorNum, spawnedObject, scorePlayer: true, eventTime);
        }

        private static Guid GetItemGuid(ItemInstanceData? instanceData)
        {
            if (instanceData == null) return Guid.Empty;
            object? value = AccessTools.Field(typeof(ItemInstanceData), "guid")?.GetValue(instanceData);
            return value is Guid guid ? guid : Guid.Empty;
        }

        private static Guid GetItemGuid(GameObject? itemObject)
        {
            if (itemObject == null) return Guid.Empty;
            Item? item = itemObject.GetComponent<Item>() ?? itemObject.GetComponentInChildren<Item>(true);
            if (item == null) return Guid.Empty;
            return GetItemGuid(GetItemInstanceData(item));
        }

        private static ItemInstanceData? GetItemInstanceData(Item item)
        {
            return AccessTools.Field(typeof(Item), "data")?.GetValue(item) as ItemInstanceData;
        }

        public static void MonitorItemInstanceData(Item item, ItemInstanceData? instanceData)
        {
            if (item == null || instanceData == null) return;
            try
            {
                Guid itemGuid = GetItemGuid(instanceData);
                int rpcSenderActor = CurrentRpcSenderActorNumber;
                int masterActor = PhotonNetwork.MasterClient != null ? PhotonNetwork.MasterClient.ActorNumber : -1;
                PhotonView? view = AccessTools.Field(typeof(Item), "view")?.GetValue(item) as PhotonView;
                int originActor = 0;
                bool overwriteOrigin = false;
                if (rpcSenderActor > 0 && rpcSenderActor != masterActor)
                {
                    // The view can look host-owned while the host applies an incoming
                    // client's item-data RPC. Preserve the authenticated actor as origin.
                    originActor = rpcSenderActor;
                    overwriteOrigin = true;
                }
                else if (RecentItemInstanceCreators.TryGetValue(item.GetInstanceID(), out ItemOriginRecord? creator) &&
                    creator != null && Time.time - creator.LastSeenAt <= 30f)
                {
                    // Keep the actor from the NetworkInstantiate sender if a later
                    // host-authored item-data RPC would otherwise replace it.
                    originActor = creator.ActorNumber;
                    overwriteOrigin = true;
                }
                else if (view?.Owner != null)
                {
                    originActor = view.Owner.ActorNumber;
                }

                RememberItemOrigin(originActor, itemGuid, overwriteOrigin);
                if (itemGuid != Guid.Empty) ItemNames[itemGuid] = item.gameObject.name.Replace("(Clone)", "").Trim();
                RememberBackpackContents(instanceData, originActor, overwriteOrigin);
            }
            catch { }
        }

        private static void RememberBackpackContents(ItemInstanceData? instanceData, int originActor, bool overwrite)
        {
            float now = Time.time;
            foreach (Guid containedGuid in GetBackpackContentGuids(instanceData))
            {
                BackpackContentIgnoreUntil[containedGuid] = now + 10f;
                RememberItemOrigin(originActor, containedGuid, overwrite);
            }
        }

        private static HashSet<Guid> GetBackpackContentGuids(Player player)
        {
            return player != null && player.backpackSlot != null
                ? GetBackpackContentGuids(player.backpackSlot.data)
                : new HashSet<Guid>();
        }

        private static HashSet<Guid> GetBackpackContentGuids(ItemInstanceData? instanceData)
        {
            HashSet<Guid> guids = new HashSet<Guid>();
            if (instanceData == null) return guids;

            try
            {
                MethodInfo? entryGetter = typeof(ItemInstanceData).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(method => method.Name == "TryGetDataEntry" && method.IsGenericMethodDefinition && method.GetParameters().Length == 2);
                if (entryGetter == null) return guids;

                Type keyType = entryGetter.GetParameters()[0].ParameterType;
                object key = keyType.IsEnum ? Enum.ToObject(keyType, BackpackDataEntryKey) : Convert.ChangeType(BackpackDataEntryKey, keyType);
                object?[] arguments = { key, null };
                MethodInfo typedGetter = entryGetter.MakeGenericMethod(typeof(BackpackData));
                if (typedGetter.Invoke(instanceData, arguments) is not bool found || !found || arguments[1] == null)
                    return guids;

                FieldInfo? slotsField = AccessTools.Field(typeof(BackpackData), "itemSlots");
                object? rawSlots = slotsField?.GetValue(arguments[1]);
                if (rawSlots is not IEnumerable slots) return guids;

                foreach (object? rawSlot in slots)
                    if (rawSlot is ItemSlot slot)
                        AddInventoryItemGuid(guids, slot);
            }
            catch { }

            return guids;
        }

        private static bool IsRecentBackpackContent(Guid guid)
        {
            if (guid == Guid.Empty || !BackpackContentIgnoreUntil.TryGetValue(guid, out float ignoreUntil)) return false;
            if (Time.time <= ignoreUntil) return true;
            BackpackContentIgnoreUntil.Remove(guid);
            return false;
        }

        private static void RememberItemOrigin(int actorNum, Guid guid, bool overwrite)
        {
            if (actorNum <= 0 || guid == Guid.Empty) return;
            float now = Time.time;
            if (!overwrite && ItemOrigins.TryGetValue(guid, out ItemOriginRecord? existing) && existing != null)
            {
                existing.LastSeenAt = now;
                return;
            }
            ItemOrigins[guid] = new ItemOriginRecord { ActorNumber = actorNum, LastSeenAt = now };

            List<Guid> expired = new List<Guid>();
            foreach (KeyValuePair<Guid, ItemOriginRecord> pair in ItemOrigins)
                if (now - pair.Value.LastSeenAt > 1800f) expired.Add(pair.Key);
            foreach (Guid oldGuid in expired) ItemOrigins.Remove(oldGuid);
        }

        private static bool TryGetItemOrigin(Guid guid, out int actorNum)
        {
            actorNum = 0;
            if (guid == Guid.Empty || !ItemOrigins.TryGetValue(guid, out ItemOriginRecord? origin) || origin == null)
                return false;
            if (Time.time - origin.LastSeenAt > 1800f)
            {
                ItemOrigins.Remove(guid);
                return false;
            }
            actorNum = origin.ActorNumber;
            return actorNum > 0;
        }

        public static void MonitorDrop(Photon.Realtime.Player owner, GameObject? droppedObj)
        {
            if (owner == null || owner.ActorNumber <= 0) return;
            PlayerData p = GetOrCreatePlayerData(owner);
            if (droppedObj != null)
            {
                Guid droppedGuid = GetItemGuid(droppedObj);
                BackpackContentIgnoreUntil.Remove(droppedGuid);
                RememberItemOrigin(owner.ActorNumber, droppedGuid, overwrite: true);
            }
            if (droppedObj == null)
            {
                if (Time.time - p.LastItemDeleteLogTime >= 1f)
                {
                    p.LastItemDeleteLogTime = Time.time;
                    Instance?.Logger.LogWarning($"Drop event from actor {owner.ActorNumber} did not expose the item object; the dropper is still tracked, but host item deletion is unavailable for this drop.");
                }
            }
            RecordItemDropActivity(p, owner.ActorNumber, droppedObj);
        }

        public static bool HasItemToDrop(object characterItems)
        {
            try
            {
                object? character = characterItems.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(characterItems);
                object? data = character?.GetType().GetField("data", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                object? item = data?.GetType().GetProperty("currentItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                return item != null;
            }
            catch { return false; }
        }

        public static bool HasItemInDropSlot(object characterItems, byte slotNumber)
        {
            try
            {
                object? character = characterItems.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(characterItems);
                object? player = character?.GetType().GetProperty("player", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                MethodInfo? getSlot = player?.GetType().GetMethod("GetItemSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                object? slot = getSlot?.Invoke(player, new object[] { slotNumber });
                bool? empty = slot?.GetType().GetMethod("IsEmpty", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(slot, null) as bool?;
                return slot != null && empty == false;
            }
            catch { return false; }
        }

        public static ItemInstanceData? GetItemDataInDropSlot(object characterItems, byte slotNumber)
        {
            try
            {
                object? character = characterItems.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(characterItems);
                object? player = character?.GetType().GetProperty("player", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                MethodInfo? getSlot = player?.GetType().GetMethod("GetItemSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                object? slot = getSlot?.Invoke(player, new object[] { slotNumber });
                return slot?.GetType().GetProperty("data", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(slot) as ItemInstanceData;
            }
            catch { return null; }
        }

        public static void MonitorDropFromCharacterItems(object characterItems, bool validDrop, ItemInstanceData? droppedData = null)
        {
            if (!validDrop) return;
            try
            {
                object? character = characterItems.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(characterItems);
                Character? peakCharacter = character as Character;
                PhotonView? view = peakCharacter != null ? peakCharacter.photonView : null;
                if (view == null)
                    view = character?.GetType().GetField("view", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character) as PhotonView;
                Photon.Realtime.Player? owner = view != null ? view.Owner : null;
                if (owner == null && peakCharacter != null && peakCharacter.IsLocal)
                    owner = PhotonNetwork.LocalPlayer;

                // During a remote DropItemRpc, Photon supplies the authenticated sender.
                // Prefer it to the replicated character's view owner, which can appear as
                // the room host on some host-side RPC execution paths.
                int rpcSenderActor = CurrentRpcSenderActorNumber;
                int masterActor = PhotonNetwork.MasterClient != null ? PhotonNetwork.MasterClient.ActorNumber : -1;
                if (rpcSenderActor > 0 && rpcSenderActor != masterActor)
                {
                    Photon.Realtime.Player[]? roomPlayers = PhotonNetwork.PlayerList;
                    if (roomPlayers != null)
                    {
                        foreach (Photon.Realtime.Player? roomPlayer in roomPlayers)
                        {
                            if (roomPlayer != null && roomPlayer.ActorNumber == rpcSenderActor)
                            {
                                owner = roomPlayer;
                                break;
                            }
                        }
                    }
                }
                if (owner == null) return;
                if (droppedData != null)
                {
                    Guid dropGuid = GetItemGuid(droppedData);
                    ItemTrace("drop", owner.ActorNumber, ItemNameFor(dropGuid), dropGuid, "rpc sender " + rpcSenderActor);
                    RememberItemOrigin(owner.ActorNumber, dropGuid, overwrite: true);
                }
                else ItemTrace("drop", owner.ActorNumber, "?", Guid.Empty, "no item data, rpc sender " + rpcSenderActor);

                GameObject? droppedObject = null;
                object? droppedItems = characterItems.GetType().GetField("droppedItems", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(characterItems);
                if (droppedItems is IEnumerable items)
                {
                    foreach (object? item in items)
                    {
                        droppedObject = item switch
                        {
                            PhotonView photonView when photonView != null => photonView.gameObject,
                            Component component when component != null => component.gameObject,
                            GameObject gameObject when gameObject != null => gameObject,
                            _ => droppedObject
                        };
                    }
                }
                MonitorDrop(owner, droppedObject);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Could not inspect dropped item: {ex.Message}");
            }
        }

        public static HashSet<Guid> CaptureInventoryItemGuids(Player player)
        {
            HashSet<Guid> guids = new HashSet<Guid>();
            if (player == null) return guids;
            if (player.itemSlots != null)
            {
                foreach (ItemSlot? slot in player.itemSlots)
                    AddInventoryItemGuid(guids, slot);
            }
            AddInventoryItemGuid(guids, player.tempFullSlot);
            AddInventoryItemGuid(guids, player.backpackSlot);
            return guids;
        }

        private static void AddInventoryItemGuid(HashSet<Guid> guids, ItemSlot? slot)
        {
            if (slot == null || slot.IsEmpty()) return;
            Guid guid = GetItemGuid(slot.data);
            if (guid != Guid.Empty) guids.Add(guid);
        }

        private static Photon.Realtime.Player? GetInventoryOwner(Player player)
        {
            try
            {
                PhotonView? view = typeof(Player).GetField("view", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(player) as PhotonView;
                if (view?.Owner != null) return view.Owner;
                if (player.character != null && player.character.IsLocal) return PhotonNetwork.LocalPlayer;
            }
            catch { }
            return null;
        }

        public static void MonitorInventoryAdd(Player player, bool itemAdded, ItemInstanceData? instanceData, ItemSlot? resultSlot)
        {
            // AddItem is authoritative on the room host. Attribute the new item to
            // the actor that created or last dropped its instance, never the receiver.
            if (!itemAdded || player == null || !PhotonNetwork.IsMasterClient) return;
            Photon.Realtime.Player? recipient = GetInventoryOwner(player);
            if (recipient == null || recipient.ActorNumber <= 0) return;
            Guid itemGuid = GetItemGuid(instanceData);
            if (itemGuid == Guid.Empty && resultSlot != null)
                itemGuid = GetItemGuid(resultSlot.data);

            // Items embedded in BackpackData are contents of one carried item, not
            // separate inventory additions. Count the backpack itself as one item.
            if (itemGuid != Guid.Empty && (IsRecentBackpackContent(itemGuid) || GetBackpackContentGuids(player).Contains(itemGuid))) return;

            PlayerData recipientData = GetOrCreatePlayerData(recipient);

            // AddItem can run on the host while processing an incoming player's RPC.
            // In that case, the authenticated RPC sender is the actor who caused the
            // inventory change; the inventory recipient (often the host) is not the source.
            int rpcSenderActor = CurrentRpcSenderActorNumber;
            int masterActor = PhotonNetwork.MasterClient != null ? PhotonNetwork.MasterClient.ActorNumber : -1;
            if (rpcSenderActor > 0 && rpcSenderActor != masterActor)
            {
                PlayerData? rpcSource = GetPlayerDataByActor(rpcSenderActor);
                if (rpcSource != null)
                {
                    if (itemGuid != Guid.Empty && !TryMarkRecentInventoryGuid(itemGuid)) return;
                    RecordAttributedInventoryChange(rpcSource, rpcSenderActor, recipientData.PlayerName);
                    return;
                }
            }

            RecordInventoryAdditionByOrigin(itemGuid, recipientData, recipient.ActorNumber);
        }

        public static void MonitorInventorySync(Player player, HashSet<Guid>? itemGuidsBeforeSync)
        {
            // The host already sees authoritative Player.AddItem calls. Other
            // clients compare item instance IDs after the host's inventory RPC.
            if (player == null || PhotonNetwork.IsMasterClient) return;
            Photon.Realtime.Player? recipient = GetInventoryOwner(player);
            if (recipient == null || recipient.ActorNumber <= 0) return;

            PlayerData recipientData = GetOrCreatePlayerData(recipient);
            if (!recipientData.InventoryBaselineInitialized)
            {
                // Joining players receive a full inventory snapshot. Establish a
                // baseline first so that the snapshot itself is not called a flood.
                recipientData.InventoryBaselineInitialized = true;
                return;
            }

            HashSet<Guid> currentGuids = CaptureInventoryItemGuids(player);
            if (itemGuidsBeforeSync == null) return;
            foreach (Guid guid in currentGuids)
                if (!itemGuidsBeforeSync.Contains(guid))
                    RecordInventoryAdditionByOrigin(guid, recipientData, recipient.ActorNumber);
        }

        private static void RecordInventoryAdditionByOrigin(Guid itemGuid, PlayerData recipientData, int recipientActorNum)
        {
            if (IsRecentBackpackContent(itemGuid)) return;
            if (!TryMarkRecentInventoryGuid(itemGuid)) return;
            ItemTrace("inventory+", recipientActorNum, ItemNameFor(itemGuid), itemGuid, "added to their inventory");

            if (!TryGetItemOrigin(itemGuid, out int sourceActorNum) ||
                (PhotonNetwork.MasterClient != null && sourceActorNum == PhotonNetwork.MasterClient.ActorNumber))
            {
                RecordUnattributedInventoryChange(recipientData, recipientActorNum);
                return;
            }

            PlayerData? sourceData = GetPlayerDataByActor(sourceActorNum);
            if (sourceData == null)
            {
                RecordUnattributedInventoryChange(recipientData, recipientActorNum);
                return;
            }
            RecordAttributedInventoryChange(sourceData, sourceActorNum, recipientData.PlayerName);
        }

        private static bool TryMarkRecentInventoryGuid(Guid itemGuid)
        {
            if (itemGuid == Guid.Empty) return false;
            float now = Time.time;
            if (RecentInventoryGuids.TryGetValue(itemGuid, out float seenAt) && now - seenAt < 2f) return false;
            RecentInventoryGuids[itemGuid] = now;

            List<Guid> expired = new List<Guid>();
            foreach (KeyValuePair<Guid, float> pair in RecentInventoryGuids)
                if (now - pair.Value > 2f) expired.Add(pair.Key);
            foreach (Guid oldGuid in expired) RecentInventoryGuids.Remove(oldGuid);
            return true;
        }

        private static void RecordUnattributedInventoryChange(PlayerData recipientData, int recipientActorNum)
        {
            float now = Time.time;
            recipientData.UnattributedInventoryTimes.Enqueue(now);
            PruneItemFloodWindow(recipientData.UnattributedInventoryTimes, now);
            if (recipientData.UnattributedInventoryTimes.Count < ItemFloodTriggerCount || now - recipientData.LastInventoryThresholdLogTime < 1f)
                return;

            recipientData.LastInventoryThresholdLogTime = now;
            Instance?.Logger.LogWarning($"Inventory flood observed for recipient {recipientData.PlayerName} (actor {recipientActorNum}), but no non-host source actor could be confirmed. The recipient was not flagged.");
        }

        private static void RecordAttributedInventoryChange(PlayerData sourceData, int sourceActorNum, string recipientName)
        {
            if (IsRoomHost(sourceActorNum) || IsLagging()) return;
            float now = Time.time;
            if (!sourceData.InventoryActivityObserved)
            {
                sourceData.InventoryActivityObserved = true;
                Instance?.Logger.LogInfo($"Inventory flood attribution observed item origins from {sourceData.PlayerName} (actor {sourceActorNum}).");
            }

            sourceData.InventoryAddTimes.Enqueue(now);
            PruneItemFloodWindow(sourceData.InventoryAddTimes, now);
            sourceData.InventoryAddedItemsCount = sourceData.InventoryAddTimes.Count;
            if (sourceData.InventoryAddedItemsCount < ItemFloodTriggerCount) return;

            if (now - sourceData.LastInventoryThresholdLogTime >= 1f)
            {
                sourceData.LastInventoryThresholdLogTime = now;
                Instance?.Logger.LogWarning($"Inventory flood attributed to {sourceData.PlayerName} (actor {sourceActorNum}): {sourceData.InventoryAddedItemsCount} items delivered to {recipientName} within {ItemFloodRapidWindowSeconds * 1000f:F0} ms.");
            }

            if (now - sourceData.LastItemFloodFlagTime >= ItemFloodFlagCooldownSeconds)
            {
                sourceData.LastItemFloodFlagTime = now;
                FlagOriginal("ItemFlood", sourceActorNum, sourceData.PlayerName, sourceData.PlayerId, "Item Flood", "High risk", $"{sourceData.InventoryAddedItemsCount} inventory additions in {ItemFloodRapidWindowSeconds * 1000f:F0} ms (to {recipientName})");
            }
        }
    }
}
