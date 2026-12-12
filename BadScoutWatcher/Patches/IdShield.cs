using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace BadScoutWatcher
{
    /// <summary>
    /// Optional: when another mod (a DLL loaded from BepInEx/plugins) reads a Photon user id, it gets a fake Steam-style number instead of the
    /// real one. The game, Photon, Unity and BadScoutWatcher itself always get the real id: the caller is found from the call stack, and
    /// anything that is not a plugin DLL is trusted, so the game is never affected.
    /// Limits (it is not a lock): a mod can still ask Steam directly, read the private field by reflection or remove this patch, and a mod that
    /// needs the real id (for example to open a profile) gets a fake one unless it is listed in ScrambleExceptions.
    /// </summary>
    internal static class IdShield
    {
        private const int MaxFramesChecked = 12;
        private static readonly Dictionary<MethodBase, string?> CallerCache = new Dictionary<MethodBase, string?>(); // method -> plugin assembly name, or null = trusted
        private static readonly Dictionary<string, string> FakeIds = new Dictionary<string, string>();
        private static readonly HashSet<string> Reported = new HashSet<string>();
        private static readonly object Sync = new object();
        private static string? pluginRoot;
        private static Assembly? ownAssembly;

        public static void Apply(Harmony harmony)
        {
            ownAssembly = typeof(IdShield).Assembly;
            pluginRoot = NormalizePath(Paths.PluginPath);
            int patched = 0;
            foreach (Type type in new[] { typeof(Photon.Realtime.Player), typeof(Photon.Realtime.AuthenticationValues) })
            {
                MethodInfo? getter = type.GetProperty("UserId", BindingFlags.Instance | BindingFlags.Public)?.GetGetMethod();
                if (getter == null) continue;
                harmony.Patch(getter, postfix: new HarmonyMethod(typeof(IdShield), nameof(Postfix)));
                patched++;
            }
            UnityEngine.Debug.Log($"[BadScoutWatcher] IdShield: {patched} Photon user id getter(s) patched (active only while ScrambleSteamIdsForMods is on).");
        }

        public static void Postfix(ref string __result)
        {
            try
            {
                if (string.IsNullOrEmpty(__result)) return;
                var enabled = BadScoutWatcherPlugin.ConfigScrambleIdsForMods;
                if (enabled == null || !enabled.Value) return;

                string? modName = FindCallingPlugin();
                if (modName == null || IsException(modName)) return;

                __result = FakeIdFor(__result);
                lock (Sync)
                {
                    if (Reported.Add(modName))
                        UnityEngine.Debug.Log($"[BadScoutWatcher] IdShield: the mod '{modName}' read a Steam id and got a fake one (add it to ScrambleExceptions if it needs the real id).");
                }
            }
            catch { /* never let the shield break an id read */ }
        }

        // The first stack frame that is not this patch, the Photon getter or dynamic code; null when it belongs to the game or anything that
        // is not a plugin DLL.
        private static string? FindCallingPlugin()
        {
            for (int depth = 1; depth <= MaxFramesChecked; depth++)
            {
                MethodBase? method = new StackFrame(depth, false).GetMethod();
                if (method == null) return null;
                Type? declaring = method.DeclaringType;
                if (declaring == null) continue;                       // dynamic method (a Harmony wrapper): look at the next frame
                if (declaring == typeof(IdShield)) continue;
                if (declaring == typeof(Photon.Realtime.Player) || declaring == typeof(Photon.Realtime.AuthenticationValues)) continue;
                return ClassifyCaller(method, declaring);
            }
            return null;
        }

        private static string? ClassifyCaller(MethodBase method, Type declaring)
        {
            lock (Sync)
            {
                if (CallerCache.TryGetValue(method, out string? cached)) return cached;
            }
            string? result = null;
            try
            {
                Assembly assembly = declaring.Assembly;
                if (assembly != ownAssembly)
                {
                    string location = assembly.Location;
                    string? normalized = string.IsNullOrEmpty(location) ? null : NormalizePath(location);
                    if (normalized != null && pluginRoot != null && normalized.StartsWith(pluginRoot, StringComparison.OrdinalIgnoreCase))
                        result = assembly.GetName().Name;
                }
            }
            catch { result = null; }
            lock (Sync) CallerCache[method] = result;
            return result;
        }

        private static bool IsException(string assemblyName)
        {
            string? list = BadScoutWatcherPlugin.ConfigScrambleExceptions?.Value;
            if (string.IsNullOrWhiteSpace(list)) return false;
            foreach (string part in list!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (string.Equals(part.Trim(), assemblyName, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Same real id always gives the same fake id inside one session, so a mod that uses the id as a dictionary key keeps working.
        // It looks like a Steam id (17 digits starting with 7656119) so code that parses it does not fail, and it cannot be turned back.
        private static string FakeIdFor(string realId)
        {
            lock (Sync)
            {
                if (FakeIds.TryGetValue(realId, out string? known)) return known;
                byte[] input = Encoding.UTF8.GetBytes("idshield:" + realId);
                byte[] data = new byte[BadScoutWatcherPlugin.IdSaltBytes.Length + input.Length];
                Buffer.BlockCopy(BadScoutWatcherPlugin.IdSaltBytes, 0, data, 0, BadScoutWatcherPlugin.IdSaltBytes.Length);
                Buffer.BlockCopy(input, 0, data, BadScoutWatcherPlugin.IdSaltBytes.Length, input.Length);
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(data);
                    ulong number = BitConverter.ToUInt64(hash, 0) % 10000000000UL;
                    string fake = "7656119" + number.ToString("D10");
                    FakeIds[realId] = fake;
                    return fake;
                }
            }
        }

        private static string NormalizePath(string path)
        {
            try { return System.IO.Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/') + "/"; }
            catch { return path.Replace('\\', '/'); }
        }
    }
}
