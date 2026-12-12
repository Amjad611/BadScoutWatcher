using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Effects and items that let a scout hover, float or fall slowly. Scout's Initiative, for example, is used up on use and
    // gives every scout within ~13 m the Low Gravity effect, so the effect (not the item) is what the mod must watch.
    // Effects are read from the synced status list of each remote player on every movement packet; the exemption lasts a
    // few seconds after the effect ends because the scout is usually still in the air. Item names (config) are an extra,
    // optional way to exempt items that stay in the inventory.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<string>? ConfigHoverItemNames;

        private static readonly Dictionary<int, KeyValuePair<float, string[]>> LoadoutCache = new Dictionary<int, KeyValuePair<float, string[]>>();
        private static readonly Dictionary<int, float> LoadoutLoggedAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> HoverEffectUntil = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> HoverSampledAt = new Dictionary<int, float>();
        private const float HoverGraceSeconds = 15f;
        private const float GliderGraceSeconds = 10f;
        private static readonly string[] BuiltInHoverWords = { "glider", "parasol" };
        private static readonly Dictionary<int, float> GliderSeenAt = new Dictionary<int, float>();
        private static string[] hoverWords = new string[0];
        private static string hoverWordsSource = "\u0001";

        private void BindHoverItemsConfig()
        {
            ConfigHoverItemNames = Config.Bind("Exemptions", "HoverItemNames", "",
                "Optional. Comma-separated words. A player carrying an item whose name contains one of them is not flagged by the air checks " +
                "(Airborne, Flight, Defying gravity, Walking on air, Super jump, Landing). Spaces, dashes and case are ignored.");
        }

        private static string Normalize(string text)
        {
            var chars = new List<char>();
            foreach (char c in text) if (char.IsLetterOrDigit(c)) chars.Add(char.ToLowerInvariant(c));
            return new string(chars.ToArray());
        }

        private static string[] HoverWords()
        {
            string source = ConfigHoverItemNames != null ? ConfigHoverItemNames.Value : "";
            if (source != hoverWordsSource)
            {
                hoverWordsSource = source;
                hoverWords = source.Split(',').Select(Normalize).Where(w => w.Length > 0).ToArray();
            }
            return hoverWords;
        }

        private static object? Member(object? target, string name)
        {
            if (target == null) return null;
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = target.GetType();
            try
            {
                PropertyInfo? property = type.GetProperty(name, F);
                if (property != null && property.GetIndexParameters().Length == 0) return property.GetValue(target);
                return type.GetField(name, F)?.GetValue(target);
            }
            catch { return null; }
        }

        // Names of everything the player holds: the item in hand, every inventory slot, the temporary slot and the backpack.
        internal static string[] LoadoutNames(int actorNum)
        {
            float now = Time.time;
            if (LoadoutCache.TryGetValue(actorNum, out KeyValuePair<float, string[]> cached) && now - cached.Key < 1f) return cached.Value;

            var names = new List<string>();
            try
            {
                if (Players.TryGetValue(actorNum, out PlayerData? p) && p != null && p.PlayerComponent != null &&
                    TryGetCharacterData(p.PlayerComponent, out object? character, out object? data) && character != null)
                {
                    object? held = Member(data, "currentItem");
                    if (held is Component heldComponent && heldComponent != null) names.Add(heldComponent.gameObject.name);

                    object? player = Member(character, "player");
                    var slots = new List<object?>();
                    if (Member(player, "itemSlots") is IEnumerable slotList) foreach (object? slot in slotList) slots.Add(slot);
                    slots.Add(Member(player, "tempFullSlot"));
                    slots.Add(Member(player, "backpackSlot"));
                    foreach (object? slot in slots)
                    {
                        if (slot == null) continue;
                        MethodInfo? getName = slot.GetType().GetMethod("GetPrefabName", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                        if (getName?.Invoke(slot, null) is string name && name.Length > 0) names.Add(name);
                    }
                }
            }
            catch { }

            string[] result = names.ToArray();
            LoadoutCache[actorNum] = new KeyValuePair<float, string[]>(now, result);
            return result;
        }

        // Called for every movement packet of a remote player (throttled): remembers when they last had a hover effect.
        internal static void SampleHoverEffects(int actorNum, object? character)
        {
            float now = Time.time;
            if (HoverSampledAt.TryGetValue(actorNum, out float last) && now - last < 0.25f) return;
            HoverSampledAt[actorNum] = now;
            try
            {
                object? afflictions = Member(Member(character, "refs"), "afflictions");
                if (!(Member(afflictions, "afflictionList") is IEnumerable list)) return;
                foreach (object? affliction in list)
                {
                    if (affliction == null) continue;
                    MethodInfo? type = affliction.GetType().GetMethod("GetAfflictionType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    string kind = type?.Invoke(affliction, null)?.ToString() ?? "";
                    if (kind.Contains("Gravity") || kind.Contains("SuperJump") || kind.Contains("DoubleJump") || kind.Contains("Float") || kind.Contains("Wind"))
                    {
                        HoverEffectUntil[actorNum] = now + HoverGraceSeconds;
                        return;
                    }
                }
            }
            catch { }
        }

        internal static bool HoverEffectActive(int actorNum)
        {
            return HoverEffectUntil.TryGetValue(actorNum, out float until) && Time.time <= until;
        }

        // The same air state at the same time for most of the lobby (for example three scouts all "floating" 6 m up with zero
        // vertical speed, as in the 2026-10-29 lobby log) is something in the game or the connection, not three cheaters.
        // True when this scout and at least two others (or every other remote scout, when there are only two) have been
        // off the ground for 8 s or more.
        internal static bool GroupAirEvent(int actorNum)
        {
            try
            {
                int local = PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : -1;
                int remote = 0, inAir = 0;
                bool self = false;
                foreach (KeyValuePair<int, PlayerData> entry in Players)
                {
                    PlayerData? other = entry.Value;
                    if (other == null || entry.Key == local || other.PlayerComponent == null) continue;
                    remote++;
                    if (other.AirborneStartedAt >= 0f && other.AirborneTimer >= 8f)
                    {
                        inAir++;
                        if (entry.Key == actorNum) self = true;
                    }
                }
                return self && inAir >= 2 && (inAir >= 3 || inAir == remote);
            }
            catch { return false; }
        }

        public static bool HasHoverItem(int actorNum)
        {
            string? reason = HoverExemptReason(actorNum);
            if (reason == null) return false;
            LogSkip(actorNum, "air checks", reason);
            return true;
        }

        // Why the air checks skip this player (null = they do not). The reason is written to the lobby log.
        private static string? HoverExemptReason(int actorNum)
        {
            if (HoverEffectActive(actorNum)) return "hover / low-gravity effect active (effects: " + EffectsText(actorNum) + ")";
            if (GroupAirEvent(actorNum)) return "group air event: most of the lobby is off the ground at the same time";
            // Glider and Parasol are built in: carrying one anywhere (hand, slot, backpack) exempts the air checks, and the
            // exemption lasts a few seconds after it is gone because the scout is usually still descending.
            float now = Time.time;
            string[] words = HoverWords();
            foreach (string item in LoadoutNames(actorNum))
            {
                string normalized = Normalize(item);
                foreach (string word in BuiltInHoverWords)
                    if (normalized.Contains(word)) { GliderSeenAt[actorNum] = now; return "carrying " + item; }
                foreach (string word in words)
                    if (normalized.Contains(word)) return "carrying configured hover item " + item;
            }
            return GliderSeenAt.TryGetValue(actorNum, out float seen) && now - seen <= GliderGraceSeconds ? "had a Glider/Parasol a moment ago" : null;
        }

        // Writes what a player is carrying and which effects they have, so the exact item name can be copied into the config.
        internal static void LogLoadout(int actorNum, string detector)
        {
            if (Instance == null) return;
            float now = Time.time;
            if (LoadoutLoggedAt.TryGetValue(actorNum, out float last) && now - last < 30f) return;
            LoadoutLoggedAt[actorNum] = now;
            try
            {
                string effects = "?";
                if (Players.TryGetValue(actorNum, out PlayerData? p) && p != null && p.PlayerComponent != null &&
                    TryGetCharacterData(p.PlayerComponent, out object? character, out _) && character != null)
                {
                    object? afflictions = Member(Member(character, "refs"), "afflictions");
                    if (Member(afflictions, "afflictionList") is IEnumerable list)
                    {
                        var kinds = new List<string>();
                        foreach (object? affliction in list)
                        {
                            if (affliction == null) continue;
                            MethodInfo? type = affliction.GetType().GetMethod("GetAfflictionType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                            kinds.Add(type?.Invoke(affliction, null)?.ToString() ?? affliction.GetType().Name);
                        }
                        effects = kinds.Count == 0 ? "none" : string.Join(", ", kinds.ToArray());
                    }
                }
                string items = string.Join(", ", LoadoutNames(actorNum));
                string loadout = $"[Loadout] actor {actorNum} | {detector} | items: {(items.Length == 0 ? "none seen" : items)} | effects: {effects}";
                Instance.Logger.LogInfo(loadout);
                LobbyNote("LOADOUT", loadout.Substring("[Loadout] ".Length));
            }
            catch { }
        }
    }
}
