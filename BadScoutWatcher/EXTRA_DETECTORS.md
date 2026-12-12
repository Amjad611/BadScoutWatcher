# Extra Detectors

Status: **inspected and cross-checked, not compiled** (no .NET SDK or game DLLs for UnityEngine/BepInEx were available where this was built). Open the project in Visual Studio and build first; see "Build" below.

## What was added
New folder `Detection/ExtraDetectors/`:
- `Core/` - the shared detector types, copied unchanged except for nullable annotations (`Hit?`) and block-style namespaces (your project is C# 9): `Hit, Sample, VoiceBlock, RpcFacts, Clock, ISampleDetector, IVoiceDetector, DetectorIds, VoiceAnalysis`. Namespace: `BadScoutWatcher.Detectors`.
- `Detectors/` - the 17 detector classes. Their logic was compared token-by-token against your uploads: identical apart from the nullable annotations.
- `Engine/` - the glue I wrote (the exemption rules come from the game-context helper you supplied):
  - `ExtraDetectorEngine` runs the detectors per remote player and turns hits into normal BadScoutWatcher flags (threat score, offense list, banner, lobby log, auto-kick).
  - `GameSampler` builds a `Sample` from PEAK's movement packet and the remote `Character`.
  - `VoiceTap` listens to the remote voice AudioSource and feeds `VoiceAnalysis`.
  - `ExtraDetectorCatalog` holds defaults, descriptions, severity and points. `ExtraPlayerState` and `GameFields` are helpers.
- `Configuration/DetectorConfig.cs` - one config switch per detector (section "Extra Detectors").
- `Patches/ExtraDetectorPatches.cs` - Harmony hooks: `CharacterMovement.JumpRpc`, `Character.WarpPlayerRPC`, `RPCA_ReviveAtPosition`, `RPCA_AddForceToBodyPart`, `RPCA_AddForceAtPosition`. Each is skipped (not failed) if the game method is missing.

Small edits to existing files (nothing removed): `BadScoutWatcherPlugin.cs` (bind config, tick, shutdown), `MovementPatch.cs` (one call feeding the engine), `PhotonCallbacks.cs` and `PlayerMonitor.cs` (forget a player who left), `SettingsPage.cs` (Extra Detectors section), `ItemFloodDetection.cs` (`IsLagging` made `internal`).

## Defaults
**All 17 detectors are on by default.** Settings > Extra Detectors has Enable all / Disable all buttons and one switch per detector. If you ran an earlier build, your config file still has the old saved values (some set to false): press **Enable all** once.

The false-flag safeguards stay active even with everything on:
- Movement checks pause during lag and long packet gaps, and reset on warps, revives and checkpoint teleports (a hit is held 0.6 s and dropped if one arrives).
- Exemptions follow the game-context rules (`PeakContext.cs`, from your Context.cs): balloons, parachute, jetpack/rocketpack, parasol, low gravity, tornado within 30 m, cannon within 15 m, bouncers, pal jumps, invincibility/Bing Bong shield, no-hunger and infinite-stamina effects, faster-boi speed buff, sunscreen, ascent modifiers (zero fall damage / hunger / climb stamina), creatures, webs, fly traps and rescue hooks.
- Teleport/Fling/Speed/etc. ignore downed, carried or hauled players.
- Weaker checks, plus Walking on air, Defying gravity and Replayed clip, must be seen twice within two minutes before a flag; every detector has a 5 s (strong) or 20 s (other) per-player cooldown; points per flag are 2-15.
- Hunger stays quiet until the player's statuses have been seen to change at all (proof that statuses reach you).
- Force spam counts per shoved player, one count per frame, and ignores the host, rescue hooks and creature/hook hauling.

Thresholds are slightly looser than the standard defaults (Teleport 30 m, Speed 18 m/s for 2 s, Flight 12 s, Landing 35 m, Noclip 1.0 m).

## Not ported (not in what you sent, or not needed)
Puppeteer, Foreign revive, Self-warp, Item from nothing, Kick/Timer without host, Spawn request, Impossible/Out-of-biome/Unnatural item, Forced mute, Forced run end, Ignored kick, Huge force, Item flood (you already have your own). Helper classes `FlightLock, BurstLimiter, PlayerScore, Scoring, ScoreResult, DetectorScore, FloodTracker, RateLimiter, RejoinTracker, PendingRescue, PileCap, FloatTimer, FloodResult, LootRules, ItemSpawnFacts` belong to those detectors or to the original own scoring, so they were not copied. Your mod's threat score replaces the original percentage scoring.

## Things that are my choices, not from the supplied files
- How `Sample` is filled where the original code was not provided: the floor check (5 rays, "found nothing" counts as 0), "own jump" (a `JumpRpc` from that player in the last 2 s), checkpoint/warp timing and the packet gap.
- Thresholds slightly looser than the standard defaults (for example Teleport 30 m vs 25 m, Speed 18 m/s for 2 s vs 12 m/s for 1 s, Flight 12 s vs 6 s, Landing 35 m vs 30 m).
- Noclip uses the standard method (one ray each way along the last step must hit terrain, thickness = length minus both hit distances), with PEAK's terrain mask.
- Remote buffs are read from the afflictions PEAK replicates to you; if a buff does not replicate, the matching check can still flag it, which is why Stamina, Hunger and Speed use looser limits.

## Network rules (added later, from NetRules.cs)

Eight more detectors, all on by default, all raise normal flags (none of them is an instant 100% threat):
Puppeteer, Forced mute, Forced run end, Kick without being host, Timer change without being host, Impossible push,
Self-warp and Spawn request. Code: `Core/NetRules.cs` (pure rules), `Engine/NetworkRuleEngine.cs` (collects the facts),
`Patches/ExtraDetectorPatches.cs` (`AntiCheatNetworkRulePatch`, one observing prefix over the watched RPCs).

How they stay lenient:
- Nothing is judged for 10 s after you join a room (buffered RPCs), and senders who already left are ignored.
- A player who was host in the last 30 s still counts as host (host migration).
- Puppeteer ignores a "die" the game says could be cannibalism, and warps explained by a thrown warp item.
- Self-warp needs two sightings in two minutes, ignores jumps under 10 m, warp items (held, remembered for 60 s, or any in the scene),
  level changes, spawn points, rescued / down / carried players, and warps that happen while other players also warp (held 3 s to check).
- Timer change and Spawn request also need two sightings.
- Impossible push skips hosts, rescue-hook holders and held / webbed / carried targets.

Verified against Assembly-CSharp.dll: all thirteen RPC methods exist with the signatures used; `RPC_SetBlockedState` has no caller in the game, in the older and in the current Assembly-CSharp.dll (it only sets `CharacterData.isBlocked`, which the voice handler reads). Even so, a lobby log showed all three players, host included, sending it to each other at join, so another mod they run most likely sends it. It is therefore no longer a flag and is only logged as `[RpcTrace] RPC_SetBlockedState` with its arguments;
`RPCEndGame_ForceWin` is only sent by `Character.TestWin`; `RPC_SyncTime` is only sent when `NetCode.Session.IsHost`.

Assumptions (not verifiable without running the game): the game's "host" equals Photon's master client; the force argument of
`RPCA_AddForceToBodyPart` is the second parameter (taken from its IL); `GetCurrentSegment` on `MapHandler` can be read by reflection.

Not ported (the rules or helpers were not supplied): Ignored a kick, Impossible item, Item from nothing / out-of-biome item / unnatural item,
the kick-specific part of Impossible push, the grab-spawn part of Spawn request, and Foreign revive.

## Network detectors set the danger meter to 100%

Puppeteer, Forced mute, Forced run end, Kick / Timer change without being host, Impossible push, Self-warp and Spawn request are things only a cheater can do, so one flag from any of them sets the player's threat to 100% ("Cheating"). Their Weight setting no longer matters. The repeat-before-flag safeguards (Self-warp, Timer change and Spawn request need two sightings) still apply. Whether the player is then kicked is decided by the auto-kick rules.

## Original checks run with the extra detectors

Item Flood, Airborne, Velocity, Teleport (original) and Landing / Fall now share the extra detectors' controls: an on/off switch for each in Settings > Extra Detectors (also covered by Enable all / Disable all), their points in the config file section "Original Checks" (defaults 30 / 15 / 10 / 10 / 5; changing a default only affects new config files, so edit or delete the old entries), no flags while the lobby is lagging, and no flags within 1.5 s of a warp or revive (Item Flood is only exempt from these two safeguards because it already has its own lag guard). Code: `Configuration/OriginalChecks.cs`.

## Weights

Each detector has a `<Name> Weight` entry (0-1) in the "Extra Detectors" config section, defaulting to the standard value. A movement, voice or shoving flag is worth weight x 20 points rounded to a multiple of 5, with 10 raised to 15: so 5 or 15 (except Cold/heat, Hunger, Stamina and Replayed clip, which give 5 or 10). Changing the weight scales the points; the default changes nothing. the per-detector Cap is not ported.

## Build
Same as before: copy this folder over your project, delete the old `Class1.cs` (if still present), build in Visual Studio. No `.csproj` change was needed: everything uses assemblies you already reference (`UnityEngine.AudioModule`, `PhysicsModule`, `Assembly-CSharp`, Photon). Game types and members used were checked in your `Assembly-CSharp.dll` (types and member names, signatures of the force/jump RPCs, status enum); reads of other members go through reflection and fail quietly if a game update renames them.

## Test checklist
- [ ] Game loads; BepInEx log shows `Harmony patches registered.` and no `[Extra]` warnings.
- [ ] Settings > Extra Detectors lists 17 switches; toggling one survives a restart (config section "Extra Detectors").
- [ ] A normal lobby with climbing, ropes, balloons/parachutes, falls, campfire warps and revives produces no Extra flags.
- [ ] With a cheat user or test mod: teleport, fling, walking on air, gravity defiance each produce a flag naming the detector; weaker ones log a "noted, waiting for a second sighting" line first (visible in the log and the lobby log).
- [ ] Voice: Replay and Earrape react to a looped or clipping clip; normal chatting, laughing and shouting do not.
- [ ] Turning "Enable Extra Detectors" off stops all Extra flags and removes the voice listeners.
- [ ] Lobby logs contain `FLAG` lines for Extra detections and `NOTE` lines for first sightings.

## Item trace (diagnostic)

Config `[Debug] ItemTrace` (default on) writes `[ItemTrace]` lines to LogOutput.log for every item spawn, drop and inventory addition by another player: who, item name, item id, who created it (`none` means the mod never saw the item come into existence) and the RPC sender. It never flags anyone; it exists so a cheat's pattern can be read from the log.

## Cheat-mod markers
A player whose game sets one of the known marker properties (`CherryUser`, `CherryOwner`, `AtlUser`, `AtlOwner`, `pmx_ver`, `AdvancedConsoleUser`) is listed on the Mods page as "Cherry cheat user", "Atlas cheat user", "PEAK-MX cheat user" and so on, with one notice banner, one `[ModScan]` line and one `CHEATMOD` line in the lobby log. It adds no threat points and kicks nobody; use Blacklist > mods (for example "PEAK-MX") to keep them out. Switch: `[Mod Scan] ReportCheatMods`. You are never reported yourself.

## Mod detector: property names
Photon player properties that a mod sets on its owner (for example `ImCritter.Mod`, `Thanks.Transform.Mod`) are listed as mods, not as unidentified signals: the name is matched against your own installed plugins (name, GUID) first, otherwise the key is shown with its `.Mod` tail removed. It is a guess from the key name, so it can be wrong; the Blacklist button works on these names. Code: `ModNameFromProperty` in `Detection/ModScanner.cs`.

## Detailed lobby log
`[Logging] Detailed` (default on) adds to the lobby log file: `SKIP` lines (a check did not flag, and why: Glider/Parasol, hover effect, group air event, lag, warp, standing on the floor), `EVIDENCE` lines, `LAG` start/end, `PROPS` (player property names, plus the platform), `STATE` (every remote player once a minute: position, ground state, floor distance, ping, items, effects), `LOADOUT`, `RPC`, `MONITOR`, and every FLAG line now ends with the player's position, ground state, floor distance, ping, items and effects. `[Logging] ItemEvents` (default on) also writes every item spawn/drop/inventory change as `ITEM` lines. Account ids stay out of the logs. Code: `Utilities/LobbyDetail.cs`.

## Fixes from the 2026-10-29 cheater lobby
- **Teleport spikes:** a jump of more than 40 m between two position samples is a teleport, not a climb. It resets the height reference, so someone warped upward by a cheater is no longer flagged Airborne at thousands of metres (this flagged you at 4713.8 m).
- **Mass teleport:** a non-host who sends `WarpPlayerRPC` on 3 or more different scouts within 2 s is flagged as Puppeteer with proof, even when a warp item exists in the scene. A single warp still needs a thrown warp item as before, and the reason it was excused is now written as a `SKIP` line.
- **Log noise:** lag is summed up once a minute (`LAG` line with the number of game hitches) and the host's own item spawns are summed up once a minute instead of written one by one.

## Added after the cheater-lobby log (2026-10-29)
- **Below the map** (`VoidPosition`, Strong): a position under -1000 m held for 2 s, the way an invisibility cheat hides a scout. Not flagged if the game moved them there (warp, revive, checkpoint); a cheater can teleport someone into the void and that victim stays excused until they leave it.
- **Host-only object** (`HostOnlySpawn`, Strong): a player who is not the host creates `GhostBall`, `PetrifiedScout` or one of the world hazards `Peak_Eruption`, `Peak_Waterfall`, `Peak_TornadoSpawner`, `Peak_FrameBeacon`. Only these names are used (all seen in real lobbies); the name is read from the spawn message, so it is caught even when your game cannot load the prefab; bee swarms, zombies and Bing Bong effects are left out because a normal player can cause them. Your own spawns and the host's are never checked.
- **Cold/heat group rule**: if two or more others show the same cold/heat result within 5 s of the first sighting, it is weather or a campfire and nobody is flagged (a `SKIP` line says so).
- **Trace only**: `SyncInventoryRPC` from someone other than the owner or host is written to the lobby log as an `RPC` line, not flagged, because taking an item out of someone's worn backpack sends it legitimately. It collects evidence for a future "forced inventory" rule.
- **Host item floods** are not flagged (a host spawns items for the level); they appear in the once-a-minute `ITEM` summary line.
- New detector names and descriptions are English only for now (other languages fall back to English).

## Flight / Defying gravity with the floor under their feet
Flight and Defying gravity are skipped (and written as a `SKIP` line) when the measured floor is under 1 m below the player for the whole air time. The same ground-check glitch at the airport spawn area (around x 16-23, z -373) made the Airborne check and then these two flag players that were standing still.

## Slow item spam
The old item-flood rule only saw 6 items in half a second. A cheater spawning frogs at about 2.5 per second (26 in 10 s, then dynamite, 15 in 10 s) stayed under it. Now 12 spawns of the same item by one non-host player within 10 s raise an `Item Spam` flag (same cooldown and lag handling as the flood rule). Gliders, parasols, passports and backpacks are excluded because the game re-creates them normally. Nothing is deleted by this rule, it only flags. It also adds an "item spawner behaviour (unlisted mod suspected)" entry to that player's mod signals, so the Mods panel and `MODS` log line show it even when the player shares no mod property. This is a guess from behaviour, not a named mod.

## Lobby result at the end of the log
When you leave a lobby, a `LOBBY RESULT` block is added at the end of that lobby's log file: one entry per other player with CLEAN / FLAGGED / LIKELY CHEATING, peak and last threat, the flags they got (with counts), cheat-mod markers, mods seen, confirmed evidence lines, items created (only shown from 40) and whether you removed them. LIKELY CHEATING means a cheat-mod marker, a kick, or a peak threat of 50% or more. It is built from the lines already in the log, uses names and actor numbers only (no account ids) and changes no detection.

## Ending cutscene and credits
The ending cutscene and the credits hold every player at fixed spots (around x 16-23, z -373) for minutes, so the air checks (Airborne, Flight, Defying gravity, and the others) flagged people for being part of the scene (host RenLiang reached 60% that way). The game sets `PeakHandler.isPlayingCinematic` when the ending starts. While it is true, all movement and air flags (original and extra) are skipped and written as `SKIP` lines, and one `NOTE` line says when it started. Item, mod and network checks keep working. The hold lasts 60 s after the cutscene ends, because the game then sends everyone back to the airport from the ending void (y 5000) and the landing check flagged that as a 4998 m fall.

## Airborne number and respawns
The Airborne flag now always shows 10.0 s (the threshold), not the long air time that had built up before it could be raised (a flag at 620.5 s after the ending cutscene). The air time is also counted again from zero when a ground-check glitch is skipped, and the flag is not raised within 10 s of a warp, respawn or revive, so it can no longer fire a moment after a respawn.

## Dead, ghost and knocked-out scouts
A clip showed the cause of the 620.5 s Airborne flag: the local player was a ghost spectating RenLiang, the air timer kept counting the whole time, and the flag fired the moment they respawned. Dead (ghost) and passed-out scouts are now treated like the other flight exemptions (climbing, carried, parachute): the air timer stays at zero while they are in that state, so it starts fresh after the respawn.

## Blocking unauthorized RPCs (config `[Security] BlockUnauthorizedRpcs`, on by default)
A test with a second player showed the checks only watched: kicks, warps and spawn-in-hand requests ran through. In the same lobby Peak Sentinel blocked them, and BadScoutWatcher's checks reported 0 hits (a prefix that blocks first can hide the RPC from a later one). Changes:
- Our RPC hook now runs first (`Priority.First`), so another mod cannot hide an RPC from it.
- Dropped, and written as `RPC BLOCKED ...` lines: a kick (`RPCA_Kick` / `RPCA_KickImpact`) while the run's kick mode (the game's own `isKickMode`) is off, plus the push RPCs (`RPCA_Fall`, `RPCA_AddForceAtPosition`, `RPCA_AddForceToBodyPart`) that the same player sends within 3 s of it; `WarpPlayerRPC` on another scout without a warp item in the scene; `WarpPlayerRPC` on themselves in the airport (not in a run) with no warp item; `RPC_GetKicked`, `RPC_SyncTime`, `RPCEndGame_ForceWin` from anyone who is not the host (or was host in the last 30 s); `RPC_SpawnItemInHandMaster` for an item the game would not spawn.
- Never dropped: anything from the local player, the host, a recent host, the first 10 s after joining, or when the game state cannot be read. Self-warps during a run stay detection-only (checkpoints, level changes and rescues look the same).
- A dropped warp is not counted as a warp / revive. The kick and airport self-warp also raise a flag. The lobby result block counts blocked commands and marks the player LIKELY CHEATING.

