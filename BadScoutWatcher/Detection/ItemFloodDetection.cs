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
        // Item-flood detection is paused while the game or connection is stalling: Photon delivers the
        // messages that piled up during a hitch in one burst, which looks exactly like a flood.
        private const float LagHitchSeconds = 0.25f;
        private const int HighPingMs = 350;
        private const float LagGraceSeconds = 2f;
        private static float lastLagAt = -999f;
        private static float lastUpdateRealtime;

        private static readonly Dictionary<int, float> FloodDeletedItemIds = new Dictionary<int, float>();

        public sealed class FloodItemRef
        {
            public GameObject? Obj;
            public float At;
        }

        private static void RecordItemActivity(PlayerData p, int actorNum, GameObject? itemObject, bool scorePlayer = true, float eventTime = -1f)
        {
            if (itemObject == null) return;
            if (IsRoomHost(actorNum) || IsLagging()) return;
            if (IsRecentBackpackContent(GetItemGuid(itemObject))) return;
            float now = Time.time;
            float spawnTime = eventTime >= 0f ? eventTime : now;
            int instanceId = itemObject.GetInstanceID();
            if (p.RecentItemInstanceIds.TryGetValue(instanceId, out float seenAt) && now - seenAt < 2f) return;
            p.RecentItemInstanceIds[instanceId] = now;
            List<int> expiredIds = new List<int>();
            foreach (var pair in p.RecentItemInstanceIds)
                if (now - pair.Value > 2f) expiredIds.Add(pair.Key);
            foreach (int expiredId in expiredIds) p.RecentItemInstanceIds.Remove(expiredId);

            if (!p.ItemActivityObserved)
            {
                p.ItemActivityObserved = true;
                Instance?.Logger.LogInfo($"Item-spawn monitoring observed a PEAK item for {p.PlayerName} (actor {actorNum}).");
            }
            p.ItemSpawnTimes.Enqueue(spawnTime);
            PruneItemFloodWindow(p.ItemSpawnTimes, spawnTime);
            p.SpawnedItemsCount = p.ItemSpawnTimes.Count;
            TrackFloodItem(p, itemObject, now);
            // A flood is already being cleaned up: this item is new spam from the same player.
            if (IsFloodDeleteActive(p, now)) ExtendFloodDeletion(p, actorNum, itemObject, now);
            if (scorePlayer) CheckSustainedSameItem(p, actorNum, itemObject, spawnTime);
            if (p.SpawnedItemsCount < ItemFloodTriggerCount) return;

            HandleItemFloodResponse(p, actorNum, p.SpawnedItemsCount,
                $"{p.SpawnedItemsCount} item spawns in {ItemFloodRapidWindowSeconds * 1000f:F0} ms", itemObject,
                $"Item-spam threshold reached for actor {actorNum}", scorePlayer);
        }

        // Slow spam: the same item created again and again over several seconds (e.g. 26 frogs in 10 s) never reaches
        // the 6-in-half-a-second rule above. Normal play stays far below this (gliders re-appear when equipped, so they are excluded).
        private const float SustainedWindowSeconds = 10f;
        private const int SustainedSameItemCount = 12;

        private static void CheckSustainedSameItem(PlayerData p, int actorNum, GameObject itemObject, float now)
        {
            string name = ItemNameFor(GetItemGuid(itemObject), itemObject);
            string lower = name.ToLowerInvariant();
            if (lower.Contains("glider") || lower.Contains("parasol") || lower.Contains("passport") || lower.Contains("backpack") || name == "?") return;
            if (!p.SameItemSpawnTimes.TryGetValue(name, out Queue<float>? times))
            {
                times = new Queue<float>();
                p.SameItemSpawnTimes[name] = times;
            }
            times.Enqueue(now);
            while (times.Count > 0 && now - times.Peek() > SustainedWindowSeconds) times.Dequeue();
            if (times.Count < SustainedSameItemCount) return;
            if (now - p.LastItemFloodFlagTime < ItemFloodFlagCooldownSeconds) return;
            p.LastItemFloodFlagTime = now;
            FlagOriginal("ItemFlood", actorNum, p.PlayerName, p.PlayerId, "Item Spam", "High risk",
                $"{times.Count} x {name} created in {SustainedWindowSeconds:F0} s");
            NoteModSignal(actorNum, null, "item spawner behaviour (unlisted mod suspected)");
        }

        private static void RecordItemDropActivity(PlayerData p, int actorNum, GameObject? droppedObject)
        {
            if (IsRoomHost(actorNum) || IsLagging()) return;
            float now = Time.time;
            if (droppedObject != null)
            {
                int instanceId = droppedObject.GetInstanceID();
                if (p.RecentItemDropIds.TryGetValue(instanceId, out float seenAt) && now - seenAt < 0.2f) return;
                p.RecentItemDropIds[instanceId] = now;
                List<int> expiredIds = new List<int>();
                foreach (KeyValuePair<int, float> pair in p.RecentItemDropIds)
                    if (now - pair.Value > 2f) expiredIds.Add(pair.Key);
                foreach (int expiredId in expiredIds) p.RecentItemDropIds.Remove(expiredId);
            }

            p.ItemDropTimes.Enqueue(now);
            PruneItemFloodWindow(p.ItemDropTimes, now);
            p.DroppedItemsCount = p.ItemDropTimes.Count;
            TrackFloodItem(p, droppedObject, now);
            if (IsFloodDeleteActive(p, now)) ExtendFloodDeletion(p, actorNum, droppedObject, now);
            if (p.DroppedItemsCount < ItemFloodTriggerCount) return;

            HandleItemFloodResponse(p, actorNum, p.DroppedItemsCount,
                $"{p.DroppedItemsCount} item drops in {ItemFloodRapidWindowSeconds * 1000f:F0} ms", droppedObject,
                $"Item-drop flood threshold reached for actor {actorNum}", scorePlayer: true);
        }

        private static void HandleItemFloodResponse(PlayerData p, int actorNum, int eventCount, string description, GameObject? itemObject, string logPrefix, bool scorePlayer)
        {
            float now = Time.time;
            if (now - p.LastItemThresholdLogTime >= 1f)
            {
                p.LastItemThresholdLogTime = now;
                Instance?.Logger.LogWarning($"{logPrefix}: {eventCount} item events within {ItemFloodRapidWindowSeconds * 1000f:F0} ms.");
            }

            if (scorePlayer && now - p.LastItemFloodFlagTime >= ItemFloodFlagCooldownSeconds)
            {
                p.LastItemFloodFlagTime = now;
                FlagOriginal("ItemFlood", actorNum, p.PlayerName, p.PlayerId, "Item Flood", "High risk", description);
            }

            // After the flag, remove the spam items. Only items this player newly created in the flood
            // window are removed; items that already existed are never touched.
            bool deletionOn = ConfigItemDeletion != null && ConfigItemDeletion.Value;
            if (deletionOn && !p.IsTrusted)
            {
                StartFloodDeletion(p, actorNum, now);
            }
            else if (now - p.LastItemDeleteLogTime >= 1f)
            {
                p.LastItemDeleteLogTime = now;
                Instance?.Logger.LogWarning(deletionOn
                    ? $"Item flood from actor {actorNum} was detected, but the player is trusted, so nothing was removed."
                    : $"Item flood from actor {actorNum} was detected, but Anti-Item Flooding is disabled.");
            }
        }

        private static void TrackFloodItem(PlayerData p, GameObject? itemObject, float now)
        {
            if (itemObject == null) return;
            p.RecentFloodItems.Enqueue(new FloodItemRef { Obj = itemObject, At = now });
            while (p.RecentFloodItems.Count > 0 && now - p.RecentFloodItems.Peek().At >= ItemFloodRapidWindowSeconds)
                p.RecentFloodItems.Dequeue();
        }

        private static bool IsFloodDeleteActive(PlayerData p, float now)
        {
            return p.FloodDeleteUntil > 0f && now < p.FloodDeleteUntil &&
                   ConfigItemDeletion != null && ConfigItemDeletion.Value && !p.IsTrusted;
        }

        // Called when a flood is flagged: removes the spam items already created in the flood window and
        // keeps removing this player's new items until none have appeared for ItemFloodRapidWindowSeconds.
        private static void StartFloodDeletion(PlayerData p, int actorNum, float now)
        {
            bool wasActive = p.FloodDeleteUntil > 0f && now < p.FloodDeleteUntil;
            p.FloodDeleteUntil = now + ItemFloodRapidWindowSeconds;
            foreach (FloodItemRef item in p.RecentFloodItems)
                DeleteFloodItem(p, actorNum, item.Obj);
            p.RecentFloodItems.Clear();

            if (!wasActive)
            {
                Instance?.Logger.LogInfo($"Item-flood deletion started for {p.PlayerName} (actor {actorNum}).");
                LobbyLogger.Record("DELETE", $"{p.PlayerName} (actor {actorNum}) | item-flood deletion started");
            }
        }

        private static void ExtendFloodDeletion(PlayerData p, int actorNum, GameObject? itemObject, float now)
        {
            p.FloodDeleteUntil = now + ItemFloodRapidWindowSeconds;
            DeleteFloodItem(p, actorNum, itemObject);
        }

        private static void DeleteFloodItem(PlayerData p, int actorNum, GameObject? itemObject)
        {
            if (itemObject == null) return;
            int id = itemObject.GetInstanceID();
            float now = Time.time;
            if (FloodDeletedItemIds.ContainsKey(id)) return;
            FloodDeletedItemIds[id] = now;
            if (FloodDeletedItemIds.Count > 256)
            {
                List<int> old = new List<int>();
                foreach (KeyValuePair<int, float> pair in FloodDeletedItemIds)
                    if (now - pair.Value > 5f) old.Add(pair.Key);
                foreach (int oldId in old) FloodDeletedItemIds.Remove(oldId);
            }

            bool isHost = PhotonNetwork.IsMasterClient;
            if (!TryDeleteFloodedItem(itemObject)) return;
            p.FloodDeletedCount++;
            if (now - p.LastItemDeleteLogTime >= 1f)
            {
                p.LastItemDeleteLogTime = now;
                Instance?.Logger.LogInfo(isHost
                    ? $"Item flood from actor {actorNum}: removed spam item(s) for everyone."
                    : $"Item flood from actor {actorNum}: removed spam item(s) from your game only (only the host can remove them for everyone).");
            }
        }

        private static void UpdateLagState()
        {
            float real = Time.realtimeSinceStartup;
            if (lastUpdateRealtime > 0f && real - lastUpdateRealtime > LagHitchSeconds) lastLagAt = real;
            lastUpdateRealtime = real;
        }

        // True during a frame hitch, a high-ping spike, and for LagGraceSeconds afterwards.
        internal static bool IsLagging()
        {
            float real = Time.realtimeSinceStartup;
            // Photon dispatches in FixedUpdate, which runs before Update in the same frame, so also
            // measure how long it has been since the last Update ran.
            if (lastUpdateRealtime > 0f && real - lastUpdateRealtime > LagHitchSeconds) lastLagAt = real;
            try
            {
                if (PhotonNetwork.InRoom && PhotonNetwork.GetPing() > HighPingMs) lastLagAt = real;
            }
            catch { }
            bool lagging = real - lastLagAt < LagGraceSeconds;
            LagStateChanged(lagging, PhotonNetwork.InRoom && PhotonNetwork.GetPing() > HighPingMs ? "ping over " + HighPingMs + " ms" : "game hitch");
            return lagging;
        }

        // The room host instantiates items for the game itself (level generation, luggage, spawners),
        // so its spawns look like a flood but are not player activity.
        private static bool IsRoomHost(int actorNum)
        {
            return PhotonNetwork.MasterClient != null && PhotonNetwork.MasterClient.ActorNumber == actorNum;
        }

        private static void PruneItemFloodWindow(Queue<float> eventTimes, float now)
        {
            while (eventTimes.Count > 0 && now - eventTimes.Peek() >= ItemFloodRapidWindowSeconds)
                eventTimes.Dequeue();
        }

        private static void ResetExpiredItemFloodWindows()
        {
            float now = Time.time;
            foreach (PlayerData p in Players.Values)
            {
                if (p == null) continue;

                PruneItemFloodWindow(p.ItemSpawnTimes, now);
                p.SpawnedItemsCount = p.ItemSpawnTimes.Count;
                PruneItemFloodWindow(p.ItemDropTimes, now);
                p.DroppedItemsCount = p.ItemDropTimes.Count;
                PruneItemFloodWindow(p.InventoryAddTimes, now);
                p.InventoryAddedItemsCount = p.InventoryAddTimes.Count;
                PruneItemFloodWindow(p.UnattributedInventoryTimes, now);

                while (p.RecentFloodItems.Count > 0 && now - p.RecentFloodItems.Peek().At >= ItemFloodRapidWindowSeconds)
                    p.RecentFloodItems.Dequeue();

                if (p.FloodDeleteUntil > 0f && now >= p.FloodDeleteUntil)
                {
                    p.FloodDeleteUntil = -1f;
                    Instance?.Logger.LogInfo($"Item-flood deletion ended for {p.PlayerName} (actor {p.ActorNumber}): {p.FloodDeletedCount} item(s) removed.");
                    LobbyLogger.Record("DELETE", $"{p.PlayerName} (actor {p.ActorNumber}) | item-flood deletion ended, {p.FloodDeletedCount} item(s) removed");
                    p.FloodDeletedCount = 0;
                }
            }
        }

        private static bool TryDeleteFloodedItem(GameObject itemObject)
        {
            if (itemObject == null || !PhotonNetwork.InRoom)
                return false;

            PhotonView? spawnedView = itemObject.GetComponent<PhotonView>() ?? itemObject.GetComponentInChildren<PhotonView>(true);
            if (!PhotonNetwork.IsMasterClient || spawnedView == null)
            {
                // Only the room host can destroy a networked object for everyone. Everyone else (and any
                // item without a PhotonView) removes just their own local copy.
                UnityEngine.Object.Destroy(spawnedView != null ? spawnedView.gameObject : itemObject);
                return true;
            }

            try
            {
                PhotonNetwork.Destroy(spawnedView.gameObject);
                if (Instance != null)
                    Instance.StartCoroutine(VerifyFloodItemRemoval(spawnedView));
                return true;
            }
            catch (Exception ex)
            {
                Instance?.Logger.LogWarning($"Network removal of spam item failed: {ex.Message}");
                return false;
            }
        }

        private static IEnumerator VerifyFloodItemRemoval(PhotonView spawnedView)
        {
            yield return null;
            if (spawnedView != null && spawnedView.gameObject != null)
                Instance?.Logger.LogWarning("Photon did not remove the spam item after the destroy request; check the room host and item ownership.");
        }
    }
}
