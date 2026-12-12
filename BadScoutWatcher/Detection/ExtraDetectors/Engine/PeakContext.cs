using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// What PEAK itself says excuses a movement, stamina, hunger or temperature oddity (balloons, jetpacks, low gravity,
    /// tornadoes, cannons, bouncers, creatures, invincibility ...). These rules decide what excuses an oddity.
    /// Game members are read by name so a game update that renames one makes a check quieter instead of breaking the build.
    /// Every helper answers "excused" when it cannot tell.
    /// </summary>
    internal static class PeakContext
    {
        // Peak.Afflictions.AfflictionType values (checked against Assembly-CSharp.dll).
        private const int InfiniteStamina = 1, FasterBoi = 2, ColdOverTime = 5, Sunscreen = 13, BingBongShield = 14,
                          Invincibility = 16, LowGravity = 17, NoHunger = 21, DoubleJumpAmulet = 23,
                          RadiateInfiniteStam = 24, MassSuperJump = 25;
        private const int StatusFlyTrap = 14;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static Tornado[] tornadoes = new Tornado[0];
        private static ScoutCannon[] cannons = new ScoutCannon[0];
        private static Collider[] bouncers = new Collider[0];
        private static VenusFlyTrap[] flyTraps = new VenusFlyTrap[0];
        private static FrogTongue[] frogs = new FrogTongue[0];
        private static Spider[] spiders = new Spider[0];
        private static RescueHook[] hooks = new RescueHook[0];
        private static float nextTornadoScan, nextCannonScan, nextBouncerScan, nextCreatureScan, nextHaulScan;
        private static MethodInfo? hasAffliction;
        private static Type? afflictionEnum;

        private static bool Same(object? a, object? b)
        {
            return a is UnityEngine.Object ua && b is UnityEngine.Object ub && ua == ub;
        }

        private static object? AfflictionsOf(Character c)
        {
            return GameFields.Get(GameFields.Get(c, "refs"), "afflictions");
        }

        public static bool Has(Character c, int type)
        {
            try
            {
                object? afflictions = AfflictionsOf(c);
                if (!GameFields.Alive(afflictions)) return false;
                if (hasAffliction == null)
                {
                    foreach (MethodInfo method in afflictions!.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        ParameterInfo[] parameters = method.GetParameters();
                        if (method.Name == "HasAfflictionType" && parameters.Length == 2)
                        {
                            hasAffliction = method;
                            afflictionEnum = parameters[0].ParameterType;
                            break;
                        }
                    }
                }
                if (hasAffliction == null || afflictionEnum == null) return false;
                object?[] args = { Enum.ToObject(afflictionEnum, type), null };
                return hasAffliction.Invoke(afflictions, args) is bool result && result;
            }
            catch { return false; }
        }

        private static float AscentValue(string property)
        {
            try
            {
                object? value = typeof(Ascents).GetProperty(property, Static)?.GetValue(null);
                if (value is float f) return f;
            }
            catch { }
            return 1f;
        }

        public static bool Invincible(Character c) => Has(c, Invincibility) || Has(c, BingBongShield);

        public static bool IsSkeleton(Character c) => GameFields.Bool(c.data, "isSkeleton");

        private static bool Holding<T>(Character c) where T : Component
        {
            return GameFields.Get(c.data, "currentItem") is Component item && GameFields.Alive(item) && item.GetComponentInChildren<T>() != null;
        }

        public static bool HoldingRescueHook(Character c) => Holding<RescueHook>(c);

        private static bool HasBalloons(Character c)
        {
            object? balloons = GameFields.Get(GameFields.Get(c, "refs"), "balloons");
            if (!GameFields.Alive(balloons)) return false;
            return GameFields.Float(balloons, "currentBalloonCount") > 0f || GameFields.Bool(balloons, "_isParachuteOpen");
        }

        private static bool WearingJetpack(Character c)
        {
            try
            {
                object? slot = GameFields.Get(GameFields.Get(c, "player"), "backpackSlot");
                if (slot == null) return false;
                MethodInfo? isEmpty = slot.GetType().GetMethod("IsEmpty", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (isEmpty != null && isEmpty.GetParameters().Length == 0 && isEmpty.Invoke(slot, null) is bool empty && empty) return false;
                object? type = GameFields.Get(slot, "backpackType");
                if (type == null) return false;
                int value = Convert.ToInt32(type); // BackpackType: 3 = Jetpack, 4 = Rocketpack
                return value == 3 || value == 4;
            }
            catch { return false; }
        }

        public static bool NearTornado(Vector3 p, float radius)
        {
            if (Time.time >= nextTornadoScan)
            {
                nextTornadoScan = Time.time + 1f;
                tornadoes = UnityEngine.Object.FindObjectsByType<Tornado>(FindObjectsSortMode.None);
            }
            foreach (Tornado tornado in tornadoes)
            {
                if (tornado == null) continue;
                Vector3 d = tornado.transform.position - p;
                d.y = 0f;
                if (d.sqrMagnitude <= radius * radius) return true;
            }
            return false;
        }

        public static bool NearCannon(Vector3 p, float radius)
        {
            if (Time.time >= nextCannonScan)
            {
                nextCannonScan = Time.time + 1f;
                cannons = UnityEngine.Object.FindObjectsByType<ScoutCannon>(FindObjectsSortMode.None);
            }
            foreach (ScoutCannon cannon in cannons)
            {
                if (cannon != null && (cannon.transform.position - p).sqrMagnitude <= radius * radius) return true;
            }
            return false;
        }

        public static bool NearBouncer(Vector3 p, float radius)
        {
            if (Time.time >= nextBouncerScan)
            {
                nextBouncerScan = Time.time + 2f;
                var list = new System.Collections.Generic.List<Collider>();
                foreach (CollisionModifier modifier in UnityEngine.Object.FindObjectsByType<CollisionModifier>(FindObjectsSortMode.None))
                {
                    if (modifier == null || GameFields.Float(modifier, "knockback") <= 0f || !GameFields.Bool(modifier, "preventFallDamageIfKnockback")) continue;
                    Collider? collider = modifier.GetComponent<Collider>();
                    if (collider != null) list.Add(collider);
                }
                bouncers = list.ToArray();
            }
            foreach (Collider collider in bouncers)
            {
                if (collider == null) continue;
                if ((collider.bounds.ClosestPoint(p) - p).sqrMagnitude <= radius * radius) return true;
            }
            return false;
        }

        public static bool BouncedRecently(Character c) => Time.time - GameFields.Float(c.data, "lastBouncedTime", -999f) < 0.5f;

        public static bool FlightExempt(Character c)
        {
            return HasBalloons(c) || WearingJetpack(c) || Holding<JetpackItem>(c) || Holding<Parasol>(c) || Has(c, LowGravity) ||
                   NearTornado(c.Center, 30f);
        }

        public static bool LandingExempt(Character c)
        {
            return HasBalloons(c) || Holding<Parasol>(c) || Has(c, LowGravity) || Invincible(c) || AscentValue("fallDamageMultiplier") == 0f;
        }

        public static bool Hanging(Character c)
        {
            object? data = c.data;
            return GameFields.Has(data, "currentClimbHandle") || GameFields.Bool(data, "isVineClimbing") || GameFields.Float(data, "timeInAntigrav") > 0f;
        }

        public static bool HungerBlocked(Character c)
        {
            return Has(c, NoHunger) || Invincible(c) || IsSkeleton(c) || AscentValue("hungerRateMultiplier") == 0f;
        }

        public static bool StaminaBuffed(Character c)
        {
            return Has(c, InfiniteStamina) || Has(c, RadiateInfiniteStam) || GameFields.Float(c.data, "timeInAntigrav") > 0f ||
                   AscentValue("climbStaminaMultiplier") == 0f;
        }

        public static bool SpeedBuffed(Character c) => Has(c, FasterBoi);

        public static bool JumpExempt(Character c)
        {
            if (HasBalloons(c) || Has(c, LowGravity) || Has(c, MassSuperJump) || Has(c, DoubleJumpAmulet)) return true;
            object? data = c.data;
            if (Time.time - GameFields.Float(data, "lastBouncedTime", -999f) < 3f || GameFields.Float(data, "sincePalJump", 999f) < 3f ||
                GameFields.Float(data, "fallSeconds") > 0f) return true;
            return WearingJetpack(c) || NearTornado(c.Center, 30f) || NearCannon(c.Center, 15f);
        }

        // Is this player being moved by a creature, a rescue hook or a fly trap?
        public static bool HeldByCreature(Character target)
        {
            if (GameSampler.ReadStatus(AfflictionsOf(target), StatusFlyTrap) > 0f) return true;
            if (Time.time >= nextCreatureScan)
            {
                nextCreatureScan = Time.time + 1f;
                flyTraps = UnityEngine.Object.FindObjectsByType<VenusFlyTrap>(FindObjectsSortMode.None);
                frogs = UnityEngine.Object.FindObjectsByType<FrogTongue>(FindObjectsSortMode.None);
            }
            foreach (VenusFlyTrap trap in flyTraps)
                if (trap != null && Same(GameFields.Get(trap, "_targetPlayer"), target)) return true;
            foreach (FrogTongue frog in frogs)
                if (frog != null && Same(GameFields.Get(frog, "_targetCharacter"), target)) return true;
            return false;
        }

        public static bool BeingHauled(Character c)
        {
            if (GameFields.Bool(c.data, "isKinecmatic") || HeldByCreature(c)) return true;
            if (Time.time >= nextHaulScan)
            {
                nextHaulScan = Time.time + 1f;
                spiders = UnityEngine.Object.FindObjectsByType<Spider>(FindObjectsSortMode.None);
                hooks = UnityEngine.Object.FindObjectsByType<RescueHook>(FindObjectsSortMode.None);
            }
            foreach (Spider spider in spiders)
                if (spider != null && Same(GameFields.Get(spider, "targetPlayer"), c)) return true;
            foreach (RescueHook hook in hooks)
                if (hook != null && GameFields.Bool(hook, "isPulling") && Same(GameFields.Get(hook, "targetPlayer"), c)) return true;
            return false;
        }

        // Cold/heat: protected means "no reason to expect this status to rise".
        public static bool ColdProtected(Character c, float hot)
        {
            return Invincible(c) || IsSkeleton(c) || GameFields.Bool(c, "statusesLocked") || Has(c, ColdOverTime) || hot > 0f;
        }

        // ---- Warm zones: lit lanterns, stoves, geysers, hot springs ... are all "status fields" in the game ------------

        private static readonly System.Collections.Generic.List<Component> StatusFields = new System.Collections.Generic.List<Component>();
        private static readonly System.Collections.Generic.Dictionary<Type, MethodInfo?> InFieldMethods = new System.Collections.Generic.Dictionary<Type, MethodInfo?>();
        private static double nextFieldScan;

        private static void RefreshStatusFields()
        {
            double now = WatchClock.Now;
            if (now < nextFieldScan) return;
            nextFieldScan = now + 2.0;
            StatusFields.Clear();
            foreach (string typeName in new[] { "StatusField", "Peak.StatusFieldBase" })
            {
                Type? type = typeof(Character).Assembly.GetType(typeName);
                if (type == null) continue;
                foreach (UnityEngine.Object found in UnityEngine.Object.FindObjectsByType(type, FindObjectsSortMode.None))
                    if (found is Component component && !StatusFields.Contains(component)) StatusFields.Add(component);
            }
        }

        private static bool RemovesCold(Component field)
        {
            if (IsCold(GameFields.Get(field, "statusType")) && ToFloat(GameFields.Get(field, "statusAmountPerSecond")) < 0f) return true;
            if (GameFields.Get(field, "additionalStatuses") is System.Collections.IEnumerable extra)
                foreach (object? entry in extra)
                    if (IsCold(GameFields.Get(entry, "statusType")) && ToFloat(GameFields.Get(entry, "statusAmountPerSecond")) < 0f) return true;
            return false;
        }

        private static bool IsCold(object? status) => status != null && status.ToString() == "Cold";

        private static float ToFloat(object? value)
        {
            try { return value == null ? 0f : Convert.ToSingle(value); }
            catch { return 0f; }
        }

        /// <summary>True while the scout stands in a zone that takes cold away (lit lantern, portable stove, geyser, hot spring ...). Answers false when it cannot tell.</summary>
        public static bool InColdRemovingField(Character c)
        {
            try
            {
                RefreshStatusFields();
                foreach (Component field in StatusFields)
                {
                    if (field == null || !field.gameObject.activeInHierarchy || !RemovesCold(field)) continue;
                    Type type = field.GetType();
                    if (!InFieldMethods.TryGetValue(type, out MethodInfo? method))
                    {
                        method = type.GetMethod("CharacterInField", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Character) }, null);
                        InFieldMethods[type] = method;
                    }
                    if (method != null && method.Invoke(field, new object[] { c }) is bool inside && inside) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool HeatProtected(Character c, float cold)
        {
            if (Invincible(c) || IsSkeleton(c) || GameFields.Bool(c, "statusesLocked") || cold > 0f) return true;
            if (Has(c, Sunscreen) || GameFields.Bool(c.data, "wearingSunscreen")) return true;
            if (GameFields.Get(c.data, "currentItem") is Component item && GameFields.Alive(item))
            {
                if (GameFields.Bool(item, "gliderHold")) return true;
                Parasol? parasol = item.GetComponentInChildren<Parasol>();
                if (parasol != null) return GameFields.Bool(parasol, "isOpen");
            }
            return false;
        }

        public static bool InRun()
        {
            try
            {
                object? local = typeof(Character).GetField("localCharacter", Static)?.GetValue(null);
                if (!GameFields.Alive(local)) return false;
                string scene = SceneManager.GetActiveScene().name;
                return scene != "Airport" && scene != "Title";
            }
            catch { return false; }
        }

        public static bool IsDownOrCarried(Character c)
        {
            object? data = c.data;
            return data == null || GameFields.Bool(data, "dead") || GameFields.Bool(data, "fullyPassedOut") || GameFields.Bool(data, "isCarried");
        }

        // Straight-line solid terrain between two positions (one ray each way must hit terrain).
        public static float SolidThickness(Vector3 a, Vector3 b, int terrainMask)
        {
            if (terrainMask == 0) return 0f;
            Vector3 delta = b - a;
            float length = delta.magnitude;
            if (length < 0.3f || length > 25f) return 0f;
            Vector3 direction = delta / length;
            if (!Physics.Raycast(a, direction, out RaycastHit forward, length, terrainMask, QueryTriggerInteraction.Ignore)) return 0f;
            if (!Physics.Raycast(b, -direction, out RaycastHit backward, length, terrainMask, QueryTriggerInteraction.Ignore)) return 0f;
            float thickness = length - forward.distance - backward.distance;
            return thickness > 0f ? thickness : 0f;
        }
    }
}