## Blocking unidentified signals (config `[Security] BlockUnidentifiedRpcs`, off by default)
Drops every network command from another player whose name is neither one of the game's own RPCs nor from a mod you have installed (the "unidentified signals" in the Mods panel, for example `GetHostPluginsRPC`). It protects your game only. Each drop is written once per player and name as `RPC BLOCKED-UNIDENTIFIED ...` and does not count as cheating in the lobby result. Leave it off if a mod you do not have is part of how the lobby works.

## Known-mods registry (`BadScoutWatcher.KnownMods.txt`)
Names mods you do not have installed. The file lists `rpc: <name> = <mod>` and `prop: <key> = <mod>` lines (`#` = comment, `ambiguous (...)` = several mods use the same name and is shown as "one of: ..."). It is loaded at startup from `BepInEx/config`, then from next to the plugin DLL (or its `KnownMods` folder). A listed RPC name or property key shows the mod's name in the Mods panel and the `MODS` log line instead of "unidentified"; nothing is flagged, scored or blocked because of it. The shipped file was generated by reading 556 mod DLLs from Thunderstore as data only (nothing was run): 610 RPC names and 247 property keys (for example `GetHostPluginsRPC` = PEAKLib.Core, `peaksentinel.version` = Peak Sentinel, `pmx_ver` = PEAK-MX). A plain `= ambiguous` (the format `tools/peak_mod_registry.py` writes) is shown as "used by several mods". The script is kept in `tools/` for refreshing the file and is not part of the mod. Property keys come from a heuristic and may include a few extra words, so entries under 5 characters are ignored.

