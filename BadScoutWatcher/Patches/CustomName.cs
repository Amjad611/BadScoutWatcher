using System;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using Photon.Pun;

namespace BadScoutWatcher
{
    /// <summary>
    /// Optional: the name other players see for you. Before every connect and join the game copies your Steam name into Photon's local
    /// NickName (NetworkingUtilities.GetUsername, PhotonUtility.UpdateNickname). This replaces that value on its way in, so the custom name
    /// is what Photon sends to the lobby. Only the local player is touched. The real name the game set is remembered, so it comes back
    /// when the option is switched off.
    /// </summary>
    internal static class CustomName
    {
        private const int MaxLength = 32; // the game cuts other players' names to 32 characters
        private static readonly Regex RichText = new Regex("<.*?>", RegexOptions.Compiled);
        private static string? realName;   // the last name the game set for the local player
        private static string? lastCustom; // the custom name this class last put in place, never mistaken for the real one
        private static bool applying;      // true while this class sets the name itself

        public static void Apply(Harmony harmony)
        {
            MethodInfo? setter = typeof(Photon.Realtime.Player).GetProperty("NickName", BindingFlags.Instance | BindingFlags.Public)?.GetSetMethod();
            if (setter == null) return;
            harmony.Patch(setter, prefix: new HarmonyMethod(typeof(CustomName), nameof(Prefix)));
        }

        public static void Prefix(Photon.Realtime.Player __instance, ref string value)
        {
            try
            {
                if (__instance == null || !__instance.IsLocal) return;
                if (!applying && value != lastCustom) realName = value;
                string? custom = ActiveName();
                if (custom != null) { lastCustom = custom; value = custom; }
            }
            catch { /* never let the name patch break a name change */ }
        }

        // Called when the option or the name changes: the lobby sees the new name (or the real one again) right away.
        public static void Refresh()
        {
            try
            {
                Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
                if (local == null) return;
                if (realName == null && !string.IsNullOrEmpty(local.NickName) && local.NickName != lastCustom) realName = local.NickName;
                string? custom = ActiveName();
                // Back to your own name: ask the game for it the same way it does before a connect (your Steam name), and only
                // if that fails use the name the game was seen setting.
                string? target = custom ?? GameName() ?? realName;
                if (string.IsNullOrEmpty(target)) return;
                if (custom != null) lastCustom = custom;
                applying = true;
                try { local.NickName = target; }
                finally { applying = false; }
                UnityEngine.Debug.Log(custom != null ? "[BadScoutWatcher] CustomName: the custom name is now in use." : "[BadScoutWatcher] CustomName: your own name is back.");
            }
            catch { }
        }

        // NetworkingUtilities.GetUsername() is what the game itself puts into Photon's NickName (your Steam name without formatting tags).
        private static string? GameName()
        {
            try
            {
                Type? type = AccessTools.TypeByName("Peak.Network.NetworkingUtilities");
                MethodInfo? method = type?.GetMethod("GetUsername", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                string? name = method?.Invoke(null, null) as string;
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch { return null; }
        }

        private static string? ActiveName()
        {
            var enabled = BadScoutWatcherPlugin.ConfigCustomNameEnabled;
            var name = BadScoutWatcherPlugin.ConfigCustomName;
            if (enabled == null || name == null || !enabled.Value) return null;
            string clean = Clean(name.Value);
            return clean.Length == 0 ? null : clean;
        }

        // No formatting tags (the game removes them from names too), no control characters, at most 32 characters.
        internal static string Clean(string? text)
        {
            string withoutTags = RichText.Replace(text ?? string.Empty, string.Empty);
            var builder = new StringBuilder();
            foreach (char c in withoutTags) if (!char.IsControl(c)) builder.Append(c);
            string clean = builder.ToString().Trim();
            return clean.Length > MaxLength ? clean.Substring(0, MaxLength).TrimEnd() : clean;
        }

        internal static string RandomName() => "Scout" + new Random(Guid.NewGuid().GetHashCode()).Next(1000, 10000);
    }
}
