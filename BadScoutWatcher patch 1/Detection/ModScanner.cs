using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Mod scan. Photon never tells a client which mods another player has installed, so this works from what the other
    // player's game sends over the network:
    //   - RPC names the vanilla game does not define. When the RPC belongs to a mod that is installed here too, the mod is
    //     named (with its version); otherwise the RPC name is listed as an unidentified signal.
    //   - Photon player properties other than the three the game sets itself (UserID, PlatformFamily, ProductUserID).
    // A mod that sends nothing (a purely local mod) cannot be seen. For your own game the exact plugin list is read from
    // BepInEx. This only informs; it never adds danger points, because having mods is not cheating.
    // Handshake: a player who runs BadScoutWatcher with [Mod Scan] ShareMyMods on publishes their plugin list in one Photon
    // player property ("BSW"). Everyone running BadScoutWatcher then sees that exact list. It is a declaration, not proof:
    // a mod the player left out but that still sends network data is shown as "not in their shared list".
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigModScan;

        private sealed class ModSignals
        {
            public readonly HashSet<string> Mods = new HashSet<string>();
            public readonly HashSet<string> Unknown = new HashSet<string>();
        }

        private static readonly HashSet<string> VanillaRpcNames = new HashSet<string>();
        // Registry of mods you may not have installed (BadScoutWatcher.KnownMods.txt): RPC names and property keys -> mod name.
        private static readonly Dictionary<string, string> KnownRpcMods = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> KnownPropertyMods = new Dictionary<string, string>();
        // BepInEx plugin id -> mod name ("guid: id = Name" lines of the registry). Used to name the ids in the host's PEAKLib.Core list.
        private static readonly Dictionary<string, string> KnownGuidMods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Plugin ids of known cheat / admin-console mods, matched against the host's PEAKLib.Core plugin list.
        private static readonly Dictionary<string, string> CheatModGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "com.mister9982.cubex", "Cube X" },
            { "com.maxkir041.peakmx", "PEAK-MX" },
            { "pichau.peak.adminmenu", "Peak Admin Menu" },
            { "com.github.wwshare.advancedconsole", "PeakConsole (admin console)" },
            { "com.github.thanks.transform", "Transform" },
            { "com.bananegame.enemycontrol", "EnemyControl" },
            { "dsh.peak.trainer", "Ne Ai PEAK trainer" },
            { "dsh.peak.kill", "Kill" },
            { "com.sponge.peakcheats", "SpongePEAKCheats" },
            { "com.kz.admin_menukz", "Admin_menukz" },
            { "com.proteuzada.peakproteu.final", "Peak ModMenu (Proteu)" },
        };
        private static bool knownModsLoaded;
        private static readonly Dictionary<string, string> ModRpcOwners = new Dictionary<string, string>();
        private static readonly List<string> LocalMods = new List<string>();
        private static readonly Dictionary<string, string> LocalModKeys = new Dictionary<string, string>();
        private static readonly Dictionary<int, ModSignals> ModSignalsByActor = new Dictionary<int, ModSignals>();
        private const string ShareKey = "BSW";
        private const int MaxSharedChars = 900;
        private static readonly HashSet<string> VanillaPlayerProperties = new HashSet<string> { "UserID", "PlatformFamily", "ProductUserID", ShareKey };

        private sealed class SharedList
        {
            public List<string> Names = new List<string>();
            public int Total;
            public bool FromHost; // the host's plugin list as sent by PEAKLib.Core, not a BadScoutWatcher handshake
        }

        private static readonly Dictionary<int, SharedList> SharedByActor = new Dictionary<int, SharedList>();
        private static string lastPublished = string.Empty;
        private static float nextPublishAt;
        public static ConfigEntry<bool>? ConfigShareMods;
        public static ConfigEntry<bool>? ConfigLearnToKnownMods;
        private static bool modMapsBuilt;

        // Property keys learned from your installed mods (read from their DLLs in the background, as data only).
        private static volatile bool learnedReady;
        private static Dictionary<string, SortedSet<string>>? learnedProps;

        private static void StartKeyScan()
        {
            try
            {
                string own = typeof(BadScoutWatcherPlugin).Assembly.Location;
                var jobs = new List<KeyValuePair<string, string>>();   // mod name, dll path
                foreach (PluginInfo info in Chainloader.PluginInfos.Values)
                {
                    string path = info.Location ?? string.Empty;
                    if (path.Length == 0 || string.Equals(path, own, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path)) continue;
                    jobs.Add(new KeyValuePair<string, string>(info.Metadata.Name, path));
                }
                if (jobs.Count == 0) return;
                var worker = new System.Threading.Thread(() => RunKeyScan(jobs)) { IsBackground = true, Name = "BSW key scan" };
                worker.Priority = System.Threading.ThreadPriority.BelowNormal;
                worker.Start();
            }
            catch (Exception ex)
            {
                Instance?.Logger.LogWarning($"[ModScan] could not start the property key scan: {ex.Message}");
            }
        }

        private static void RunKeyScan(List<KeyValuePair<string, string>> jobs)
        {
            try
            {
                var found = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
                int failed = 0;
                foreach (KeyValuePair<string, string> job in jobs)
                {
                    try
                    {
                        foreach (string key in ReadKeysOf(job.Value))
                        {
                            if (!found.TryGetValue(key, out SortedSet<string>? owners)) { owners = new SortedSet<string>(StringComparer.OrdinalIgnoreCase); found[key] = owners; }
                            owners.Add(job.Key);
                        }
                    }
                    catch { failed++; }
                }
                if (failed > 0) Instance?.Logger.LogInfo($"[ModScan] property key scan: {failed} DLL(s) could not be read and were skipped.");
                learnedProps = found;
                learnedReady = true;
            }
            catch { }
        }

        // A separate method so a problem loading Mono.Cecil only fails this call (caught by the caller), never the mod.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<string> ReadKeysOf(string path) => ModKeyScanner.ReadPropertyKeys(path);

        // Main thread: adds what was read from your installed mods (property keys from the scan, RPC names from the plugin assemblies) to the
        // registry in memory (the registry files always win), writes everything to BepInEx/config/BadScoutWatcher.LearnedMods.txt in the registry
        // format, and appends the lines that were new to BepInEx/config/BadScoutWatcher.KnownMods.txt (nothing there is changed or removed).
        private static void MergeLearnedKeys()
        {
            learnedReady = false;
            Dictionary<string, SortedSet<string>>? learned = learnedProps;
            learnedProps = null;
            if (learned == null) return;
            try
            {
                var allLines = new List<string>();
                var newLines = new List<string>();
                int propNew = 0, rpcNew = 0;
                foreach (KeyValuePair<string, SortedSet<string>> entry in learned.OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    string key = entry.Key;
                    if (key.Length < 5 || key == ShareKey || VanillaPlayerProperties.Contains(key)) continue;
                    string joined = string.Join(" / ", entry.Value.ToArray());
                    string line = entry.Value.Count == 1 ? "prop: " + key + " = " + joined : "prop: " + key + " = ambiguous (" + joined + ")";
                    allLines.Add(line);
                    if (KnownPropertyMods.ContainsKey(key)) continue;
                    KnownPropertyMods[key] = entry.Value.Count == 1 ? joined : "one of: " + joined;
                    newLines.Add(line);
                    propNew++;
                }
                foreach (KeyValuePair<string, string> owner in ModRpcOwners.OrderBy(o => o.Key, StringComparer.Ordinal))
                {
                    string name = owner.Key;
                    if (name.Length < 5 || VanillaRpcNames.Contains(name)) continue;
                    int space = owner.Value.LastIndexOf(' ');
                    string mod = space > 0 ? owner.Value.Substring(0, space) : owner.Value;   // "Name 1.0.1" -> "Name"
                    string line = "rpc: " + name + " = " + mod;
                    allLines.Add(line);
                    if (KnownRpcMods.ContainsKey(name)) continue;
                    KnownRpcMods[name] = mod;
                    newLines.Add(line);
                    rpcNew++;
                }

                string file = System.IO.Path.Combine(Paths.ConfigPath, "BadScoutWatcher.LearnedMods.txt");
                var text = new List<string>
                {
                    "# Signals read from the mods installed on this PC (written by BadScoutWatcher, never loaded from).",
                    "# Same format as BadScoutWatcher.KnownMods.txt. New lines are also appended to that file when LearnFromInstalledMods is on."
                };
                text.AddRange(allLines);
                string content = string.Join(Environment.NewLine, text.ToArray()) + Environment.NewLine;
                if (!System.IO.File.Exists(file) || System.IO.File.ReadAllText(file) != content) System.IO.File.WriteAllText(file, content);

                int appended = 0;
                if (ConfigLearnToKnownMods == null || ConfigLearnToKnownMods.Value) appended = AppendToKnownModsFile(newLines);
                Instance?.Logger.LogInfo($"[ModScan] Read from your installed mods: {allLines.Count} signal(s), {propNew} property key(s) and {rpcNew} RPC name(s) new to the registry, {appended} line(s) added to BadScoutWatcher.KnownMods.txt.");
            }
            catch (Exception ex)
            {
                Instance?.Logger.LogWarning($"[ModScan] could not use the signals of your installed mods: {ex.Message}");
            }
        }

        // Appends lines whose key is not in the file yet. Existing lines are never touched.
        private static int AppendToKnownModsFile(List<string> lines)
        {
            if (lines.Count == 0) return 0;
            string file = System.IO.Path.Combine(Paths.ConfigPath, "BadScoutWatcher.KnownMods.txt");
            var present = new HashSet<string>(StringComparer.Ordinal);
            bool endsWithNewline = true;
            if (System.IO.File.Exists(file))
            {
                string existing = System.IO.File.ReadAllText(file);
                endsWithNewline = existing.Length == 0 || existing.EndsWith("\n", StringComparison.Ordinal);
                foreach (string raw in existing.Split('\n'))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq > 0 && (line.StartsWith("prop:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("rpc:", StringComparison.OrdinalIgnoreCase)))
                        present.Add(line.Substring(0, eq).Trim());
                }
            }
            var toAdd = new List<string>();
            foreach (string line in lines)
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && present.Add(line.Substring(0, eq).Trim())) toAdd.Add(line);
            }
            if (toAdd.Count == 0) return 0;
            var sb = new System.Text.StringBuilder();
            if (!endsWithNewline) sb.Append(Environment.NewLine);
            sb.Append("# Added by BadScoutWatcher from the mods installed on this PC (").Append(DateTime.Now.ToString("yyyy-MM-dd")).Append(')').Append(Environment.NewLine);
            foreach (string line in toAdd) sb.Append(line).Append(Environment.NewLine);
            System.IO.File.AppendAllText(file, sb.ToString());
            return toAdd.Count;
        }

        private static GUIStyle? modLineStyle;
        private static GUIStyle? modTitleStyle;
        private const int MaxUnknownSignals = 24;

        private void BindModScanConfig()
        {
            ConfigModScan = Config.Bind("Mod Scan", "Enabled", true,
                "Show which mods other players seem to have (from the network data their game sends) and list your own mods.");
            ConfigReportCheatMods = Config.Bind("Mod Scan", "ReportCheatMods", true,
                "Show a notice and write a log line when another player's game carries the marker of a known cheat or admin-console mod " +
                "(Cherry, Atlas, PEAK-MX, PeakConsole). Information only: nobody is flagged or kicked for it. Use the Blacklist to keep them out.");
            ConfigShareMods = Config.Bind("Mod Scan", "ShareMyMods", true,
                "Tell other BadScoutWatcher users which mods you have (names and versions, nothing else) so they see an exact list. " +
                "Everyone in the lobby can read it. Turn off to keep your mod list private.");
            ConfigLearnToKnownMods = Config.Bind("Mod Scan", "LearnFromInstalledMods", true,
                "Read the RPC names and player property keys of the mods you have installed (from their files, nothing is run) and add the new ones to " +
                "BepInEx/config/BadScoutWatcher.KnownMods.txt, so players with those mods are recognized by name. Only new lines are appended; nothing is changed or removed. " +
                "Nothing leaves your PC.");
        }

        private static bool ModScanOn => ConfigModScan == null || ConfigModScan.Value;

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null)!; }
            catch { return new Type[0]; }
        }

        private static IEnumerable<string> RpcNamesOf(Assembly assembly)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type type in SafeTypes(assembly))
            {
                MethodInfo[] methods;
                try { methods = type.GetMethods(F); } catch { continue; }
                foreach (MethodInfo method in methods)
                {
                    bool isRpc;
                    try { isRpc = method.IsDefined(typeof(PunRPC), false); } catch { continue; }
                    if (isRpc) yield return method.Name;
                }
            }
        }

        // Reads BadScoutWatcher.KnownMods.txt (BepInEx/config first, then next to the plugin DLL). Lines: "rpc: Name = Mod",
        // "prop: key = Mod", "guid: plugin.id = Mod", "#" starts a comment. Entries marked ambiguous (several mods use the name) are kept as "one of ...".
        // Mods often name all their property keys with the same capital prefix (FAbk, FAmb, FA_S ... all start with "FA").
        // When a key is not in the registry but its prefix is used by one mod only (5+ registered keys, 90% the same mod),
        // the key is shown as that mod, marked as a guess.
        private static readonly Dictionary<string, string> PropertyFamilies = new Dictionary<string, string>();

        private static string CapitalPrefix(string key)
        {
            int n = 0;
            while (n < key.Length && char.IsUpper(key[n])) n++;
            if (n < key.Length && n > 2 && char.IsLower(key[n])) n--; // "APOwd": prefix "APO" would swallow the first letter of a word
            return n >= 2 && n <= 4 ? key.Substring(0, n) : string.Empty;
        }

        private static void BuildPropertyFamilies()
        {
            PropertyFamilies.Clear();
            var owners = new Dictionary<string, Dictionary<string, int>>();
            foreach (KeyValuePair<string, string> kv in KnownPropertyMods)
            {
                string prefix = CapitalPrefix(kv.Key);
                if (prefix.Length == 0) continue;
                if (!owners.TryGetValue(prefix, out Dictionary<string, int>? counts)) owners[prefix] = counts = new Dictionary<string, int>();
                counts[kv.Value] = counts.TryGetValue(kv.Value, out int c) ? c + 1 : 1;
            }
            foreach (KeyValuePair<string, Dictionary<string, int>> family in owners)
            {
                int total = 0, best = 0; string bestOwner = "";
                foreach (KeyValuePair<string, int> o in family.Value)
                {
                    total += o.Value;
                    if (o.Value > best && !o.Key.StartsWith("one of:", StringComparison.Ordinal) && !o.Key.StartsWith("used by", StringComparison.Ordinal)) { best = o.Value; bestOwner = o.Key; }
                }
                if (total >= 5 && best * 10 >= total * 9) PropertyFamilies[family.Key] = bestOwner;
            }
        }

        private static void LoadKnownMods()
        {
            if (knownModsLoaded) return;
            knownModsLoaded = true;
            try
            {
                string? pluginDir = System.IO.Path.GetDirectoryName(typeof(BadScoutWatcherPlugin).Assembly.Location);
                string[] candidates =
                {
                    System.IO.Path.Combine(Paths.ConfigPath, "BadScoutWatcher.KnownMods.txt"),
                    pluginDir == null ? string.Empty : System.IO.Path.Combine(pluginDir, "BadScoutWatcher.KnownMods.txt"),
                    pluginDir == null ? string.Empty : System.IO.Path.Combine(pluginDir, "KnownMods", "BadScoutWatcher.KnownMods.txt"),
                };
                // Every file that exists is loaded, the one in the config folder last, so its lines win over the ones shipped with the mod.
                bool loadedAny = false;
                var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int ci = candidates.Length - 1; ci >= 0; ci--)
                {
                    string path = candidates[ci];
                    if (path.Length == 0 || !System.IO.File.Exists(path) || !loadedPaths.Add(System.IO.Path.GetFullPath(path))) continue;
                    int rpcCount = 0, propCount = 0, guidCount = 0;
                    foreach (string raw in System.IO.File.ReadAllLines(path))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        bool isRpc = line.StartsWith("rpc:", StringComparison.OrdinalIgnoreCase);
                        bool isProp = line.StartsWith("prop:", StringComparison.OrdinalIgnoreCase);
                        bool isGuid = line.StartsWith("guid:", StringComparison.OrdinalIgnoreCase);
                        if (!isRpc && !isProp && !isGuid) continue;
                        string rest = line.Substring(line.IndexOf(':') + 1);
                        int eq = rest.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = rest.Substring(0, eq).Trim();
                        string mod = rest.Substring(eq + 1).Trim();
                        if (key.Length < 5 || mod.Length == 0 || mod == "?") continue;
                        if (isGuid) { KnownGuidMods[key] = mod; guidCount++; continue; }
                        if (mod.StartsWith("ambiguous (", StringComparison.OrdinalIgnoreCase)) mod = "one of: " + mod.Substring(11).TrimEnd(')');
                        else if (mod.Equals("ambiguous", StringComparison.OrdinalIgnoreCase)) mod = "used by several mods";
                        if (isRpc) { KnownRpcMods[key] = mod; rpcCount++; }
                        else { KnownPropertyMods[key] = mod; propCount++; }
                    }
                    loadedAny = true;
                    Instance?.Logger.LogInfo($"[ModScan] Known-mods registry loaded from {path}: {rpcCount} RPC name(s), {propCount} property key(s), {guidCount} plugin id(s), key families are built after the last file.");
                }
                if (loadedAny) BuildPropertyFamilies();
                if (!loadedAny) Instance?.Logger.LogInfo("[ModScan] No BadScoutWatcher.KnownMods.txt found (optional).");
            }
            catch (Exception ex)
            {
                Instance?.Logger.LogWarning($"[ModScan] could not read the known-mods registry: {ex.Message}");
            }
        }

        // Runs once, after every plugin has loaded: which RPC names are the game's, which belong to which installed mod.
        private static void BuildModMaps()
        {
            modMapsBuilt = true;
            LoadKnownMods();
            try
            {
                var pluginAssemblies = new HashSet<Assembly>();
                foreach (PluginInfo info in Chainloader.PluginInfos.Values)
                {
                    string label = info.Metadata.Name + " " + info.Metadata.Version;
                    LocalMods.Add(label);
                    string guidTail = info.Metadata.GUID.Contains(".") ? info.Metadata.GUID.Substring(info.Metadata.GUID.LastIndexOf('.') + 1) : info.Metadata.GUID;
                    foreach (string keyText in new[] { info.Metadata.Name, info.Metadata.GUID, guidTail })
                    {
                        string normalized = Normalize(keyText);
                        if (normalized.Length >= 4 && !LocalModKeys.ContainsKey(normalized)) LocalModKeys[normalized] = label;
                    }
                    if (info.Instance == null) continue;
                    Assembly assembly = info.Instance.GetType().Assembly;
                    pluginAssemblies.Add(assembly);
                    if (assembly == typeof(BadScoutWatcherPlugin).Assembly) continue;
                    foreach (string rpc in RpcNamesOf(assembly))
                        if (!ModRpcOwners.ContainsKey(rpc)) ModRpcOwners[rpc] = info.Metadata.Name + " " + info.Metadata.Version;
                }
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (pluginAssemblies.Contains(assembly)) continue;
                    string? name = assembly.GetName().Name;
                    if (name == null || name.StartsWith("System") || name.StartsWith("Unity") || name.StartsWith("mscorlib") || name.StartsWith("0Harmony") || name.StartsWith("BepInEx")) continue;
                    foreach (string rpc in RpcNamesOf(assembly)) VanillaRpcNames.Add(rpc);
                }
                LocalMods.Sort(StringComparer.OrdinalIgnoreCase);
                StartKeyScan();
                Instance?.Logger.LogInfo($"[ModScan] You have {LocalMods.Count} mod(s): {string.Join(", ", LocalMods.ToArray())}");
            }
            catch (Exception ex)
            {
                Instance?.Logger.LogWarning($"[ModScan] could not read the plugin list: {ex.Message}");
            }
        }

        private static ModSignals SignalsFor(int actorNum)
        {
            if (!ModSignalsByActor.TryGetValue(actorNum, out ModSignals? signals) || signals == null)
            {
                signals = new ModSignals();
                ModSignalsByActor[actorNum] = signals;
            }
            return signals;
        }

        // A player property such as "ImCritter.Mod" is set by a mod, so it is shown as a mod name: the exact installed mod when
        // it matches one of yours, otherwise the key with its ".Mod" tail removed. It is a guess from the name, not proof.
        // Photon player properties that known cheat / admin-console mods set on their owner (exact keys).
        private static readonly Dictionary<string, string> CheatModMarkers = new Dictionary<string, string>
        {
            { "CherryUser", "Cherry cheat user" },
            { "CherryOwner", "Cherry cheat owner" },
            { "AtlUser", "Atlas cheat user" },
            { "AtlOwner", "Atlas cheat owner" },
            { "pmx_ver", "PEAK-MX cheat user" },
            { "peak_admin_menu", "Peak Admin Menu user" },
            { "com.mister9982.cubex.nameColor.v1", "Cube X user" },
            { "AdvancedConsoleUser", "PeakConsole user (admin console)" },
        };
        internal static readonly Dictionary<int, string> CheatModUsers = new Dictionary<int, string>();
        private static readonly HashSet<string> CheatModReported = new HashSet<string>();
        public static ConfigEntry<bool>? ConfigReportCheatMods;

        // Once per player and marker: a log line and a notice banner. Information only: no threat points, no kick.
        private static void ReportCheatMod(Photon.Realtime.Player player, string key, string label)
        {
            if (ConfigReportCheatMods != null && !ConfigReportCheatMods.Value) return;
            if (!CheatModReported.Add(player.ActorNumber + "|" + key)) return;
            string who = Players.TryGetValue(player.ActorNumber, out PlayerData? p) && p != null ? p.PlayerName : "actor " + player.ActorNumber;
            LobbyLogger.Record("CHEATMOD", $"{who} (actor {player.ActorNumber}) | {label} | marker property '{key}'");
            if (key != "AdvancedConsoleUser") CheatModUsers[player.ActorNumber] = label;
            Instance?.Logger.LogWarning($"[ModScan] {who} (actor {player.ActorNumber}): {label} (marker '{key}')");
            ShowNoticeBanner($"{who} · {label}");
        }

        // The host's PEAKLib.Core plugin list contains the id of a known cheat / admin-console mod. Information only: a log line and a
        // notice banner, once per id. Nobody is added to CheatModUsers, so this never starts an automatic kick.
        private static void ReportHostCheatPlugin(Photon.Realtime.Player host, string guid, string modName)
        {
            if (ConfigReportCheatMods != null && !ConfigReportCheatMods.Value) return;
            if (!CheatModReported.Add(host.ActorNumber + "|plugin:" + guid)) return;
            string who = Players.TryGetValue(host.ActorNumber, out PlayerData? p) && p != null ? p.PlayerName : "actor " + host.ActorNumber;
            LobbyLogger.Record("CHEATMOD", $"{who} (actor {host.ActorNumber}) | {modName} is in the host's plugin list | plugin id '{guid}'");
            Instance?.Logger.LogWarning($"[ModScan] {who} (actor {host.ActorNumber}): {modName} is in the host's plugin list (plugin id '{guid}')");
            ShowNoticeBanner($"{who} · {modName} (host plugin list)");
        }

        private static string ModNameFromProperty(string key)
        {
            if (CheatModMarkers.TryGetValue(key, out string? cheatLabel)) return cheatLabel;
            if (KnownPropertyMods.TryGetValue(key, out string? knownMod)) return knownMod;
            string capitalPrefix = CapitalPrefix(key);
            if (capitalPrefix.Length > 0 && PropertyFamilies.TryGetValue(capitalPrefix, out string? familyMod)) return familyMod + " (guess)";
            string normalized = Normalize(key);
            foreach (KeyValuePair<string, string> known in LocalModKeys)
                if (normalized.Contains(known.Key) || (normalized.Length >= 5 && known.Key.Contains(normalized))) return known.Value;
            string name = key.Trim();
            foreach (string tail in new[] { ".Mod", "_Mod", "-Mod", " Mod" })
                if (name.Length > tail.Length + 1 && name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) { name = name.Substring(0, name.Length - tail.Length); break; }
            return name.Length > 40 ? name.Substring(0, 40) : name;
        }

        private static void NoteModSignal(int actorNum, string? mod, string? unknown)
        {
            ModSignals signals = SignalsFor(actorNum);
            bool changed = false;
            if (mod != null) changed = signals.Mods.Add(mod);
            else if (unknown != null && signals.Unknown.Count < MaxUnknownSignals) changed = signals.Unknown.Add(unknown);
            if (!changed) return;
            string who = Players.TryGetValue(actorNum, out PlayerData? p) && p != null ? p.PlayerName : "actor " + actorNum;
            LobbyLogger.Record("MODS", $"{who} (actor {actorNum}) | {DescribeMods(actorNum, 400)}");
        }

        // From the RPC hook: one network RPC from another player.
        internal static void OnModRpc(Photon.Realtime.Player? sender, ExitGames.Client.Photon.Hashtable? data)
        {
            if (!ModScanOn || !modMapsBuilt || sender == null || sender.IsLocal || data == null || sender.ActorNumber <= 0) return;
            try
            {
                string? name = null;
                if (data.ContainsKey((byte)3)) name = data[(byte)3] as string;
                else if (data.ContainsKey((byte)5) && data[(byte)5] is byte index)
                {
                    object? settings = typeof(PhotonNetwork).GetProperty("PhotonServerSettings", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                    object? list = settings?.GetType().GetField("RpcList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(settings);
                    if (list is IList rpcList && index < rpcList.Count) name = rpcList[index] as string;
                }
                if (string.IsNullOrEmpty(name) || VanillaRpcNames.Contains(name!)) return;
                if (name == "ReceivePluginsFromHostRPC") ReadHostPluginList(sender, data);
                if (ModRpcOwners.TryGetValue(name!, out string? mod)) NoteModSignal(sender.ActorNumber, mod, null);
                else if (KnownRpcMods.TryGetValue(name!, out string? known)) NoteModSignal(sender.ActorNumber, known, null);
                else NoteModSignal(sender.ActorNumber, null, "rpc " + name);
            }
            catch { }
        }

        // True when this RPC is neither the game's nor from an installed mod (the "unidentified signals"). Used by the optional
        // BlockUnidentifiedRpcs setting; false whenever the maps are not built yet or the name cannot be read.
        internal static bool IsUnidentifiedRpc(ExitGames.Client.Photon.Hashtable? data, out string name)
        {
            name = string.Empty;
            if (!ModScanOn || !modMapsBuilt || data == null) return false;
            try
            {
                string? found = null;
                if (data.ContainsKey((byte)3)) found = data[(byte)3] as string;
                else if (data.ContainsKey((byte)5) && data[(byte)5] is byte index)
                {
                    object? settings = typeof(PhotonNetwork).GetProperty("PhotonServerSettings", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                    object? list = settings?.GetType().GetField("RpcList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(settings);
                    if (list is IList rpcList && index < rpcList.Count) found = rpcList[index] as string;
                }
                if (string.IsNullOrEmpty(found)) return false;
                name = found!;
                return !VanillaRpcNames.Contains(name) && !ModRpcOwners.ContainsKey(name);
            }
            catch { return false; }
        }

        // Every poll: builds the maps once, then reads player properties.
        internal static void ModScanTick()
        {
            if (!ModScanOn) return;
            if (!modMapsBuilt)
            {
                if (Time.realtimeSinceStartup < 15f) return;
                BuildModMaps();
            }
            if (learnedReady) MergeLearnedKeys();
            try
            {
                if (!PhotonNetwork.InRoom) return;
                PublishMyMods();
                foreach (Photon.Realtime.Player player in PhotonNetwork.PlayerList)
                {
                    if (player == null || player.CustomProperties == null || player.IsLocal) continue;
                    foreach (DictionaryEntry entry in player.CustomProperties)
                    {
                        if (!(entry.Key is string key)) continue;
                        if (key == ShareKey)
                        {
                            if (!player.IsLocal && entry.Value is string payload) ReadSharedMods(player.ActorNumber, payload);
                            continue;
                        }
                        if (VanillaPlayerProperties.Contains(key)) continue;
                        if (CheatModMarkers.TryGetValue(key, out string? cheatLabel)) ReportCheatMod(player, key, cheatLabel);
                        NoteModSignal(player.ActorNumber, ModNameFromProperty(key), null);
                    }
                }
            }
            catch { }
        }

        // Handshake, sending side: "1;<count>;<name|name|...>" in one player property, cut to fit.
        private static void PublishMyMods()
        {
            if (ConfigShareMods == null || !ConfigShareMods.Value || LocalMods.Count == 0) return;
            if (Time.realtimeSinceStartup < nextPublishAt) return;
            nextPublishAt = Time.realtimeSinceStartup + 10f;
            var parts = new List<string>();
            int length = 0;
            foreach (string mod in LocalMods)
            {
                string clean = mod.Replace("|", "/").Replace(";", ",");
                if (length + clean.Length + 1 > MaxSharedChars) break;
                parts.Add(clean);
                length += clean.Length + 1;
            }
            string payload = "1;" + LocalMods.Count + ";" + string.Join("|", parts.ToArray());
            Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
            if (local == null) return;
            bool alreadySet = local.CustomProperties != null && local.CustomProperties.ContainsKey(ShareKey) &&
                              local.CustomProperties[ShareKey] as string == payload;
            if (alreadySet && payload == lastPublished) return;
            lastPublished = payload;
            local.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { ShareKey, payload } });
        }

        // PEAKLib.Core makes the host announce every BepInEx plugin it has (their GUIDs) to the lobby. Read only, nothing is sent.
        // Only the real host's announcement counts, and it never replaces a list the player shared through BadScoutWatcher.
        private static bool hostListShapeLogged;

        private static void ReadHostPluginList(Photon.Realtime.Player sender, ExitGames.Client.Photon.Hashtable data)
        {
            try
            {
                Photon.Realtime.Player? master = PhotonNetwork.MasterClient;
                if (master == null || master.ActorNumber != sender.ActorNumber) return;
                if (SharedByActor.TryGetValue(sender.ActorNumber, out SharedList? existing) && existing != null && !existing.FromHost) return;
                // PEAKLib.Core passes its string[] of plugin ids straight to PhotonView.RPC, so the message can carry the ids as separate
                // string parameters (args[0] is one id) or, in another build, as one array parameter (args[0] is the array). Accept both.
                IEnumerable? guids = null;
                string shape = "no parameters";
                if (data.ContainsKey((byte)4) && data[(byte)4] is object[] args && args.Length > 0)
                {
                    shape = args.Length + " parameter(s), first is " + (args[0]?.GetType().Name ?? "null");
                    if (args[0] is string) guids = args;
                    else if (args[0] is IEnumerable inner) guids = inner;
                }
                if (guids == null)
                {
                    if (!hostListShapeLogged)
                    {
                        hostListShapeLogged = true;
                        LobbyLogger.Record("MODS", "the host's plugin list message (PEAKLib.Core) could not be read: " + shape);
                    }
                    return;
                }

                var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, PluginInfo> info in Chainloader.PluginInfos)
                    known[info.Value.Metadata.GUID] = info.Value.Metadata.Name;

                var list = new SharedList { FromHost = true };
                var cheatPlugins = new List<KeyValuePair<string, string>>();
                foreach (object? item in guids)
                {
                    string guid = (item as string ?? string.Empty).Trim();
                    if (guid.Length == 0 || list.Names.Count >= 200) continue;
                    // A mod installed here is named by BepInEx; otherwise by the registry; otherwise the plugin id is shown as it is.
                    string label = known.TryGetValue(guid, out string? pluginName) ? pluginName
                        : KnownGuidMods.TryGetValue(guid, out string? registryName) ? registryName
                        : CheatModGuids.TryGetValue(guid, out string? cheatName) ? cheatName
                        : guid;
                    list.Names.Add(label.Length > 60 ? label.Substring(0, 60) : label);
                    if (CheatModGuids.TryGetValue(guid, out string? cheatPlugin)) cheatPlugins.Add(new KeyValuePair<string, string>(guid, cheatPlugin));
                }
                list.Total = list.Names.Count;
                if (list.Total == 0) return;
                foreach (KeyValuePair<string, string> cheat in cheatPlugins) ReportHostCheatPlugin(sender, cheat.Key, cheat.Value);
                bool changed = existing == null || existing.Total != list.Total || string.Join("|", existing.Names.ToArray()) != string.Join("|", list.Names.ToArray());
                SharedByActor[sender.ActorNumber] = list;
                if (!changed) return;
                string who = Players.TryGetValue(sender.ActorNumber, out PlayerData? p) && p != null ? p.PlayerName : "actor " + sender.ActorNumber;
                LobbyLogger.Record("MODS", $"{who} (actor {sender.ActorNumber}) | host plugin list (PEAKLib.Core): {list.Total} plugin(s) | {string.Join(", ", list.Names.ToArray())}");
            }
            catch { }
        }

        // Handshake, receiving side.
        private static void ReadSharedMods(int actorNum, string payload)
        {
            string[] fields = payload.Split(new[] { ';' }, 3);
            if (fields.Length < 3 || fields[0] != "1" || !int.TryParse(fields[1], out int total)) return;
            var list = new SharedList { Total = Math.Max(0, Math.Min(total, 500)) };
            foreach (string name in fields[2].Split('|'))
            {
                string trimmed = name.Trim();
                if (trimmed.Length > 0 && list.Names.Count < 200) list.Names.Add(trimmed.Length > 60 ? trimmed.Substring(0, 60) : trimmed);
            }
            bool changed = !SharedByActor.TryGetValue(actorNum, out SharedList? old) || old == null || old.Total != list.Total ||
                           string.Join("|", old.Names.ToArray()) != string.Join("|", list.Names.ToArray());
            SharedByActor[actorNum] = list;
            if (!changed) return;
            string who = Players.TryGetValue(actorNum, out PlayerData? p) && p != null ? p.PlayerName : "actor " + actorNum;
            LobbyLogger.Record("MODS", $"{who} (actor {actorNum}) | shared list: {list.Total} mod(s) | {string.Join(", ", list.Names.ToArray())}");
        }

        private sealed class ModView
        {
            public bool IsLocal;
            public bool Shared;          // exact list declared by the player's own BadScoutWatcher (or the host's PEAKLib.Core list)
            public bool FromHost;        // ... when it came from the host's PEAKLib.Core announcement
            public int SharedTotal;
            public List<string> Mods = new List<string>();
            public List<string> Unidentified = new List<string>();
            public List<string> NotDeclared = new List<string>(); // seen sending data, but missing from their shared list
            public int Count => Shared ? Math.Max(SharedTotal, Mods.Count) : Mods.Count + Unidentified.Count;
        }

        // Every mod this mod knows about, for the search in the mod blacklist box: your own mods, the registry (KnownMods file and
        // built-in cheat mods) and the mods seen on the players in the lobby. Cached for a frame.
        // One entry per mod: its spellings ("Cube X", "Cube-X", "CubeX" are one mod) in one list. A shared signal ("one of: A / B")
        // is split into its mods, and placeholders such as "used by several mods" are left out.
        private static List<List<string>> knownGroupsCache = new List<List<string>>();
        private static int knownGroupsFrame = -1;

        private static string ModNameKey(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in name) if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }

        internal static List<List<string>> KnownModGroups()
        {
            if (knownGroupsFrame == Time.frameCount) return knownGroupsCache;
            knownGroupsFrame = Time.frameCount;
            var byKey = new Dictionary<string, List<string>>();
            var order = new List<string>();
            void AddName(string? name)
            {
                string clean = (name ?? string.Empty).Trim();
                if (clean.Length == 0) return;
                List<string>? members = GroupMembers(clean);
                if (members != null) { foreach (string member in members) AddName(member); return; }
                if (clean.Equals("used by several mods", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("ambiguous", StringComparison.OrdinalIgnoreCase)) return;
                string key = ModNameKey(clean);
                if (key.Length == 0) return;
                if (!byKey.TryGetValue(key, out List<string>? spellings)) { spellings = new List<string>(); byKey[key] = spellings; order.Add(key); }
                if (!spellings.Contains(clean, StringComparer.Ordinal)) spellings.Add(clean);
            }
            foreach (string mod in LocalMods) AddName(mod);
            foreach (string mod in KnownRpcMods.Values) AddName(mod);
            foreach (string mod in KnownPropertyMods.Values) AddName(mod);
            foreach (string mod in KnownGuidMods.Values) AddName(mod);
            foreach (string mod in CheatModGuids.Values) AddName(mod);
            foreach (int actor in Players.Keys)
            {
                ModView view = GetModView(actor);
                foreach (string mod in view.Mods) AddName(mod);
                foreach (string mod in view.NotDeclared) AddName(mod);
            }
            knownGroupsCache = order.Select(k => byKey[k]).OrderBy(g => g[0], StringComparer.OrdinalIgnoreCase).ToList();
            return knownGroupsCache;
        }

        private static bool IsLocalActor(int actorNum)
        {
            Photon.Realtime.Player? local = PhotonNetwork.LocalPlayer;
            return local != null && local.ActorNumber == actorNum;
        }

        private static ModView GetModView(int actorNum)
        {
            var view = new ModView { IsLocal = IsLocalActor(actorNum) };
            if (view.IsLocal)
            {
                view.Mods.AddRange(LocalMods);
                return view;
            }
            ModSignals signals = SignalsFor(actorNum);
            if (SharedByActor.TryGetValue(actorNum, out SharedList? shared) && shared != null)
            {
                view.Shared = true;
                view.FromHost = shared.FromHost;
                view.SharedTotal = shared.Total;
                view.Mods.AddRange(shared.Names.OrderBy(m => m));
                if (shared.FromHost)
                {
                    // Plugin names from a host list are not registry names, so they are not compared with the signals.
                    view.Unidentified.AddRange(signals.Unknown.OrderBy(m => m));
                    return view;
                }
                // A mod seen sending data whose name is not in the declared list.
                foreach (string seen in signals.Mods)
                {
                    string seenName = seen.IndexOf(' ') > 0 ? seen.Substring(0, seen.LastIndexOf(' ')) : seen;
                    if (!shared.Names.Any(n => n.StartsWith(seenName, StringComparison.OrdinalIgnoreCase))) view.NotDeclared.Add(seen);
                }
                view.NotDeclared.Sort();
                view.Unidentified.AddRange(signals.Unknown.OrderBy(m => m));
                return view;
            }
            view.Mods.AddRange(signals.Mods.OrderBy(m => m));
            view.Unidentified.AddRange(signals.Unknown.OrderBy(m => m));
            return view;
        }

        internal static string DescribeMods(int actorNum, int maxLength)
        {
            ModView view = GetModView(actorNum);
            string text;
            if (view.IsLocal)
                text = LocalMods.Count == 0 ? "Mods: (not read yet)" : $"Mods: {LocalMods.Count} installed | {string.Join(", ", LocalMods.ToArray())}";
            else if (view.Shared)
                text = $"Mods: {view.Count} shared | {string.Join(", ", view.Mods.ToArray())}" +
                       (view.NotDeclared.Count > 0 ? $" | NOT in their list: {string.Join(", ", view.NotDeclared.ToArray())}" : "");
            else if (view.Mods.Count == 0 && view.Unidentified.Count == 0) text = "Mods: none seen";
            else
            {
                var parts = new List<string>();
                if (view.Mods.Count > 0) parts.Add($"{view.Mods.Count} identified ({string.Join(", ", view.Mods.ToArray())})");
                if (view.Unidentified.Count > 0) parts.Add($"{view.Unidentified.Count} unidentified signal(s) ({string.Join(", ", view.Unidentified.ToArray())})");
                text = "Mods: " + string.Join(" + ", parts.ToArray());
            }
            return text.Length > maxLength ? text.Substring(0, maxLength - 3) + "..." : text;
        }

        private static GUIStyle? modButtonStyle;
        private static GUIStyle? modButtonOpenStyle;
        private const int ModButtonHeight = 22;

        // A fully rounded (pill) background: the caps are half circles, edges are smoothed over one pixel.
        private static Texture2D MakePillTexture(int width, int height, Color color)
        {
            // HideAndDontSave: the game's scene loads clean up unused assets, which destroyed these textures and left the button invisible.
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            float radius = height / 2f;
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float cx = Mathf.Clamp(px, radius, width - radius);
                    float dist = Mathf.Sqrt((px - cx) * (px - cx) + (py - radius) * (py - radius));
                    float coverage = Mathf.Clamp01(radius - dist + 0.5f);
                    pixels[y * width + x] = new Color(color.r, color.g, color.b, color.a * coverage);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        // Puts fresh textures into an existing style (keeps its size and scaling). Used when the old ones were destroyed.
        private static void FillModButtonTextures(GUIStyle style, Color normal, Color hover)
        {
            int radius = ModButtonHeight / 2;
            Texture2D normalTexture = MakePillTexture(radius * 2 + 4, ModButtonHeight, normal);
            Texture2D hoverTexture = MakePillTexture(radius * 2 + 4, ModButtonHeight, hover);
            style.normal.background = normalTexture;
            style.hover.background = hoverTexture;
            style.active.background = hoverTexture;
            style.focused.background = normalTexture;
            style.onNormal.background = normalTexture;
            style.onHover.background = hoverTexture;
            style.onActive.background = hoverTexture;
            style.onFocused.background = normalTexture;
        }

        private static GUIStyle BuildModButtonStyle(Color normal, Color hover, Color text)
        {
            int radius = ModButtonHeight / 2;
            Texture2D normalTexture = MakePillTexture(radius * 2 + 4, ModButtonHeight, normal);
            Texture2D hoverTexture = MakePillTexture(radius * 2 + 4, ModButtonHeight, hover);
            var style = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false,
                border = new RectOffset(radius, radius, radius, radius),
                padding = new RectOffset(8, 8, 0, 0),
                margin = new RectOffset(3, 3, 3, 3),
                fixedHeight = ModButtonHeight
            };
            style.normal.background = normalTexture;
            style.hover.background = hoverTexture;
            style.active.background = hoverTexture;
            style.focused.background = normalTexture;
            style.onNormal.background = normalTexture;
            style.onHover.background = hoverTexture;
            style.onActive.background = hoverTexture;
            style.onFocused.background = normalTexture;
            style.normal.textColor = text; style.hover.textColor = text; style.active.textColor = text; style.focused.textColor = text;
            style.onNormal.textColor = text; style.onHover.textColor = text; style.onActive.textColor = text; style.onFocused.textColor = text;
            return style;
        }

        // Small button next to a player's name. Returns true when it was clicked.
        internal static bool DrawModButton(PlayerData p)
        {
            if (!ModScanOn) return false;
            if (modButtonStyle == null)
            {
                modButtonStyle = BuildModButtonStyle(new Color(1f, 1f, 1f, 0.12f), new Color(1f, 1f, 1f, 0.22f), Color.white);
                modButtonOpenStyle = BuildModButtonStyle(MenuAccent, new Color(MenuAccent.r, MenuAccent.g, MenuAccent.b, 0.85f), new Color(0.03f, 0.07f, 0.09f, 1f));
            }
            // The style object survives a scene change but its textures can be destroyed (a Unity "null" the GUIStyle cannot show):
            // the button then draws nothing yet still receives clicks. Refill them in place.
            if (modButtonStyle!.normal.background == null) FillModButtonTextures(modButtonStyle, new Color(1f, 1f, 1f, 0.12f), new Color(1f, 1f, 1f, 0.22f));
            if (modButtonOpenStyle!.normal.background == null) FillModButtonTextures(modButtonOpenStyle, MenuAccent, new Color(MenuAccent.r, MenuAccent.g, MenuAccent.b, 0.85f));
            ModView view = GetModView(p.ActorNumber);
            string label = view.IsLocal && view.Mods.Count == 0 ? Tr("Mods") : Tr("Mods") + " " + view.Count;
            bool open = modPageActor == p.ActorNumber;
            GUIStyle buttonStyle = open ? modButtonOpenStyle! : modButtonStyle!;
            float buttonWidth = Mathf.Max(68f, buttonStyle.CalcSize(new GUIContent(label)).x + 6f);
            // The layout puts the button at the top of the row; it is drawn a few pixels higher so its text lines up with the player's name and logo.
            Rect buttonRect = GUILayoutUtility.GetRect(buttonWidth, Sz(ModButtonHeight), buttonStyle, GUILayout.Width(buttonWidth), GUILayout.Height(Sz(ModButtonHeight)), GUILayout.ExpandHeight(false));
            buttonRect.y -= Sz(0.5f);
            return GUI.Button(buttonRect, label, buttonStyle);
        }

        internal static void ToggleModPage(PlayerData p)
        {
            modPageActor = modPageActor == p.ActorNumber ? -1 : p.ActorNumber;
            modPageScroll = Vector2.zero;
        }

        private static int modPageActor = -1;
        private static bool modPagePlaced;
        private static Vector2 modPageScroll;
        private Rect modPageRect = new Rect(0f, 0f, 330f, 270f);

        // Small window beside the menu listing one player's mods.
        private void DrawModPage()
        {
            if (modPageActor < 0) return;
            if (!ModScanOn || !Players.ContainsKey(modPageActor)) { modPageActor = -1; return; }
            if (!modPagePlaced)
            {
                modPagePlaced = true;
                modPageRect.x = windowRect.xMax + 8f;
                modPageRect.y = windowRect.y + 60f;
            }
            modPageRect.width = Mathf.Min(modPageRect.width, Mathf.Max(240f, Screen.width - 20f));
            modPageRect.height = Mathf.Min(modPageRect.height, Mathf.Max(160f, Screen.height - 20f));
            modPageRect.x = Mathf.Clamp(modPageRect.x, 0f, Mathf.Max(0f, Screen.width - modPageRect.width));
            modPageRect.y = Mathf.Clamp(modPageRect.y, 0f, Mathf.Max(0f, Screen.height - modPageRect.height));
            modPageRect = GUI.Window(8891, modPageRect, DrawModPageContent, GUIContent.none, windowStyle ?? GUI.skin.window);
            GUI.BringWindowToFront(8891);
        }

        // ---- Shared signals: one trigger for every mod that uses it ------------------------------------------------

        private const string GroupPrefix = "one of: ";

        /// <summary>The mods behind a shared signal ("one of: A / B"), or null when the text is a single mod.</summary>
        internal static List<string>? GroupMembers(string mod)
        {
            if (!mod.StartsWith(GroupPrefix, StringComparison.Ordinal)) return null;
            string rest = mod.Substring(GroupPrefix.Length);
            if (rest.EndsWith(" ...", StringComparison.Ordinal)) rest = rest.Substring(0, rest.Length - 4);
            var members = new List<string>();
            foreach (string part in rest.Split(new[] { " / " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = part.Trim();
                if (name.Length > 0) members.Add(name);
            }
            return members.Count > 0 ? members : null;
        }

        // "PeakStats" -> "PkSt", "PeakStatsEx" -> "PkStEx", "Console_Unlocker" -> "CoUn". letters = how many letters of each word to keep.
        private static string ShortName(string name, int letters)
        {
            var sb = new System.Text.StringBuilder();
            var word = new System.Text.StringBuilder();
            void Flush()
            {
                if (word.Length == 0) return;
                string w = word.ToString();
                word.Clear();
                if (w.Equals("peak", StringComparison.OrdinalIgnoreCase)) { sb.Append("Pk"); return; }
                bool digits = char.IsDigit(w[0]);
                string part = digits || w.Length <= letters ? w : w.Substring(0, letters);
                sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1).ToLowerInvariant());
            }
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (!char.IsLetterOrDigit(c)) { Flush(); continue; }
                bool humps = i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1]);
                bool letterDigit = i > 0 && char.IsDigit(c) != char.IsDigit(name[i - 1]);
                if (humps || letterDigit) Flush();
                word.Append(c);
            }
            Flush();
            return sb.Length > 0 ? sb.ToString() : name;
        }

        /// <summary>Short text for a shared signal: "PkSt/PkStEx". Longer pieces are used only when two mods would get the same short name.</summary>
        internal static string ShortModLabel(string mod)
        {
            List<string>? members = GroupMembers(mod);
            return members == null ? mod : string.Join("/", ShortModParts(members));
        }

        /// <summary>One short name per mod, in the same order. Longer pieces are used only when two mods would get the same short name.</summary>
        internal static List<string> ShortModParts(List<string> members)
        {
            for (int letters = 2; letters <= 4; letters++)
            {
                var shorts = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool clash = false;
                foreach (string member in members)
                {
                    string s = ShortName(member, letters);
                    if (!seen.Add(s)) clash = true;
                    shorts.Add(s);
                }
                if (!clash) return shorts;
            }
            return new List<string>(members);
        }

        // One mod in the list, with a button to blacklist it (or take it off the blacklist).
        // A signal shared by several mods is one row: the short name, the full names under it, and one button for all of them.
        private static float modPageWidth = 400f; // set each frame by DrawModPageContent (DrawModRow is static)
        private static readonly HashSet<string> ExpandedModRows = new HashSet<string>(StringComparer.Ordinal);

        private static void DrawModRow(string mod, bool isLocal)
        {
            List<string>? members = GroupMembers(mod);
            Rect hoverRect = default;
            string? hoverText = null;
            GUILayout.BeginHorizontal();
            if (members != null && members.Count > 1)
            {
                // Each short name is its own piece; pointing at one shows that mod's full name in its place, and only that one.
                List<string> shorts = ShortModParts(members);
                // Only as many short names as fit on the row; the rest are behind a "+N" button that opens the full list.
                float budget = modPageWidth - Sz(70f) - Sz(120f);
                int fit = 0;
                float used = 0f;
                for (; fit < shorts.Count; fit++)
                {
                    used += MenuLabel.CalcSize(new GUIContent(shorts[fit])).x + 12f;
                    if (used > budget && fit > 0) break;
                }
                bool expanded = ExpandedModRows.Contains(mod);
                GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true));
                GUILayout.Label("•  ", MenuLabel, GUILayout.ExpandWidth(false));
                for (int i = 0; i < fit; i++)
                {
                    if (i > 0) GUILayout.Label("/", MenuLabel, GUILayout.ExpandWidth(false));
                    Rect piece = GUILayoutUtility.GetRect(new GUIContent(shorts[i]), MenuLabel, GUILayout.ExpandWidth(false));
                    bool hovered = piece.Contains(Event.current.mousePosition);
                    if (Event.current.type != EventType.Repaint) continue;
                    if (hovered) { hoverRect = piece; hoverText = members[i]; }
                    else MenuLabel.Draw(piece, shorts[i], false, false, false, false);
                }
                if (fit < members.Count || expanded)
                {
                    string toggle = expanded ? "Hide" : "+" + (members.Count - fit) + " more";
                    if (GUILayout.Button(toggle, flatButtonStyle ?? GUI.skin.button, GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(18f))))
                    {
                        if (!ExpandedModRows.Add(mod)) ExpandedModRows.Remove(mod);
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label("•  " + (members != null ? members[0] : mod), MenuLabel, GUILayout.ExpandWidth(true));
            if (!isLocal && GUILayout.Button(IsModBlacklisted(mod) ? Tr("Unblacklist") : Tr("Blacklist"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(70f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(18f))))
                ToggleModBlacklist(mod);
            GUILayout.EndHorizontal();

            // Expanded: every mod that uses this signal, one per line, with its full name.
            if (members != null && members.Count > 1 && ExpandedModRows.Contains(mod))
                foreach (string full in members) GUILayout.Label("        -  " + full, MenuLabel);

            if (hoverText != null && Event.current.type == EventType.Repaint)
            {
                // Drawn last so it sits on top of what is next to it, on a solid background.
                Vector2 size = MenuLabel.CalcSize(new GUIContent(hoverText));
                var full = new Rect(hoverRect.x, hoverRect.y, Mathf.Max(hoverRect.width, size.x + 4f), hoverRect.height);
                Color previous = GUI.color;
                GUI.color = new Color(0.10f, 0.12f, 0.17f, 1f);
                GUI.DrawTexture(full, Texture2D.whiteTexture);
                GUI.color = previous;
                MenuLabel.Draw(full, hoverText, false, false, false, false);
            }
        }

        private void DrawModPageContent(int windowId)
        {
            if (!Players.TryGetValue(modPageActor, out PlayerData? p) || p == null) { modPageActor = -1; return; }
            ModView view = GetModView(modPageActor);
            modPageWidth = modPageRect.width;

            Color previous = GUI.color;
            DrawMenuLine(new Rect(8f, 0f, Mathf.Max(1f, modPageRect.width - 16f), 3f));
            GUI.color = previous;

            GUILayout.BeginHorizontal();
            if (modTitleStyle == null)
            {
                modTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, richText = true };
                modTitleStyle.normal.textColor = Color.white;
            }
            GUILayout.Label(Tr("Mods") + "  ·  " + (StreamerOn ? StreamerLabel(p) : RichClip(p.RawName, 24)), modTitleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", flatButtonStyle ?? GUI.skin.button, GUILayout.Width(Sz(26f)), GUILayout.MinHeight(Sz(22f)))) modPageActor = -1;
            GUILayout.EndHorizontal();

            string summary;
            if (view.IsLocal) summary = Tr("{0} installed (exact list from BepInEx)", view.Mods.Count);
            else if (view.FromHost) summary = Tr("{0} plugin(s), the host's exact list (sent by PEAKLib.Core)", view.Count);
            else if (view.Shared) summary = Tr("{0} mod(s), shared by their BadScoutWatcher", view.Count);
            else summary = Tr("{0} identified, {1} unidentified signal(s)", view.Mods.Count, view.Unidentified.Count);
            GUILayout.Label(summary, MenuLabel);

            modPageScroll = GUILayout.BeginScrollView(modPageScroll, GUILayout.ExpandHeight(true));
            if (view.Mods.Count + view.Unidentified.Count + view.NotDeclared.Count == 0)
                GUILayout.Label(view.IsLocal ? Tr("The plugin list has not been read yet.") : Tr("No mod signals seen from this player yet."), MenuLabel);
            foreach (string mod in view.Mods) DrawModRow(mod, view.IsLocal);
            if (view.Shared && view.SharedTotal > view.Mods.Count)
                GUILayout.Label(Tr("+ {0} more (their list was too long to share in full)", view.SharedTotal - view.Mods.Count), MenuLabel);
            if (view.NotDeclared.Count > 0)
            {
                GUILayout.Space(4);
                GUILayout.Label(Tr("Not in their shared list (but seen sending data)"), MenuLabel);
                foreach (string mod in view.NotDeclared) DrawModRow(mod, view.IsLocal);
            }
            if (view.Unidentified.Count > 0)
            {
                GUILayout.Space(4);
                GUILayout.Label(Tr("Unidentified signals"), MenuLabel);
                foreach (string signal in view.Unidentified) GUILayout.Label("•  " + signal, MenuLabel);
            }
            GUILayout.EndScrollView();

            if (!view.IsLocal)
            {
                if (modLineStyle == null)
                {
                    modLineStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true, richText = false };
                    modLineStyle.normal.textColor = new Color(0.72f, 0.72f, 0.8f);
                }
                GUILayout.Label(view.Shared
                    ? Tr("A shared list is what the player's own mod reports. It can be edited, so treat it as a declaration.")
                    : Tr("Only mods that send network data can be seen. Ask the player to run BadScoutWatcher for an exact list."), modLineStyle);
            }
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 30f));
        }
    }
}
