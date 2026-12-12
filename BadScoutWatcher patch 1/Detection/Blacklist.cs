using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Player blacklist and mod blacklist.
    //  - A blacklisted player (matched by their account id) is kicked as soon as they are in a lobby you host.
    //  - A player who has a blacklisted mod is kicked the same way, but is NOT added to the player blacklist: once they
    //    remove the mod they can join again.
    // Only the room host can remove a player. As a client you only get a warning banner.
    // Both lists are saved (player names with their ids, and mod names) in BepInEx/config/BadScoutWatcher.blacklist.txt.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigBlacklistEnabled;
        public static ConfigEntry<bool>? ConfigBlacklistPlayersEnabled;
        public static ConfigEntry<bool>? ConfigBlacklistModsEnabled;

        internal sealed class BlockedPlayer
        {
            public string Id = string.Empty;
            public string Name = string.Empty;
            public string Added = string.Empty;
        }

        internal static readonly List<BlockedPlayer> BlockedPlayers = new List<BlockedPlayer>();
        internal static readonly List<string> BlockedMods = new List<string>();

        // Players met in this game session (this and earlier lobbies), newest first, for the "Recent players" list. Kept in memory only:
        // the ids of everyone you meet are never written to a file; only the players you blacklist are saved.
        internal sealed class RecentPlayer
        {
            public string Id = string.Empty;
            public string Name = string.Empty;
            public float LastSeen;
        }
        private const int RecentPlayersMax = 50;
        private static readonly List<RecentPlayer> RecentPlayers = new List<RecentPlayer>();

        private static void RememberRecentPlayers()
        {
            foreach (Photon.Realtime.Player net in PhotonNetwork.PlayerList)
            {
                if (net == null || net.IsLocal || !UsableId(net.UserId)) continue;
                string name = !string.IsNullOrEmpty(net.NickName) ? CleanName(net.NickName) : string.Empty;
                RecentPlayer? entry = RecentPlayers.Find(r => r.Id == net.UserId);
                if (entry == null)
                {
                    entry = new RecentPlayer { Id = net.UserId };
                    RecentPlayers.Add(entry);
                }
                if (name.Length > 0) entry.Name = name;
                entry.LastSeen = Time.time;
            }
            if (RecentPlayers.Count > RecentPlayersMax)
            {
                RecentPlayers.Sort((a, b) => b.LastSeen.CompareTo(a.LastSeen));
                RecentPlayers.RemoveRange(RecentPlayersMax, RecentPlayers.Count - RecentPlayersMax);
            }
        }

        private static readonly HashSet<int> blacklistWarned = new HashSet<int>();
        private static readonly Dictionary<int, float> blacklistKickedAt = new Dictionary<int, float>();

        private static string BlacklistPath => Path.Combine(Paths.ConfigPath, "BadScoutWatcher.blacklist.txt");

        private void BindBlacklistConfig()
        {
            ConfigBlacklistEnabled = Config.Bind("Blacklist", "Enabled", true,
                "Old setting, no longer used (see PlayersEnabled and ModsEnabled). If it was off, both are switched off once and this goes back to true.");
            ConfigBlacklistPlayersEnabled = Config.Bind("Blacklist", "PlayersEnabled", true,
                "Kick players on the player blacklist (matched by account id) when you host. Turn off to keep the list but not use it.");
            ConfigBlacklistModsEnabled = Config.Bind("Blacklist", "ModsEnabled", true,
                "Kick players who have a blacklisted mod when you host. Turn off to keep the list but not use it.");
            // The old single switch is gone from the menu. A config that had it off keeps the blacklist off: both new switches are turned off once.
            if (!ConfigBlacklistEnabled.Value)
            {
                ConfigBlacklistPlayersEnabled.Value = false;
                ConfigBlacklistModsEnabled.Value = false;
                ConfigBlacklistEnabled.Value = true;
            }
            LoadBlacklist();
        }

        // ---- Saving ---------------------------------------------------------------------------------------

        private static string Clean(string? text) => (text ?? string.Empty).Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        private static void LoadBlacklist()
        {
            BlockedPlayers.Clear();
            BlockedMods.Clear();
            try
            {
                if (!File.Exists(BlacklistPath)) return;
                foreach (string line in File.ReadAllLines(BlacklistPath, Encoding.UTF8))
                {
                    if (line.Length < 3) continue;
                    string[] parts = line.Split('|');
                    if (parts[0] == "P" && parts.Length >= 3 && parts[1].Length > 0)
                        BlockedPlayers.Add(new BlockedPlayer { Id = parts[1], Name = parts[2], Added = parts.Length > 3 ? parts[3] : string.Empty });
                    else if (parts[0] == "M" && parts[1].Length > 0)
                        BlockedMods.Add(parts[1]);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Could not read the blacklist file: {ex.Message}");
            }
        }

        private static void SaveBlacklist()
        {
            try
            {
                var lines = new List<string>
                {
                    "# BadScoutWatcher blacklist. P|account id|player name|date added   M|mod name   (edit while the game is closed)"
                };
                foreach (BlockedPlayer p in BlockedPlayers) lines.Add($"P|{Clean(p.Id)}|{Clean(p.Name)}|{Clean(p.Added)}");
                foreach (string mod in BlockedMods) lines.Add($"M|{Clean(mod)}");
                File.WriteAllLines(BlacklistPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Could not save the blacklist file: {ex.Message}");
            }
        }

        // ---- Players --------------------------------------------------------------------------------------

        private static bool UsableId(string? id) => !string.IsNullOrEmpty(id) && id != "0";

        private static BlockedPlayer? FindBlockedPlayer(string? id)
        {
            if (!UsableId(id)) return null;
            foreach (BlockedPlayer p in BlockedPlayers) if (p.Id == id) return p;
            return null;
        }

        internal static bool IsBlacklisted(PlayerData p) => FindBlockedPlayer(p.PlayerId) != null;

        // Adds the player to the blacklist, or takes them off it. Returns the new state.
        internal static bool ToggleBlacklist(PlayerData p)
        {
            BlockedPlayer? existing = FindBlockedPlayer(p.PlayerId);
            if (existing != null)
            {
                BlockedPlayers.Remove(existing);
                SaveBlacklist();
                LobbyLogger.Record("BLACKLIST", $"removed {p.PlayerName} (id {PublicId(p.PlayerId)})");
                return false;
            }
            if (!UsableId(p.PlayerId))
            {
                ShowNoticeBanner("Cannot blacklist\nThis player's account id is not known yet. Try again in a moment.");
                return false;
            }
            BlockedPlayers.Add(new BlockedPlayer { Id = p.PlayerId, Name = Clean(CleanName(p.PlayerName)), Added = DateTime.Now.ToString("yyyy-MM-dd") });
            SaveBlacklist();
            LobbyLogger.Record("BLACKLIST", $"added {p.PlayerName} (id {PublicId(p.PlayerId)})");
            BlacklistTick();
            return true;
        }

        // Adds a player by account id (a Steam id). Returns false when the id is already listed.
        private static bool AddBlockedPlayerById(string id, string name)
        {
            if (FindBlockedPlayer(id) != null) return false;
            BlockedPlayers.Add(new BlockedPlayer { Id = id, Name = Clean(name), Added = DateTime.Now.ToString("yyyy-MM-dd") });
            SaveBlacklist();
            LobbyLogger.Record("BLACKLIST", $"added {(name.Length > 0 ? name : "(by id)")} (id {PublicId(id)})");
            BlacklistTick();
            return true;
        }

        // The "Add player" box: a Steam id, or a name. A name is only looked up among the players in the lobby, and the entry is saved by that
        // player's account id, so a different person with the same name is never removed. Two players with the same name: nothing is added.
        internal static void AddBlockedPlayerFromInput(string input)
        {
            string text = (input ?? string.Empty).Trim();
            if (text.Length == 0) return;

            var byName = new List<PlayerData>();
            foreach (PlayerData p in Players.Values)
            {
                if (p == null || (p.NetPlayer != null && p.NetPlayer.IsLocal) || !UsableId(p.PlayerId)) continue;
                if (p.PlayerId == text) { NoticePlayerAdded(AddBlockedPlayerById(p.PlayerId, CleanName(p.PlayerName)), CleanName(p.PlayerName)); return; }
                if (string.Equals(CleanName(p.PlayerName).Trim(), text, StringComparison.OrdinalIgnoreCase)) byName.Add(p);
            }
            if (byName.Count == 1) { NoticePlayerAdded(AddBlockedPlayerById(byName[0].PlayerId, CleanName(byName[0].PlayerName)), CleanName(byName[0].PlayerName)); return; }
            if (byName.Count > 1)
            {
                ShowNoticeBanner("Blacklist\nMore than one player here has that name. Use the Blacklist button on the right one in Lobby Watch, or paste their Steam id.");
                return;
            }

            bool looksLikeId = text.Length >= 8;
            foreach (char ch in text) if (!(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')) looksLikeId = false;
            if (!looksLikeId)
            {
                ShowNoticeBanner("Blacklist\nNo player with that name is in the lobby. Names only work while the player is here; paste their Steam id to block someone who is not.");
                return;
            }
            NoticePlayerAdded(AddBlockedPlayerById(text, string.Empty), "ID " + text);
        }

        private static void NoticePlayerAdded(bool added, string who)
        {
            ShowNoticeBanner(added ? "Blacklist\nAdded " + who : "Blacklist\n" + who + " is already on the blacklist.");
        }

        internal static void RemoveBlockedPlayer(BlockedPlayer p)
        {
            BlockedPlayers.Remove(p);
            SaveBlacklist();
            LobbyLogger.Record("BLACKLIST", $"removed {p.Name} (id {PublicId(p.Id)})");
        }

        // ---- Mods -----------------------------------------------------------------------------------------

        // Blacklist entries that match a mod name (an entry matches any name that contains it, ignoring case).
        private static List<string> BlockedModEntriesFor(string mod)
        {
            var found = new List<string>();
            foreach (string entry in BlockedMods)
                if (entry.Length > 0 && mod.IndexOf(entry, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(entry);
            return found;
        }

        internal static bool IsModBlacklisted(string mod)
        {
            List<string>? members = GroupMembers(mod);
            if (members == null) return BlockedModEntriesFor(mod).Count > 0;
            foreach (string member in members) if (BlockedModEntriesFor(member).Count > 0) return true;
            return false;
        }

        internal static void AddBlockedMod(string name)
        {
            string clean = Clean(name);
            if (clean.Length == 0) return;
            foreach (string entry in BlockedMods) if (string.Equals(entry, clean, StringComparison.OrdinalIgnoreCase)) return;
            BlockedMods.Add(clean);
            SaveBlacklist();
            LobbyLogger.Record("BLACKLIST", $"mod added: {clean}");
            BlacklistTick();
        }

        internal static void RemoveBlockedMod(string entry)
        {
            if (BlockedMods.RemoveAll(m => string.Equals(m, entry, StringComparison.OrdinalIgnoreCase)) > 0) SaveBlacklist();
            LobbyLogger.Record("BLACKLIST", $"mod removed: {entry}");
        }

        // Mod button on the Mods page: blacklist the mod, or take every entry that matches it off the list.
        internal static void ToggleModBlacklist(string mod)
        {
            // A signal shared by several mods is one trigger: the button blacklists every mod that uses it (or removes them all).
            List<string>? members = GroupMembers(mod);
            if (members != null)
            {
                bool listed = IsModBlacklisted(mod);
                foreach (string member in members)
                {
                    if (listed) foreach (string entry in BlockedModEntriesFor(member)) RemoveBlockedMod(entry);
                    else if (member.Length >= 4) AddBlockedMod(member); // very short names would match unrelated mods
                }
                return;
            }
            List<string> matching = BlockedModEntriesFor(mod);
            if (matching.Count > 0) foreach (string entry in matching) RemoveBlockedMod(entry);
            else AddBlockedMod(mod);
        }

        private static string? BlacklistedModOf(int actor)
        {
            if (BlockedMods.Count == 0) return null;
            ModView view = GetModView(actor);
            foreach (List<string> list in new[] { view.Mods, view.NotDeclared, view.Unidentified })
                foreach (string mod in list)
                {
                    List<string> hit = BlockedModEntriesFor(mod);
                    if (hit.Count > 0) return mod;
                }
            return null;
        }

        // ---- Enforcement ----------------------------------------------------------------------------------

        // Called every poll and when someone joins.
        internal static void BlacklistTick()
        {
            try
            {
                if (!PhotonNetwork.InRoom) { blacklistWarned.Clear(); blacklistKickedAt.Clear(); return; }
                RememberRecentPlayers();
                bool playersOn = ConfigBlacklistPlayersEnabled == null || ConfigBlacklistPlayersEnabled.Value;
                bool modsOn = ConfigBlacklistModsEnabled == null || ConfigBlacklistModsEnabled.Value;
                if (!playersOn && !modsOn) return;
                if ((!playersOn || BlockedPlayers.Count == 0) && (!modsOn || BlockedMods.Count == 0)) return;

                foreach (Photon.Realtime.Player net in PhotonNetwork.PlayerList)
                {
                    if (net == null || net.IsLocal) continue;
                    BlockedPlayer? blockedPlayer = playersOn ? FindBlockedPlayer(net.UserId) : null;
                    string? blockedMod = blockedPlayer == null && modsOn ? BlacklistedModOf(net.ActorNumber) : null;
                    if (blockedPlayer == null && blockedMod == null) continue;

                    string who = !string.IsNullOrEmpty(net.NickName) ? CleanName(net.NickName) : $"Scout #{net.ActorNumber}";
                    if (blockedPlayer != null && !string.Equals(blockedPlayer.Name, who, StringComparison.Ordinal) && who.Length > 0)
                    {
                        blockedPlayer.Name = Clean(who); // keep the saved name current
                        SaveBlacklist();
                    }
                    string reason = blockedPlayer != null ? "blacklisted player" : "blacklisted mod: " + blockedMod;

                    bool canKick = PhotonNetwork.IsMasterClient && !net.IsMasterClient && Players.TryGetValue(net.ActorNumber, out PlayerData? data) && data != null;
                    if (canKick)
                    {
                        if (blacklistKickedAt.TryGetValue(net.ActorNumber, out float at) && Time.time - at < 5f) continue;
                        blacklistKickedAt[net.ActorNumber] = Time.time;
                        Players.TryGetValue(net.ActorNumber, out PlayerData? target);
                        LobbyLogger.Record("BLACKLIST", $"kicking {who} (actor {net.ActorNumber}) | {reason}");
                        ShowNoticeBanner("Blacklist\n" + who + ": " + reason);
                        if (target != null) ExecuteKick(target, AutoActionBans(ConfigBlacklistAction));
                    }
                    else if (blacklistWarned.Add(net.ActorNumber))
                    {
                        string note = net.IsMasterClient ? "they are the host" : "only the host can remove players";
                        LobbyLogger.Record("BLACKLIST", $"{who} (actor {net.ActorNumber}) | {reason} | not removed: {note}");
                        ShowNoticeBanner("Blacklist warning\n" + who + ": " + reason + " (" + note + ")");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Blacklist check failed: {ex.Message}");
            }
        }

        // ---- Settings page --------------------------------------------------------------------------------

        private static string blacklistModInput = string.Empty;
        private static string blacklistPlayerInput = string.Empty;
        private static bool recentOpen;
        private static bool recentTogglePending;

        // A picked result blacklists every spelling of that mod (Cube X, Cube-X, CubeX), because an entry only matches names that contain it.
        private static void AddModWithSpellings(string shown, Dictionary<string, List<string>> variants)
        {
            if (variants.TryGetValue(shown, out List<string>? spellings)) foreach (string spelling in spellings) AddBlockedMod(spelling);
            else AddBlockedMod(shown);
        }

        private void DrawBlacklistCategory()
        {
            DrawHeading(Tr("Player blacklist ({0})", BlockedPlayers.Count));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            bool playersOn = DrawCustomToggle(ConfigBlacklistPlayersEnabled == null || ConfigBlacklistPlayersEnabled.Value, Tr("Kick blacklisted players"));
            if (ConfigBlacklistPlayersEnabled != null) ConfigBlacklistPlayersEnabled.Value = playersOn;
            GUILayout.Label(Tr("Only the room host can keep players out; as a client you only get a warning."), MenuLabel);
            GUILayout.Space(3);
            if (BlockedPlayers.Count == 0)
                GUILayout.Label(Tr("No blacklisted players yet. Use the Blacklist button on a player in Lobby Watch."), MenuLabel);
            BlockedPlayer? remove = null;
            foreach (BlockedPlayer p in BlockedPlayers)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(StreamerOn ? Tr("Hidden (streamer mode)") : string.IsNullOrEmpty(p.Name) ? Tr("Unknown Scout") : p.Name, MenuLabel, GUILayout.ExpandWidth(true));
                GUILayout.Label(PublicId(p.Id), MenuLabel, GUILayout.ExpandWidth(false));
                if (GUILayout.Button(Tr("Remove"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(70f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f)))) remove = p;
                GUILayout.EndHorizontal();
            }
            if (remove != null) RemoveBlockedPlayer(remove);

            GUILayout.Space(4);
            GUILayout.Label(Tr("Player name or Steam ID:"), MenuLabel);
            SearchMark("Player name or Steam ID:");
            GUILayout.BeginHorizontal();
            blacklistPlayerInput = TrackedTextField(blacklistPlayerInput, 64, MenuField, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(22f)));
            if (GUILayout.Button(Tr("Add"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f))))
            {
                AddBlockedPlayerFromInput(blacklistPlayerInput);
                blacklistPlayerInput = string.Empty;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(Tr("Pick a player in the lobby by name, or paste a Steam ID to block someone who is not here. A name only works while the player is in the lobby: the block is saved by their account id, so someone else with the same name is never removed."), MenuLabel);

            // Recent players: everyone met in this game session, with a button to blacklist them (by account id) or take them off again.
            if (Event.current.type == EventType.Layout && recentTogglePending) { recentOpen = !recentOpen; recentTogglePending = false; }
            GUILayout.Space(4);
            if (GUILayout.Button((recentOpen ? "\u25B2 " : "\u25BC ") + Tr("Recent players ({0})", RecentPlayers.Count), flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(22f))))
                recentTogglePending = true;
            SearchMark("Recent players");
            if (recentOpen)
            {
                if (RecentPlayers.Count == 0) GUILayout.Label(Tr("No players from earlier lobbies yet (this game session)."), MenuLabel);
                var ordered = new List<RecentPlayer>(RecentPlayers);
                ordered.Sort((a, b) => b.LastSeen.CompareTo(a.LastSeen));
                foreach (RecentPlayer r in ordered)
                {
                    bool listed = FindBlockedPlayer(r.Id) != null;
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(StreamerOn ? Tr("Hidden (streamer mode)") : string.IsNullOrEmpty(r.Name) ? Tr("Unknown Scout") : r.Name, MenuLabel, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button(listed ? Tr("Unblacklist") : Tr("Blacklist"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(90f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                    {
                        BlockedPlayer? existing = FindBlockedPlayer(r.Id);
                        if (existing != null) RemoveBlockedPlayer(existing);
                        else AddBlockedPlayerById(r.Id, r.Name);
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();

            DrawHeading(Tr("Mod blacklist ({0})", BlockedMods.Count));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            bool modsOn = DrawCustomToggle(ConfigBlacklistModsEnabled == null || ConfigBlacklistModsEnabled.Value, Tr("Kick players with blacklisted mods"));
            if (ConfigBlacklistModsEnabled != null) ConfigBlacklistModsEnabled.Value = modsOn;
            GUILayout.Space(3);
            if (BlockedMods.Count == 0) GUILayout.Label(Tr("No blacklisted mods yet."), MenuLabel);
            string? removeMod = null;
            foreach (string mod in BlockedMods)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(mod, MenuLabel, GUILayout.ExpandWidth(true));
                if (GUILayout.Button(Tr("Remove"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(70f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f)))) removeMod = mod;
                GUILayout.EndHorizontal();
            }
            if (removeMod != null) RemoveBlockedMod(removeMod);

            GUILayout.Space(4);
            GUILayout.Label(Tr("Mod name:"), MenuLabel);
            SearchMark("Mod name:");

            // Search results: the known mod names that contain what is typed (not the ones already blacklisted).
            // Enter picks the result that is spelled exactly like the text, or else the only result; with the Add button it is the same.
            string typed = blacklistModInput.Trim();
            var modMatches = new List<string>();
            var modVariants = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // shown name -> every spelling of that mod
            if (typed.Length > 0)
            {
                foreach (List<string> spellings in KnownModGroups())
                {
                    string? shownName = null;
                    foreach (string spelling in spellings)
                        if (spelling.IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0) { shownName = spelling; break; }
                    if (shownName == null) continue;
                    bool allListed = true;
                    foreach (string spelling in spellings) if (!IsModBlacklisted(spelling)) allListed = false;
                    if (allListed || modVariants.ContainsKey(shownName)) continue;
                    modMatches.Add(shownName);
                    modVariants[shownName] = spellings;
                }
                modMatches.Sort((a, b) =>
                {
                    int byStart = (b.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? 1 : 0) - (a.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                    return byStart != 0 ? byStart : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                });
            }
            string? pick = null;
            foreach (string m in modMatches) if (string.Equals(m, typed, StringComparison.OrdinalIgnoreCase)) pick = m;
            if (pick == null && modMatches.Count == 1) pick = modMatches[0];

            Event modEvent = Event.current;
            bool modEnter = modEvent.type == EventType.KeyDown && (modEvent.keyCode == KeyCode.Return || modEvent.keyCode == KeyCode.KeypadEnter)
                            && GUI.GetNameOfFocusedControl() == "BSWModNameField";
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName("BSWModNameField");
            blacklistModInput = TrackedTextField(blacklistModInput, 64, MenuField, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(22f)));
            bool modAdd = GUILayout.Button(Tr("Add"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f)));
            GUILayout.EndHorizontal();

            string? clicked = null;
            if (typed.Length > 0)
            {
                if (modMatches.Count == 0) GUILayout.Label(Tr("No known mod matches. Add uses the text you typed."), MenuLabel);
                int shown = Mathf.Min(modMatches.Count, 6);
                for (int i = 0; i < shown; i++)
                    if (GUILayout.Button((string.Equals(modMatches[i], pick, StringComparison.Ordinal) ? "> " : "+ ") + modMatches[i], flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                        clicked = modMatches[i];
                if (modMatches.Count > shown) GUILayout.Label(Tr("{0} more results", modMatches.Count - shown), MenuLabel);
            }

            if (clicked != null) { AddModWithSpellings(clicked, modVariants); blacklistModInput = string.Empty; }
            else if (modEnter)
            {
                modEvent.Use();
                if (pick != null) { AddModWithSpellings(pick, modVariants); blacklistModInput = string.Empty; }
                else if (modMatches.Count == 0) { AddBlockedMod(typed); blacklistModInput = string.Empty; }
            }
            else if (modAdd)
            {
                if (pick != null) AddModWithSpellings(pick, modVariants);
                else AddBlockedMod(typed);
                blacklistModInput = string.Empty;
            }
            GUILayout.Label(Tr("A player with a blacklisted mod is kicked while they have it. Once they remove it they can join again. A name matches any mod whose name contains it."), MenuLabel);
            GUILayout.EndVertical();
        }
    }
}