## Mods button vanished when the game started
The Mods button's background textures were destroyed by the game's scene load (it cleans up assets nothing in the scene uses), so the button drew nothing while still taking clicks. The textures are now marked `HideAndDontSave` so they are not cleaned up, and if they are ever found destroyed they are refilled in place on the next frame (keeping the style's size and scaling).

## Camera frozen while the menu is open
Opening the menu freed the cursor, but the game kept reading the same mouse movement as camera look, so the camera turned with the cursor. A patch on `CharacterInput.Sample` now clears the game's `lookInput` while the menu is open, so the cursor moves and the camera stays. Nothing else is touched (clicks, keys and movement still work). Switch it off with `[General] FreezeCameraWhileMenuOpen = false`.

## Group air events
When the same air state is seen on most of the lobby at once (this scout plus at least two others, or every remote scout when there are only two, all off the ground for 8 s or more), the air checks are skipped for all of them: three scouts floating together with zero vertical speed, as in a real lobby log, is the game or the connection, not three cheaters. Code: `GroupAirEvent` in `Detection/HoverItems.cs`.

## Extra air reasons for other players
For other players only (never your own, so the Anti-Fling snap-back is unchanged), the movement checks also treat these as a reason to be off the ground: in the airport, passed out, carried or held by another scout or a condor, holding a glider, or standing on another scout (within 1.2 m sideways and 2.5 m above). Field names were checked against the game files. Code: `HasOtherAirReason` in `Detection/MovementDetection.cs`.

## Identity checks (log only)
`[Logging] IdentityChecks` (default on): a player who renames themselves mid-game (color tags ignored) or two players who report the same account each get one `IDENTITY` line in the lobby log. Nobody is flagged or kicked, and account ids are only compared in memory, never written to a log. Code: `Detection/IdentityWatch.cs`.

## Hover items

Scout's Initiative (and any other source of Low Gravity, Mass Super Jump or the Double Jump amulet effect) is detected from each remote player's synced effect list; that player is skipped by Airborne, Landing / Fall, Flight, Defying gravity, Walking on air, Super jump and the extra Landing check while the effect lasts and for 15 s after. **Glider and Parasol are built in:** a player carrying either one (hand, slot or backpack) is exempt from all the checks above and from the Anti-Fling snap-back, and for 10 s after the item is gone. Optional config `[Exemptions] HoverItemNames` (default empty): comma-separated words; a player carrying an item (hand, inventory slots or backpack) whose name contains one of them is exempt too. When one of those checks is about to flag, a `[Loadout]` line in LogOutput.log lists the player items and active effects so the exact name can be added. Code: `Detection/HoverItems.cs`.

## Airborne height

The Airborne flag is raised once, after 10 s in the air, and its banner is shown once like any other flag. The time in the text stays at the air time when it was flagged; only the height keeps following the scout in the history entry. When they come down the entry is finished with the highest point reached and the total air time, written to the lobby log and shown on the banner as "(landed)". Code: `Detection/AirborneReport.cs`.

## Colored names

Nicknames with color tags keep their colors on the banner and in the player list (Settings > Customize > Colored Player Names, config `[Customize] ColoredNames`). Logs, history and sorting always use the plain name. Only color tags are shown, and text is cut by visible letters so a tag is never left half-written. Code: `Utilities/NameText.cs`.

## Privacy
The lobby log (including the detailed lines, the STATE snapshots and the IDENTITY checks) contains names, actor numbers, positions, ping, items and effects, never account ids; the only id shown is the salted hash. The player-property list leaves out `UserID` and `ProductUserID`.


The mod still uses Steam ids internally; they are only hidden where text is written to the lobby log: `[Privacy] HideSteamIds` (default on) replaces them there with a short per-session tag such as `#a3f9c1` (same player, same tag, not reversible). A player without a nickname is shown as "Scout #actor", never by id. Code: `Utilities/Privacy.cs`.

## Mod scan

Photon does not tell a client which mods another player installed, so the scan reads what their game sends: RPC names the vanilla game does not define (named, with version, when the same mod is installed here; otherwise listed as an unidentified signal) and Photon player properties other than UserID / PlatformFamily / ProductUserID. A mod that sends nothing cannot be seen. Your own mods are read exactly from BepInEx. Shown by a small "Mods N" button next to each player name in the Lobby tab (opens a small page listing them), and written to the lobby log as `MODS` lines when something new is seen. It never adds danger points. Config `[Mod Scan] Enabled`. Code: `Detection/ModScanner.cs`.

### Handshake

With `[Mod Scan] ShareMyMods` on (default), your plugin list (names and versions only) is published in one Photon player property named "BSW". Players running BadScoutWatcher see it as an exact list on their Mods page; a mod seen sending data that is missing from the list is shown as "Not in their shared list". The list is a declaration and can be edited by its owner. Turn the setting off to keep your mod list private (others then see only what the network data reveals).

## Menu size

Customize -> Menu size (`[Customize] MenuSize`, 80%-160%) changes how large the menu windows are. The text size slider (language page) only changes the text.

## Languages

The "Language" button next to the mod name in the menu title opens a small page (scroll for all languages) that switches the menus and settings between English, Spanish, Portuguese, French, German, Russian, Turkish, Arabic, Chinese, Japanese and Korean (`[Customize] Language`, codes en/es/pt/fr/de/ru/tr/ar/zh/ja/ko). Flag descriptions, the warning banner and the logs stay English.

- Text lives in `Utilities/LanguageTables.cs`, keyed by the English text. A missing entry shows the English text, so a gap never breaks the menu.
- To fix or add a translation, edit the matching `case` block. Keep the `{0}`, `{1}` placeholders.
- Arabic is joined into connected letters and reversed for right-to-left reading by a small built-in shaper, because Unity's old GUI does not do it.
- Arabic, Chinese, Japanese and Korean use a font installed on the computer (Segoe UI, Microsoft YaHei, Yu Gothic, Malgun Gothic and similar). If none is found, those characters may show as empty boxes.
- The language page also has a **Text size** slider (100%-200%, `[Customize] TextScale`). Menu text and the room around it (buttons, rows, labels) grow together; the windows, the warning banner and the player overlay keep their size, so bigger text gets more room. Non-English languages are drawn in bold.
- The translations are machine-written and have not been checked by native speakers.

## Blacklist

Settings -> Blacklist has a player blacklist and a mod blacklist (`[Blacklist] Enabled`, on by default).

- **Players:** press *Blacklist* next to a player in Lobby Watch. A blacklisted player (matched by account id, not by name) is kicked as soon as they are in a lobby you host. They can be taken off the list in Settings -> Blacklist.
- **Mods:** add a mod name in Settings -> Blacklist, or press *Blacklist* next to a mod on a player's Mods page. A name matches any mod whose name contains it (ignoring case). A player who has a blacklisted mod is kicked while they have it. They are **not** added to the player blacklist, so once they remove the mod they can join again.
- **Hosting:** only the room host can remove players. As a client you only get a warning banner (and a log line). The host player themselves cannot be kicked.
- **Saved:** `BepInEx/config/BadScoutWatcher.blacklist.txt` keeps player names with their account ids (`P|id|name|date`) and mod names (`M|name`). The ids are stored in full there, because matching needs them; the lobby logs still hide them. Do not share that file.
- Mod detection depends on the mod scan: a mod is only seen if the player shares their list or sends network data (see Mod scan).

## Kick false flag at the ending scene
A scout kicking at the ending spot (x 16-23, z -373) was blocked and flagged "kicked while kick mode is off". The game's own kick-mode
check reads the default settings in the airport/ending area, so it can say "off" while the run has kick mode on. Now a kick is judged
only when the run's own value (RunSettings 10200, read with the bypass argument) is also off, and never during the ending cutscene
or inside the ending area. Kicks in the airport lobby with kick mode off are still blocked.

## Auto-kick missed cheaters
Lobby log showed players at 100% (spawn requests, self-warps, warping others) and PEAK-MX users at 0% that AutoKick never kicked:
one "High risk" flag alone did not satisfy any rule, and cheat-mod users have no flags at all. Now (host, AutoKick on):
- one High-risk direct cheat command (Spawn request to host, Self-warp, Puppeteer, host-only commands) that brings threat to AutoKickThreat kicks;
- players whose game shows a known cheat mod marker (Cherry, Atlas, PEAK-MX) are kicked within a second (config `[Host Rules] AutoKickCheatMods`, default true;
  PeakConsole/admin console is reported only). The kick is written as an AUTOKICK line.

## Kick and Ban are now separate
The game's host kick also bans the player from rejoining that lobby. Now:
- **Kick** button (Lobby page): only disconnects the player (Photon close), so they can rejoin. Logged as KICK.
- **Ban** button (new): the game's own kick, the player cannot rejoin this lobby. Logged as BAN.
- Config `[Host Rules] AutoKickAction` and `[Blacklist] Action`: "Ban" (default, the old behaviour) or "Kick", for auto-kick / cheat-mod kicks and for the blacklist.

## Mod names shown as letters (FA_S, FAbk ...)
These are Photon property keys of a mod that is not in the registry one by one. Keys that share a capital prefix are now grouped:
when 5+ registered keys start with the same prefix (e.g. "FA") and 90% belong to one mod, an unknown key with that prefix is shown as
that mod with "(guess)" (FA... -> True Final Ascent). Keys with no known prefix (ImCritter, ImTornado) still show the raw key.

## Full-threat flags
Timer change without being host, Self-warp, Spawn request to host (and the other network checks) already add 100%. Now "Host-only object"
and "Noclip" do too. Noclip is still a movement check, so it is held back during lag and the ending cutscene, and it does not auto-kick on its own.

## More blocked RPCs and shield-bypass flag
Blocked now (with the existing `[Security] BlockUnauthorizedRpcs`; never the host, a recent host, yourself, or the first 10 s after a join):
- Die / pass out / turn to stone / stick sent by someone other than that scout's own game (same rule as the Puppeteer check).
- Commands only a scout's own game sends about itself, sent for another scout: afflictions and statuses (SyncStatusesRPC, SyncAfflictionsRPC,
  SyncThornsRPC_Remote), crouch / jump / jetpack / rocket, character look (CharacterDied, CharacterPassedOut, SetCharacterIdle_RPC), held item
  and slots (EquipSlotRpc, RPC_InitHoldingItem, RefreshAllCharacterCarryWeightRPC, RPCRemoveItemFromSlot, RPC_SetInventory).
