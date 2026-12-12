namespace BadScoutWatcher.Detectors
{
    public static class DetectorIds
    {
        public const string Puppeteer = "Puppeteer";
        public const string ForceSpam = "ForceSpam";
        public const string ForeignRevive = "ForeignRevive";
        public const string SelfWarp = "SelfWarp";
        public const string ItemSpawn = "ItemSpawn";
        public const string Flight = "Flight";
        public const string Noclip = "Noclip";
        public const string Stamina = "Stamina";
        public const string Teleport = "Teleport";
        public const string Hunger = "Hunger";
        public const string Speed = "Speed";
        public const string Landing = "Landing";
        public const string Replay = "Replay";
        public const string Earrape = "Earrape";
        public const string NotSpeech = "NotSpeech";
        public const string Nonstop = "Nonstop";
        public const string HostKick = "HostKick";
        public const string HostTimer = "HostTimer";
        public const string ColdHeat = "ColdHeat";
        public const string SuperJump = "SuperJump";
        public const string SpawnRequest = "SpawnRequest";
        public const string ImpossibleItem = "ImpossibleItem";
        public const string OutOfBiome = "OutOfBiome";
        public const string UnnaturalItem = "UnnaturalItem";
        public const string ItemFlood = "ItemFlood";
        public const string ForcedMute = "ForcedMute";
        public const string ForceWin = "ForceWin";
        public const string Fling = "Fling";
        public const string IgnoredKick = "IgnoredKick";
        public const string HugeForce = "HugeForce";
        public const string GroundedInAir = "GroundedInAir";
        public const string DefyGravity = "DefyGravity";
        public const string VoidPosition = "VoidPosition";
        public const string HostOnlySpawn = "HostOnlySpawn";

        public static readonly string[] All = new string[34]
        {
            "Puppeteer", "ForceSpam", "ForeignRevive", "SelfWarp", "ItemSpawn", "Flight", "Noclip", "Stamina", "Teleport", "Hunger",
            "Speed", "Landing", "Replay", "Earrape", "NotSpeech", "Nonstop", "HostKick", "HostTimer", "ColdHeat", "SuperJump",
            "SpawnRequest", "ImpossibleItem", "OutOfBiome", "UnnaturalItem", "ItemFlood", "ForcedMute", "ForceWin", "Fling", "IgnoredKick", "HugeForce",
            "GroundedInAir", "DefyGravity", "VoidPosition", "HostOnlySpawn"
        };

        public static string DisplayName(string id)
        {
            return id switch
            {
                "Puppeteer" => "Puppeteer", 
                "ForceSpam" => "Force spam", 
                "ForeignRevive" => "Foreign revive", 
                "SelfWarp" => "Self-warp", 
                "ItemSpawn" => "Item from nothing", 
                "Flight" => "Flight", 
                "Noclip" => "Noclip", 
                "Stamina" => "Endless stamina", 
                "Teleport" => "Teleport", 
                "Hunger" => "No hunger", 
                "Speed" => "Speed", 
                "Landing" => "Impossible landing", 
                "Replay" => "Replayed clip", 
                "Earrape" => "Earrape", 
                "NotSpeech" => "Not speech", 
                "Nonstop" => "Nonstop audio", 
                "HostKick" => "Kick without being host", 
                "HostTimer" => "Timer change without being host", 
                "ColdHeat" => "Immune to cold/heat", 
                "SuperJump" => "Super jump", 
                "SpawnRequest" => "Spawn request to host", 
                "ImpossibleItem" => "Impossible item", 
                "OutOfBiome" => "Out-of-biome item", 
                "UnnaturalItem" => "Unnatural item", 
                "ItemFlood" => "Item flood", 
                "ForcedMute" => "Forced mute", 
                "ForceWin" => "Forced run end", 
                "Fling" => "Fling", 
                "IgnoredKick" => "Ignored a kick", 
                "HugeForce" => "Impossible push", 
                "GroundedInAir" => "Walking on air", 
                "DefyGravity" => "Defying gravity", 
                "VoidPosition" => "Below the map", 
                "HostOnlySpawn" => "Host-only object", 
                _ => id, 
            };
        }

        public static string Reliability(string id)
        {
            switch (id)
            {
            case "Puppeteer":
            case "HostKick":
            case "ForceWin":
            case "ForcedMute":
            case "IgnoredKick":
            case "ImpossibleItem":
                return "Proof";
            case "HostTimer":
            case "ItemFlood":
            case "HugeForce":
            case "ForceSpam":
            case "SelfWarp":
            case "Teleport":
            case "OutOfBiome":
            case "DefyGravity":
            case "GroundedInAir":
            case "UnnaturalItem":
            case "VoidPosition":
            case "HostOnlySpawn":
            case "Noclip":
            case "Replay":
            case "SpawnRequest":
            case "Fling":
                return "Strong";
            case "ItemSpawn":
            case "ColdHeat":
            case "ForeignRevive":
            case "Flight":
            case "Earrape":
            case "Stamina":
                return "Medium";
            default:
                return "Weak";
            }
        }

        public static string Family(string id)
        {
            switch (id)
            {
            case "Flight":
            case "SuperJump":
            case "Landing":
            case "DefyGravity":
                return "airborne";
            case "Noclip":
            case "Teleport":
            case "Speed":
            case "VoidPosition":
                return "position";
            case "Hunger":
            case "Stamina":
            case "ColdHeat":
                return "survival";
            case "Replay":
            case "NotSpeech":
            case "Nonstop":
            case "Earrape":
                return "voice";
            case "ItemFlood":
            case "ItemSpawn":
            case "UnnaturalItem":
            case "SpawnRequest":
            case "ImpossibleItem":
            case "OutOfBiome":
            case "HostOnlySpawn":
                return "items";
            case "GroundedInAir":
                return "animation";
            case "Fling":
                return "fling";
            default:
                return "network";
            }
        }
    }
}
