using System;
using UnityEngine;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// Builds a detector Sample from PEAK's network movement packet plus the remote Character's state.
    /// Every exemption leans towards "do not flag": when a value cannot be read it counts as exempt.
    /// </summary>
    internal static class GameSampler
    {
        private const int StatusInjury = 0;
        private const int StatusHunger = 1;
        private const int StatusCold = 2;
        private const int StatusHot = 8;

        private static readonly RaycastHit[] HitBuffer = new RaycastHit[24];
        private static int terrainMask = int.MinValue;

        public static Sample Build(Character character, ExtraPlayerState st, CharacterSyncData packet, bool grounded,
            bool flightExempt, Component? tracked, double now, float gap, bool wantFloor, bool wantSolid, bool wantLanding, int injuryEvents)
        {
            object? data = character.data;
            object? refs = GameFields.Get(character, "refs");
            object? afflictions = GameFields.Get(refs, "afflictions");
            // Webs and fly traps hold a player in place; being held is never evidence of cheating.
            bool trapped = GameFields.Bool(afflictions, "isWebbed") || GameFields.Bool(afflictions, "isFlyTrapped");
            Vector3 position = character.transform.position;
            Vector3 velocity = ReadVelocity(packet);

            // fallSeconds is a countdown that may not tick on a remote copy of the character, so a value that
            // has not changed for 3 s is treated as stale instead of excusing the player forever.
            float fallSeconds = GameFields.Float(data, "fallSeconds");
            if (Mathf.Abs(fallSeconds - st.LastFallSeconds) > 0.0001f) st.FallChangedAt = now;
            st.LastFallSeconds = fallSeconds;
            bool falling = fallSeconds > 0.05f && (now - st.FallChangedAt) < 3.0;
            bool down = PeakContext.IsDownOrCarried(character) || PeakContext.BeingHauled(character) || GameFields.Bool(data, "dead") || GameFields.Bool(data, "passedOut") || GameFields.Bool(data, "fullyPassedOut") ||
                        GameFields.Bool(data, "isCarried") || GameFields.Has(data, "carrier") || GameFields.Has(data, "carrierCondor") ||
                        GameFields.Has(data, "grabbingPlayer") || GameFields.Has(data, "grabbedPlayer") || trapped || falling;
            bool warping = GameFields.Bool(character, "warping");
            float lastWarp = GameFields.Float(character, "timeLastWarped", -999f);
            bool atCheckpoint = (now - st.LastTeleportEventAt) < 4.0 || (Time.time - lastWarp) < 4f;

            float bounced = Time.time - GameFields.Float(data, "lastBouncedTime", -999f);
            float frogged = Time.time - GameFields.Float(data, "lastFroggedTime", -999f);
            bool launched = GameFields.Bool(data, "launchedByCannon") || bounced < 3f || frogged < 3f;
            flightExempt = flightExempt || PeakContext.FlightExempt(character);
            bool jumpExempt = flightExempt || launched || GameFields.Float(data, "extraJumps") > 0f ||
                              GameFields.Float(data, "lowGravAmount") > 0f || atCheckpoint || PeakContext.JumpExempt(character) ||
                              PeakContext.NearBouncer(character.Center, 3f);

            float hunger = ReadStatus(afflictions, StatusHunger);
            float injury = ReadStatus(afflictions, StatusInjury);
            TrackStatusSync(afflictions, st, now, hunger);
            // Hunger only means something if the remote player's statuses are actually reaching us: blocked until
            // some status value has been seen to change at least once.
            bool hungerBlocked = !st.StatusSyncProven || !GameFields.Bool(afflictions, "canGetHungry", true) || PeakContext.HungerBlocked(character);

            bool hanging = GameFields.Bool(data, "isVineClimbing") || GameFields.Bool(data, "isClimbingAnything") || PeakContext.Hanging(character);
            bool inAirport = GameFields.Bool(character, "inAirport");

            var s = new Sample
            {
                Time = now,
                PacketGap = gap,
                X = position.x, Y = position.y, Z = position.z,
                VX = velocity.x, VY = velocity.y, VZ = velocity.z,
                Grounded = grounded,
                Climbing = packet.isClimbing,
                Rope = packet.ropeClimbing,
                Sprinting = packet.isSprinting,
                Stamina = packet.stammina,
                MaxStamina = 1f,
                ExtraStamina = packet.extraStammina,
                Hunger = hunger,
                // Remote injury values do not always replicate, so injury events seen by the AddStatus hook count too
                // (more injury evidence can only make the Landing check quieter).
                Injury = injury + injuryEvents * 0.1f,
                DownOrCarried = down,
                FlightExempt = flightExempt,
                LandingExempt = true,
                InRun = !inAirport && !GameFields.Bool(data, "dead") && PeakContext.InRun(),
                Warping = warping,
                SolidThickness = 0f,
                Hanging = hanging,
                HungerBlocked = hungerBlocked,
                StaminaBuffed = PeakContext.StaminaBuffed(character) || GameFields.Bool(character, "infiniteStam") ||
                                (GameFields.Get(refs, "infiniteStamSphere") is Component sphere && GameFields.Alive(sphere) && sphere.gameObject.activeInHierarchy),
                // Sliding down a slope, being thrown or knocked over, cannons and bouncers all move faster than running.
                SpeedBuffed = PeakContext.SpeedBuffed(character) || PeakContext.NearCannon(character.Center, 15f) || launched || velocity.y < -3f || falling || GameFields.Float(data, "slippy") > 0f,
                AtCheckpoint = atCheckpoint,
                JumpExempt = jumpExempt,
                OwnJump = (now - st.LastJumpRpcAt) < 2.0,
                FloorBelow = 0f
            };

            if (wantLanding && tracked != null)
                s.LandingExempt = flightExempt || PeakContext.LandingExempt(character) || BadScoutWatcherPlugin.IsLandingExempt(tracked);
            if (wantFloor && grounded && !down && !warping)
                s.FloorBelow = FloorBelow(character);
            if (wantSolid && !down && !warping && !atCheckpoint && gap <= 0.3f && st.HasLastPosition)
                s.SolidThickness = PeakContext.SolidThickness(st.LastPosition, position, TerrainMask());

            st.LastPosition = position;
            st.HasLastPosition = true;
            return s;
        }

        public static Vector3 ReadVelocity(CharacterSyncData packet)
        {
            object? raw = GameFields.Get(packet, "averageVelocity");
            if (raw is Vector3 vector) return vector;
            return new Vector3(GameFields.Float(raw, "x"), GameFields.Float(raw, "y"), GameFields.Float(raw, "z"));
        }

        private static System.Reflection.MethodInfo? statusMethod;
        private static Type? statusEnum;

        public static float ReadStatus(object? afflictions, int index)
        {
            if (!GameFields.Alive(afflictions)) return 0f;
            try
            {
                if (statusMethod == null)
                {
                    var method = afflictions!.GetType().GetMethod("GetCurrentStatus",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (method == null || method.GetParameters().Length != 1) return 0f;
                    statusMethod = method;
                    statusEnum = method.GetParameters()[0].ParameterType;
                }
                object key = Enum.ToObject(statusEnum!, index);
                return statusMethod.Invoke(afflictions, new[] { key }) is float value ? value : 0f;
            }
            catch { return 0f; }
        }

        public static float ReadHot(object? afflictions) => ReadStatus(afflictions, StatusHot);
        public static float ReadCold(object? afflictions) => ReadStatus(afflictions, StatusCold);

        // Remote statuses only mean something if they actually update on our side; track whether any
        // status other than hunger has changed recently.
        private static void TrackStatusSync(object? afflictions, ExtraPlayerState st, double now, float hunger)
        {
            float sum = 0f;
            if (GameFields.Get(afflictions, "currentStatuses") is float[] statuses)
            {
                for (int i = 0; i < statuses.Length; i++) sum += statuses[i];
            }
            if (!float.IsNaN(st.LastOtherStatusSum) && Mathf.Abs(sum - st.LastOtherStatusSum) > 0.0005f)
                st.StatusSyncProven = true;
            st.LastOtherStatusSum = sum;
        }

        // Distance from the player's feet to the nearest thing below them, ignoring their own body.
        // Five rays (centre + 0.6 m around it) so a player standing on a ledge edge still finds the ledge, and
        // "found nothing" counts as 0 (unknown) - the check can only ever be quieter, never invent height.
        private static readonly Vector3[] FloorOffsets =
        {
            Vector3.zero, new Vector3(0.6f, 0f, 0f), new Vector3(-0.6f, 0f, 0f), new Vector3(0f, 0f, 0.6f), new Vector3(0f, 0f, -0.6f)
        };

        // Distance from the scout's feet to the floor below them, or -1 when nothing solid is found within 60 m.
        internal static float HeightAboveFloor(Character character)
        {
            try
            {
                Vector3 center = character.Center;
                float best = float.MaxValue;
                foreach (Vector3 offset in FloorOffsets)
                {
                    int count = Physics.RaycastNonAlloc(center + offset, Vector3.down, HitBuffer, 60f, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < count; i++)
                    {
                        Collider? collider = HitBuffer[i].collider;
                        if (collider == null) continue;
                        if (collider.GetComponentInParent<Character>() == character) continue;
                        if (HitBuffer[i].distance < best) best = HitBuffer[i].distance;
                    }
                }
                return best == float.MaxValue ? -1f : Mathf.Max(0f, best - 1.0f);
            }
            catch { return -1f; }
        }

        private static float FloorBelow(Character character)
        {
            try
            {
                Vector3 center = character.Center;
                float best = float.MaxValue;
                foreach (Vector3 offset in FloorOffsets)
                {
                    int count = Physics.RaycastNonAlloc(center + offset, Vector3.down, HitBuffer, 60f, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < count; i++)
                    {
                        Collider? collider = HitBuffer[i].collider;
                        if (collider == null) continue;
                        if (collider.GetComponentInParent<Character>() == character) continue;
                        if (HitBuffer[i].distance < best) best = HitBuffer[i].distance;
                    }
                }
                if (best == float.MaxValue) return 0f;
                return Mathf.Max(0f, best - 1.0f);
            }
            catch { return 0f; }
        }

        private static int TerrainMask()
        {
            if (terrainMask != int.MinValue) return terrainMask;
            terrainMask = 0;
            try
            {
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object? value = typeof(HelperFunctions).GetField("terrainMapMask", flags)?.GetValue(null) ??
                                typeof(HelperFunctions).GetProperty("terrainMapMask", flags)?.GetValue(null);
                if (value is LayerMask layerMask) terrainMask = layerMask.value;
                else if (value is int mask) terrainMask = mask;
            }
            catch { }
            return terrainMask;
        }
    }
}
