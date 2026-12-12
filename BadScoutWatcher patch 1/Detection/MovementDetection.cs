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
        private static bool TryGetCharacterData(Component component, out object? character, out object? data)
        {
            character = null;
            data = null;
            try
            {
                // CharacterMovement.character is PEAK's Character object. CharacterData is
                // available through Character.data; treating the first object as CharacterData
                // silently made every movement detector miss its required fields.
                character = component.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(component);
                if (character == null) return false;
                data = character.GetType().GetField("data", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                return data != null;
            }
            catch
            {
                character = null;
                data = null;
                return false;
            }
        }

        public static bool TryGetPeakGrounded(Component component, out bool grounded)
        {
            grounded = true;
            try
            {
                if (!TryGetCharacterData(component, out _, out object? data) || data == null) return false;
                FieldInfo? groundedField = data.GetType().GetField("isGrounded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (groundedField?.GetValue(data) is bool value) { grounded = value; return true; }
            }
            catch { }
            return false;
        }

        public static bool IsFlightExempt(Component component)
        {
            try
            {
                if (!TryGetCharacterData(component, out object? character, out object? data) || character == null || data == null) return true;
                // _dead / passedOut / fullyPassedOut: a ghost or a knocked-out scout is not flying, and their air timer must start fresh after a respawn.
                string[] exemptions = { "isClimbing", "isRopeClimbing", "isVineClimbing", "isCarried", "hasParachute", "_dead", "passedOut", "fullyPassedOut" };
                foreach (string name in exemptions)
                {
                    object? value = data.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                    if (value is bool enabled && enabled) return true;
                }
                object? antigravityTime = data.GetType().GetField("timeInAntigrav", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (antigravityTime is float seconds && seconds > 0f) return true;
                object? climbHandle = data.GetType().GetField("currentClimbHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (climbHandle != null) return true;

                object? refs = character?.GetType().GetField("refs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                object? balloons = refs?.GetType().GetField("balloons", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(refs);
                object? balloonCount = balloons?.GetType().GetProperty("currentBalloonCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(balloons);
                if (balloonCount is int count && count > 0) return true;
                object? parachuteOpen = balloons?.GetType().GetField("_isParachuteOpen", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(balloons);
                if (parachuteOpen is bool open && open) return true;

                object? currentItem = data.GetType().GetProperty("currentItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (currentItem != null && (currentItem.GetType().Name.Contains("Jetpack") || currentItem.GetType().Name.Contains("Parasol"))) return true;
                object? invincible = data.GetType().GetField("isInvincible", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (invincible is bool protectedPlayer && protectedPlayer) return true;

                // Low gravity (Scout's Initiative and similar): the game's own gravity value, plus the synced effect list
                // for players whose data this game does not simulate.
                object? lowGravity = data.GetType().GetField("lowGravAmount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (lowGravity is float lowGravityAmount && lowGravityAmount > 0.001f) return true;
                if (character is Character peakCharacter && peakCharacter.photonView != null && peakCharacter.photonView.Owner != null)
                {
                    int hoverActor = peakCharacter.photonView.Owner.ActorNumber;
                    SampleHoverEffects(hoverActor, character);
                    if (HoverEffectActive(hoverActor)) return true;
                    // Other players only: more reasons a scout is off the ground without flying. Your own player keeps the
                    // exact checks above (the Anti-Fling snap-back depends on them).
                    if (!peakCharacter.photonView.IsMine && HasOtherAirReason(peakCharacter, data)) return true;
                }
                return false;
            }
            catch { return true; }
        }

        // Reasons from the game's own state (checked against the game files): in the airport, passed out, carried or held by
        // another scout or a condor, holding a glider, or standing on another scout.
        private static bool HasOtherAirReason(Character character, object data)
        {
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type type = data.GetType();
                if (character.inAirport) return true;
                foreach (string flag in new[] { "passedOut", "fullyPassedOut" })
                    if (type.GetField(flag, F)?.GetValue(data) is bool on && on) return true;
                foreach (string holder in new[] { "carrier", "carrierCondor", "grabbingPlayer" })
                    if (type.GetField(holder, F)?.GetValue(data) is UnityEngine.Object heldBy && heldBy != null) return true;
                object? item = type.GetProperty("currentItem", F)?.GetValue(data) ?? type.GetField("currentItem", F)?.GetValue(data);
                if (item != null && item.GetType().GetField("gliderHold", F)?.GetValue(item) is bool gliding && gliding) return true;

                Vector3 center = character.Center;
                foreach (Character other in Character.AllCharacters)
                {
                    if (other == null || other == character) continue;
                    Vector3 offset = center - other.Center;
                    if (offset.y > 0f && offset.y < 2.5f && offset.x * offset.x + offset.z * offset.z < 1.44f) return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool TryGetPeakInjury(Component component, out float injury)
        {
            injury = 0f;
            try
            {
                if (!TryGetCharacterData(component, out object? character, out _) || character == null) return false;
                object? refs = character?.GetType().GetField("refs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                object? afflictions = refs?.GetType().GetField("afflictions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(refs);
                MethodInfo? statusMethod = afflictions?.GetType().GetMethod("GetCurrentStatus", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (statusMethod == null || statusMethod.GetParameters().Length != 1) return false;
                Type statusType = statusMethod.GetParameters()[0].ParameterType;
                object injuryType = Enum.ToObject(statusType, 0); // PEAK STATUSTYPE.Injury
                object? value = statusMethod.Invoke(afflictions, new[] { injuryType });
                if (value is float amount) { injury = amount; return true; }
            }
            catch { }
            return false;
        }

        internal static bool IsLandingExempt(Component component)
        {
            try
            {
                if (IsFlightExempt(component)) return true;
                if (!TryGetCharacterData(component, out _, out object? data) || data == null) return true;
                object? parachute = data?.GetType().GetField("hasParachute", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(data);
                if (parachute is bool hasParachute && hasParachute) return true;
                return IsRecentlyWarped(component);
            }
            catch { return false; }
        }

        private static bool IsRecentlyWarped(Component component)
        {
            try
            {
                object? character = component.GetType().GetField("character", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(component);
                if (character == null) return false;
                object? warping = character.GetType().GetProperty("warping", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                if (warping is bool active && active) return true;
                object? lastWarp = character.GetType().GetProperty("timeLastWarped", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(character);
                return lastWarp is float warpTime && Time.time - warpTime < 2f;
            }
            catch { return false; }
        }
    }
}