- Host-only commands from a non-host: RPC_SyncAscent, RPC_SyncRunSettings, RPC_WarpToSegment (plus the earlier kick / timer / force-win ones).
Not blocked: SyncInventoryRPC (the game sends it for someone else's backpack), and mod-made RPCs (use BlockUnidentifiedRpcs for those).
Shield bypass: when a teleport (WarpPlayerRPC) is dropped, the scout is watched for 4 s. If they still end up at the blocked destination
(moved 6 m or more, now within 3 m of it), the sender is flagged "RPC shield bypass" (High risk, +100, proof) and an RPC "SHIELD BYPASSED" line is logged.

## Original checks off by default
The five original checks (Item Flood, Airborne, Velocity, Teleport (original), Landing / Fall) are now disabled by default (`[Original Checks]`).
A config file that already exists keeps its saved values: delete `BepInEx/config/<the mod's .cfg>` or set them to false to match.

## Shared signals: one short trigger for all mods that use it (hover shows the full name)
When a network signal is used by several mods ("one of: A / B"), the Mods page now shows one row: a short name ("PeakStats / PeakStatsEx" ->
"PkSt/PkStEx") and a single Blacklist button. Pointing at one short name shows that mod's full name in its place (only that mod, not the whole
list); moving away shows the short name again. The button adds every mod behind the signal to the
mod blacklist (names under 4 letters are skipped), and "Unblacklist" removes them all. A player whose mod list contains any of them is then removed
by the blacklist action (`[Blacklist] Action`). Short names grow longer only when two mods in the same row would get the same short name.

