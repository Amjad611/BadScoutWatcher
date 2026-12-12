using System;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;

namespace BadScoutWatcher
{
    // Photon user ids are Steam ids. They never need to appear in the log files, so by default they are replaced by a short
    // tag that is only valid for this session: the same player keeps the same tag, so log lines can still be matched up,
    // but the tag cannot be turned back into a Steam id (it is salted with random bytes created at start-up).
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigHideIds;
        public static ConfigEntry<bool>? ConfigScrambleIdsForMods;
        public static ConfigEntry<string>? ConfigScrambleExceptions;
        public static ConfigEntry<bool>? ConfigCustomNameEnabled;
        public static ConfigEntry<string>? ConfigCustomName;
        public static ConfigEntry<bool>? ConfigStreamerMode;
        public static ConfigEntry<bool>? ConfigCleanLogs;
        public static ConfigEntry<int>? ConfigKeepLogDays;
        internal static byte[] IdSaltBytes => IdSalt;
        private static readonly byte[] IdSalt = CreateSalt();

        private static byte[] CreateSalt()
        {
            var salt = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(salt);
            return salt;
        }

        private void BindPrivacyConfig()
        {
            ConfigHideIds = Config.Bind("Privacy", "HideSteamIds", true,
                "Keep Steam ids out of the log files. Players are shown with a short tag that changes every session. " +
                "Turn off only if you need the real ids for a report.");
            ConfigScrambleIdsForMods = Config.Bind("Privacy", "ScrambleSteamIdsForMods", false,
                "When another mod (a DLL in BepInEx/plugins) reads a player's Photon user id (the Steam id), it gets a fake Steam-style number instead. " +
                "The game itself, Photon and BadScoutWatcher always get the real id. This is not a lock: a mod can still ask Steam directly or read it by reflection, " +
                "and a mod that needs the real id will get a fake one unless it is listed in ScrambleExceptions. Off by default.");
            ConfigScrambleExceptions = Config.Bind("Privacy", "ScrambleExceptions", "",
                "Mods that should still get the real id when ScrambleSteamIdsForMods is on: their assembly (DLL) names separated by commas, for example Better_Kick,SomeOtherMod. " +
                "The log (BepInEx/LogOutput.log) names every mod that got a fake id.");
            ConfigCustomNameEnabled = Config.Bind("Privacy", "UseCustomName", false,
                "Show other players the name in CustomName instead of your Steam name. Everyone in the lobby sees it, and so does every mod. Off by default.");
            ConfigCustomName = Config.Bind("Privacy", "CustomName", "",
                "The name to show: at most 32 characters, formatting tags are removed. Used only while UseCustomName is on.");
            ConfigCustomNameEnabled.SettingChanged += (sender, args) => CustomName.Refresh();
            ConfigCustomName.SettingChanged += (sender, args) => CustomName.Refresh();
            ConfigStreamerMode = Config.Bind("Privacy", "StreamerMode", false,
                "Hide other players' names in this mod's own windows (Lobby Watch, warning banner, player list, mods page): they show Player 3 or You instead, and the log viewer is hidden. Nothing in the game changes. Off by default.");
            ConfigCleanLogs = Config.Bind("Privacy", "CleanLogs", true,
                "Remove your Windows user name (from file paths), IP addresses and account ids from the lobby log files this mod writes. Player names stay.");
            ConfigKeepLogDays = Config.Bind("Logging", "KeepLogDays", 7,
                new ConfigDescription("Delete lobby log folders older than this many days (7 by default). 0 keeps everything. Only BepInEx/BSWLobbyLogs/LobbyLog ... folders and this mod's own log files in them are touched.",
                    new AcceptableValueRange<int>(0, 365)));
            ConfigKeepLogDays.SettingChanged += (sender, args) => LogRetention.Run();
        }

        // The text to write for a player's user id.
        internal static string PublicId(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return "0";
            if (ConfigHideIds != null && !ConfigHideIds.Value) return userId!;
            using (var sha = SHA256.Create())
            {
                byte[] input = Encoding.UTF8.GetBytes(userId!);
                byte[] data = new byte[IdSalt.Length + input.Length];
                Buffer.BlockCopy(IdSalt, 0, data, 0, IdSalt.Length);
                Buffer.BlockCopy(input, 0, data, IdSalt.Length, input.Length);
                byte[] hash = sha.ComputeHash(data);
                return "#" + BitConverter.ToString(hash, 0, 3).Replace("-", string.Empty).ToLowerInvariant();
            }
        }
    }
}
