using System;
using BepInEx.Configuration;

namespace BadScoutWatcher
{
    // Switch for the RPC blocking in NetworkRuleEngine.Authorize (kick mode, unauthorized warps, host-only commands).
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigBlockUnauthorizedRpcs;

        private void BindRpcBlockConfig()
        {
            BindUnidentifiedBlockConfig();
            BindCheatModKickConfig();
            ConfigBlockUnauthorizedRpcs = Config.Bind("Security", "BlockUnauthorizedRpcs", true,
                "Drop network commands the game never lets that player send: kicks while kick mode is off in the run, teleporting another scout without a warp item, " +
                "teleporting yourself in the airport without a warp item, host-only commands from a non-host, and spawn-in-hand requests the game would not allow. " +
                "Every block is written to the lobby log as an RPC line.");
        }

        public static ConfigEntry<bool>? ConfigAutoKickCheatMods;

        public static ConfigEntry<string>? ConfigAutoKickAction;
        public static ConfigEntry<string>? ConfigBlacklistAction;

        /// <summary>True when automatic removals (auto-kick, blacklist) should ban; false when they should only kick.</summary>
        internal static bool AutoActionBans(ConfigEntry<string>? entry) => entry == null || !string.Equals(entry.Value, "Kick", StringComparison.OrdinalIgnoreCase);

        private void BindCheatModKickConfig()
        {
            ConfigAutoKickAction = Config.Bind("Host Rules", "AutoKickAction", "Ban",
                new ConfigDescription("What auto-kick does to a player: 'Ban' uses the game's kick, which also stops that player rejoining this lobby; " +
                    "'Kick' only disconnects them, so they can rejoin.", new AcceptableValueList<string>("Ban", "Kick")));
            ConfigBlacklistAction = Config.Bind("Blacklist", "Action", "Ban",
                new ConfigDescription("What the blacklist does to a blacklisted player or a player with a blacklisted mod: 'Ban' (game kick, they cannot rejoin this lobby) or " +
                    "'Kick' (disconnect only, they can rejoin and will be removed again while they stay blacklisted).", new AcceptableValueList<string>("Ban", "Kick")));
            ConfigAutoKickCheatMods = Config.Bind("Host Rules", "AutoKickCheatMods", true,
                "When AutoKick is on and you host: also kick players whose game shows a known cheat mod (Cherry, Atlas, PEAK-MX), even before they do anything. " +
                "Admin consoles such as PeakConsole are only reported, never kicked.");
        }

        public static ConfigEntry<bool>? ConfigBlockUnidentifiedRpcs;

        private void BindUnidentifiedBlockConfig()
        {
            ConfigBlockUnidentifiedRpcs = Config.Bind("Security", "BlockUnidentifiedRpcs", false,
                "Drop every network command from other players that is neither the game's own nor from a mod you have installed " +
                "(the 'unidentified signals' in the Mods panel). Off by default: it protects your game only, and it can hide a mod's messages " +
                "that you do not have. Each drop is written to the lobby log as an RPC line, once per player and name.");
        }

        internal static bool BlockUnidentifiedOn => ConfigBlockUnidentifiedRpcs != null && ConfigBlockUnidentifiedRpcs.Value;
        internal static bool BlockRpcsOn => ConfigBlockUnauthorizedRpcs == null || ConfigBlockUnauthorizedRpcs.Value;
    }
}