## Long shared-signal rows: "+N more"
A shared signal with many mods no longer runs off the page. Only the short names that fit are shown; the rest are behind a "+N more" button. Pressing it lists every mod on that signal, one full name per line, and "Hide" closes it. Blacklist/Unblacklist on the row still covers all mods in the group, including the hidden ones. Single-mod rows are unchanged.

## More cheat-mod markers
Two more player properties are now treated as cheat-mod markers (found by reading the DLLs of the mods, never running them): `peak_admin_menu` (Peak Admin Menu) and `com.mister9982.cubex.nameColor.v1` (Cube X). They are reported, and they count for "kick cheat-mod users" like the other markers.
Mods that leave no signal of their own (GModTerminal, Item Browser, the SpongePEAK Cheats/Core/Lobby packages) or only use the game's own RPC names (PEAK AIO, Everything, Admin_menukz) cannot be named; they are caught by what they do (the RPC shield and the detectors).

## Host plugin list (PEAKLib.Core)
PEAKLib.Core makes the lobby host announce the GUID of every BepInEx plugin it has. BadScoutWatcher only listens: when the real host's announcement arrives, the host's Mods page shows that exact list (names where you have the same plugin installed, GUIDs otherwise). It never replaces a list a player shared through BadScoutWatcher, and it works only for the host. Nothing is sent from your side.

## Time of day change (Timer change without being host)
The rule only knew the run timer (`RPC_SyncTime`). The game also has a time-of-day command (`DayNightManager.RPCA_SyncTime`, day count and time) that only the host's game sends (every 5 s, inside an `IsMasterClient` check) and that has no sender check of its own. A cheat can use it to change the time for everyone. It is now covered like the run timer: flagged as "changed the time of day without being host" and, with `BlockUnauthorizedRpcs` on, dropped.

## Flag gap analysis (2.0.0)
Compared with the game's 258 `[PunRPC]` methods and with the RPCs the cheat mods use (Cube X, Atlas, Advanced Console, Console Unlocker, PEAK-MX, Admin menus). Newly blocked as host-only (the game sends each of them only from the host's own game): `RPCUpdateTimer`, `SetRopeToClients`, `RPCA_SpawnEruption`, `RPC_SyncLava`, `RPCA_ToggleWind`, `RPC_NewPlayerSpawn`, `RPC_MiniRunPlayerSpawn`, `BeginIslandLoadRPC`, `BeginAirportLoadRPC`.
Still open (need a closer look at who may send them): `InstantiateAndGrabRPC`, `RPC_SpawnResourceAtPosition`, `CreatePrefabRPC`, `RPCSpawn` (spawning), `RPC_ApplyStatusesFromFloatArray`, `RPCA_SetDead`, `RPCA_Zombify`, `RPC_SyncPetrify` (statuses on others), `ForceEveryPlayerDoneWithEndScreenRPC`, `RPCEndGame` (run control), and the fog / lava / tornado / bee / banana / flare / explosion commands.
