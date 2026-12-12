# Changelog

# 2.0.2
## Colors

- Color effects in the Color Picker (the effect buttons sit right under the lists, above the picker): pick a color, then choose None or Color cycle (the color runs through the rainbow), and for the lines and bars also Rainbow wave (a rainbow that moves along them), with a speed slider. They are available for the Menu top line, the banner (background, title, detail, accent bar), the overlay (background, names, accent line) and the Launcher button. The menu background and boxes have no effect. Off by default; each effect and its speed are config entries (for example TopLineEffect, BannerAccentBarEffect, OverlayAccentLineEffect, ButtonEffect).
- The launcher box in the top-right corner now has rounded corners, with the same roundness as the menu.
- Two new colors in the Color Picker (Settings > Customize): Menu top line (the line along the top edge of the menu, the language page and the mods page; also the line on the launcher box) and Launcher button (the small box in the top-right corner, TopLineColor in the UI Theme config and ButtonColor in the Launcher config). The launcher box gets a little lighter under the mouse, and its text turns dark on a light color.

## Steam check

- Added a Steam check for Windows: when the game starts and Steam is not running, a message box says so and offers to start Steam (Yes starts Steam and the game continues by itself as soon as Steam is ready, No continues). PEAK freezes on a white screen after the studio logos when it is started without Steam, which can happen when a launcher (for example Vortex / the Nexus launcher) does not start Steam. Nothing is started without a Yes. The check is on by default for installs in the game folder (Nexus / Vortex and manual installs) and off for Thunderstore mod managers (r2modman, Thunderstore app, Gale), which start Steam themselves; WarnWhenSteamIsClosed in the General config (also on the Config page) turns it on or off. It is skipped under Proton, where the Steam client cannot be seen from the game.

## Config

- Added a built-in config editor: a Config button next to Language, shown on the Color & Settings pages. It opens a page inside the menu, like the other Color & Settings categories, with one category button per config section of this mod, in one row that slides sideways (arrow buttons or the mouse wheel) so many sections fit (switches, sliders and number fields, text, choices and keys), each entry with its own Reset button (greyed out while it has the default value) and a Reset category button that restores the whole category after a second press within two seconds (otherwise it cancels itself). Press Config again to go back. Every change is saved to the config file right away and works like a change made in ModConfig. Colors are still edited in the Color Picker.

- The category buttons of Color & Settings and of the config page have two layouts, chosen with the button at the right end of the row (saved separately for each page: SettingsCategoriesAsList and ConfigPageCategoriesAsList in the Customize config, so switching one does not change the other). Color & Settings starts as a list and the config page as a sideways row.: one row that slides sideways (arrow buttons or the mouse wheel), or a list. In list mode a bar shows the current category; clicking it opens every category from top to bottom in a list that floats over the page (it does not push the page down), the list vanishes when a category is chosen, and the bar opens it again. A click anywhere outside the list, or the Escape key, also closes it (the same for the lobby list on the Logs page and the color lists).

- The Color Picker's "what to color" choice is now one row per category (Menu, Banner, Overlay, Launcher): the name, a bar that opens a list of that category's colors floating over the page, a Reset button for the chosen color and a Reset all button for every color of the category (it needs a second press within two seconds). A choice with only two options (or one) shows its buttons next to each other instead of a list, and the Launcher row has just its button and Reset. The single reset button below the color picker is gone. A button next to "Color Picker" switches between this and a simple layout (ColorPickerSimpleLayout in the Customize config, the simple one is the default): one list for the category, one list for the color inside it, and two buttons at the right, Reset selected and Reset all (every color).

- Corner roundness can now be set separately for the main UI, the banner, the overlay and the launcher button: the Corner Roundness slider on Customize has a list above it to choose which one it changes (config: UI Theme / CornerRadius, BannerCornerRadius, OverlayCornerRadius, LauncherCornerRadius). The banner and the overlay have rounded corners for the first time (both start at 0, square, as before); their accent bar and line stay inside the corners. The launcher button used to follow the main UI roundness and now has its own (starts at 0, square). A Reset all button next to the list puts all four back to their defaults (main UI 8, the others 0), and the Reset next to the slider resets only the chosen one.
- The Color Picker's hue wheel is now a hue ring with the saturation / brightness shape inside it: a square by default, or a triangle (white top-left, black bottom-left, the pure hue at the right). A Triangle / Square button next to the "Editing" line switches the shape (ColorPickerTriangle in the Customize config). Dragging keeps moving whatever you grabbed, the ring or the shape, even if the pointer leaves it.
- The Color Picker can show a grid of ready-made color swatches (a gray column and ten hues, from light tints to dark shades) instead of the hue wheel and its color field (the sliders and the hex box stay): a Swatches / Picker button at the right of the "Editing" line switches between them (ColorSwatches in the Customize config, the wheel is the default). A swatch keeps the opacity of the color it replaces.
- The color "Menu boxes / bubbles" is now called "Page background" in the Color Picker, and the "Box / bubble" opacity is called "Page background" too.
- Fixed: a dropdown list left open stayed floating in the wrong place when you scrolled the page; the lists now close when the page scrolls.
- Customize page spacing: less space between Corner Roundness and Opacity, more space between Opacity and the Color Picker.
- Corner Roundness: the value ("8 px") is now shown next to the slider, like the opacity values, instead of in the title.
- Keybinds: every key now has a Clear and a Reset button (Reset puts the default back: F2 for the menu, ] for the banner, [ for the overlay, no key for the launcher box), and the names are shorter (Menu, Banner, Overlay, Launcher). The menu key can only be cleared while the launcher box is on, so you cannot lock yourself out.
- New default keys: ] turns the banner on/off and [ turns the overlay on/off. Existing configs keep the keys they already saved (None until you change it or press Reset).
- General: a Reset button at the top right puts the five switches (Open on Startup, Show Warning Banner, Show Player Overlay, Show Launcher Button, Colored Player Names) back to their defaults; it does nothing else.
- Blacklist: the player blacklist and the mod blacklist can now be switched on and off separately (each has its own switch in its section; the old single "Blacklist" group at the top is gone; new config entries Blacklist / PlayersEnabled and ModsEnabled; if you had turned the old Blacklist / Enabled off, both are switched off once). New "Player name or Steam ID" box in the player blacklist: paste a Steam ID to block someone who is not in the lobby, or type the name of a player who is. A name is only looked up among the players in the lobby and is saved as that player's account id, so a different person with the same name is never kicked; if two players share the name, nothing is added and you are told to use the Blacklist button in Lobby Watch or their Steam ID.
- Blacklist: new "Recent players" list in the player blacklist: everyone you met in this game session (this and earlier lobbies, newest first, up to 50), each with a Blacklist / Unblacklist button that saves them by account id. The list is only kept in memory, so the ids of the people you meet are never written to a file; it is empty again after the game restarts.
- Blacklist: the Mod name box now shows search results while you type: the known mods (your mods, the known-mods registry and the mods seen on the players in the lobby) that contain the text, up to 6, click one to blacklist it. One row per mod: spellings such as Cube X / Cube-X / CubeX are one row (picking it blacklists all of them), and shared signals ("one of: A / B") are split into the single mods. Enter (or Add) picks the result that is spelled exactly like the text, or the only result if there is just one; with no results it adds the typed text as before, and with several results and no exact match it does nothing so you can choose.
- Mod scan: the Photon player-property keys of the mods you have installed are now read from their DLLs in the background after the game starts (data only, nothing is loaded or run; uses the Mono.Cecil reader that BepInEx ships), so a player who has a mod you installed is recognized by it even when its keys are not in the registry file; the registry file always wins. The keys are also written to BepInEx/config/BadScoutWatcher.LearnedMods.txt in the registry format, ready to copy into a release's KnownMods file. The scan also reads keys used with Dictionary<object, object> calls and lookups (ContainsKey / TryGetValue), picks the key and not the value in `new Hashtable { [key] = "1.0.1" }`, and follows helper methods such as Advertise(string propertyKey, ...) to the constant passed to them (how mods merged into one DLL set their keys). New project reference: Mono.Cecil.dll from BepInEx/core (Copy Local off).
- Mod scan: the RPC names of your installed mods are written to BadScoutWatcher.LearnedMods.txt too, and every signal that is new to the registry (property keys and RPC names, only the ones not in it yet) is appended to BepInEx/config/BadScoutWatcher.KnownMods.txt by itself (config Mod Scan / LearnFromInstalledMods, on by default; existing lines are never changed or removed; nothing leaves your PC). The registry files are now all loaded and merged (the one shipped next to the DLL first, then the one in the config folder, whose lines win), so a small config file no longer replaces the shipped registry.
- tools/peak_mod_registry.py: same two fixes as the in-game scan: the key and not the value is taken from `new Hashtable { [key] = "1.0.1" }`, and helper methods that set a key they are given (Advertise(propertyKey, ...)) are followed to the constant passed to them; also Dictionary<object, object> calls and key lookups. Run it again to refresh the registry.
- Privacy: the "Mods that still get the real id" box of the Steam ID scrambler has search results now: type a name (the part after the last comma) and the installed mods that contain it are listed, click one to add it (saved at once). Enter picks the one that is spelled exactly like the text, or the only result; with several results nothing is picked, and with no result Enter saves the text as before.
- Lists: the + and - in front of a list's name are now a down arrow (closed) and an up arrow (open).
- The Language button now opens a list right under it (the language names in their own fonts) instead of a separate window; it closes when you choose a language, press Escape, click elsewhere or change page. The Text size slider moved from the Language page to General, with a value box and a Reset button that greys out at 100%.
- Dropdown lists open upward when there is no room below them.
- Opacity: the name next to the slider is gone (the list above already shows which opacity you are editing), so the slider is wider.
- "Menu size" is now "UI size": a list (Main UI, Banner, Overlay, Launcher button) with one slider, a Reset button and a Reset all button, like Corner Roundness. The banner, overlay and launcher box can now be made bigger or smaller (80% - 160%); new config entries Customize / BannerSize, OverlaySize and LauncherSize. Main UI keeps the old MenuSize setting.
- The buttons and tabs of the menu have their own color now (Color Picker: Menu / Buttons, UI Theme / ButtonColor in the config). Before, they were made from the box / bubble color, so changing the page boxes recolored every button too; now the page background only colors the page boxes. The default look is unchanged; if you had changed the boxes color before, the buttons go back to the default until you pick a button color.
- New color in the Color Picker: Lists (UI Theme / ListColor in the config) - the color of the list bars, the highlighted category button and the other highlighted buttons in the menu. It sits in the Menu group of the picker ("Lists"); the text on it turns light when you pick a dark color.
- The Opacity settings moved from their own category to the Customize page, and the six sliders are now one list plus a single slider for the chosen entry. The Opacity category is gone from the list (so Customize, Blacklist and Logs each moved up one place); the settings and their config keys are unchanged. Next to the list is a Reset all button that puts every opacity back to its default (the slider's own Reset still resets just the chosen one).
- Added a search bar on the Color & Settings pages and the Config page (and only there). It searches both: matching Color & Settings settings are listed first and matching config entries below them, whichever page you are on. Clicking a result opens its page and category, scrolls to the setting and outlines it with a pulsing highlight for a few seconds. The clear button (x) empties the field. While you type in it, the overlay and launcher hotkeys stay quiet.

## Logs

- On the Logs page the lobby dates are no longer a block of buttons: a bar shows the chosen lobby and opens a list of all lobbies that floats over the page and vanishes when one is chosen.

## Fixes

- A text field (search, hex color, number and text boxes, custom name, blacklist) no longer keeps taking the keyboard after you click somewhere else: a click anywhere outside a field, or the Escape key, ends typing.
- The highlighted category button and the highlighted chips had corners that looked cut off or stepped (the rounded texture and the button border used different radii). They now use the same radius as the other buttons.

## Languages

- The Config button and page, and the search bar, are translated into the 10 other menu languages.

# 2.0.1
## Privacy

- Added an optional Steam ID scrambler (ScrambleSteamIdsForMods in the Privacy config or in Settings > Privacy and Rules, off by default): when another mod (a DLL in BepInEx/plugins) reads a player's Photon user id, it gets a fake Steam-style number instead. The game, Photon and BadScoutWatcher always get the real id, and ScrambleExceptions lists mods that still need it. It is not a lock: a mod can still ask Steam directly or read the id by reflection.

- Added an optional Custom name (UseCustomName and CustomName in the Privacy config, or Settings > Privacy and Rules, off by default): other players and mods see the name you choose instead of your Steam name. Formatting tags are removed, the name is cut at 32 characters, and a Random button makes one for you. The change also applies right away in a lobby you are already in, and turning it off brings your own name back.

- Added Streamer mode (Privacy and Rules page, StreamerMode in the Privacy config, off by default): Lobby Watch, the warning banner, the player list and the mods page show "Player 3" or "You" instead of player names, and the log viewer is hidden. The game's own screens are not changed.

- The Protection Rules page in Settings is now called Privacy and Rules. It keeps RPC Shield and Anti-Fling Guard and has a new Privacy category with the Steam ID scrambler, Custom name and Streamer mode.

## Logs

- Lobby logs are now cleaned when they are written: your Windows user name in file paths, IP addresses and account ids are removed (CleanLogs in the Privacy config or on the Logs page, on by default). Player names stay.

- Added log retention (KeepLogDays in the Logging config or on the Logs page, 7 days by default, Forever keeps everything): lobby log folders older than the chosen number of days are deleted. Only this mod's own LobbyLog folders and log files are touched.

- Added a shareable log export (Export copy on the Logs page, next to Open folder): a cleaned copy of a lobby's logs is saved in BepInEx/BSWLobbyLogs/Shared. Player names are not removed from the copy.

- The Lobby logs box and the Log privacy options (log cleaning and retention) are now on the Logs page.

## Mod scan

- The host's plugin list (PEAKLib.Core) now shows mod names instead of plugin ids when the registry knows the id. The registry file got a new line type, "guid: plugin id = Mod name", and tools/peak_mod_registry.py now writes those lines by reading each mod's BepInPlugin attribute. The built-in registry now ships with about 1,500 plugin ids.

- A known cheat or admin-console mod (Cube X, PEAK-MX, Peak Admin Menu, PeakConsole, Transform, EnemyControl and others) in the host's plugin list is now reported with a notice and a log line. Information only: nobody is kicked for it.

## Languages

- The Privacy and Logs pages are translated into the 10 other menu languages (Spanish, Portuguese, French, German, Russian, Turkish, Arabic, Chinese, Japanese, Korean).

# 2.0.0
## Extra detectors (from SummitWatch by Java)

- Added 17 extra detectors (movement, flight, speed, teleport, noclip, stamina, hunger, cold/heat, force spam, voice and more). Each has its own switch in Settings > Extra Detectors, with Enable all / Disable all.

- Added 8 network rules: Puppeteer, Forced mute, Forced run end, Kick without being host, Timer change without being host, Impossible push, Self-warp and Spawn request.

- Added Below the map, Host-only object (ghost ball, petrified scout and the world hazards a cheater can spawn: eruption, waterfall, tornado spawner, frame beacon) and a slow item-spam rule. The hazard name is read from the spawn message itself, so it is flagged even when your game cannot load it.

- Flags that only a cheater can cause now go straight to 100% threat (host-only objects, Noclip, spawn-in-hand requests and similar).

- The original BadScoutWatcher checks are now off by default.

- Extra detector flags are worth 5 or 15 points, except Cold/heat, Hunger, Stamina and Replayed clip, which are worth 10.

- Repeat flags of the same check on the same player wait 5 s (strong and proof checks) or 20 s (all others).

## RPC Shield

- Unauthorized RPCs are now blocked, not only flagged: kicks, warps, spawn-in-hand, pushes, puppeteering (die, pass out, petrify, stick), host-only commands and commands on scouts the sender doesn't control. Anything from you, the host or a recent host is never blocked.

- The hook runs first, so another mod can no longer hide an RPC from it.

- New flag "RPC shield bypass" when a blocked teleport still happened.

- Optional setting to also block unidentified signals (off by default).

- Timer change without being host now also covers the time of day, and nine more host-only commands are blocked from non-hosts (run timer update, rope sync, eruptions, lava, wind, player spawns, island load, airport load).

## UI

- Settings are now split into categories: General, Keybinds, Protection Rules, Extra Detectors, Opacity, Customize, Blacklist and Logs. The category buttons wrap to fit long translated names.

- New Opacity category with sliders (each with a Reset button) for banner background, banner text, overlay background, overlay text, menu background and box / bubble.

- Revamped menu, overlay and banner look (UI styles, player overlay and window rebuilt).

- Blacklist has its own category and page (flagged players saved between games; the blacklist can Kick or Ban).

- Languages: the menu is translated into 11 languages (English, Spanish, Portuguese, French, German, Russian, Turkish, Arabic, Chinese, Japanese, Korean). Pick one in Customize. Logs and flag descriptions stay in English.

- UI resizer: Menu size (0.8x to 1.6x) and Text size (1x to 2x) sliders in Customize. The windows grow with the text.

- Keybinds category: menu key (F2 by default), plus new keys to toggle the player overlay and the warning banner.

- Color Picker: more colors to edit (menu background and boxes, banner background / title / detail / accent bar, overlay background / names / accent line).

- Extra Detectors page: Enable all, Disable all and Test banner buttons.

- Player overlay: an always-on list of players with their danger score on the left and name on the right. Drag it while the menu is open; the position is saved. It has an on/off toggle.

- Warning banner: revamped, with its own on/off toggle, its own colors and opacity.

- Colored names: nicknames with color markup show in their colors on the banner and player list. A switch in Customize turns it off. Logs always use plain names.

- Launcher button: a small "BSW" box in the top-right corner that opens the menu when clicked. Drag it to move it (the position is saved) and press "Reset launcher position" in Settings > General to put it back. Turn it on or off in Settings > General, or with an optional key in Settings > Keybinds.

- Close button (X) in the top-right corner of the menu. The version and menu key hint moved to the bottom of the menu.

- Platform icon (PC, PlayStation, Xbox, Switch, Mac, Linux) next to each player's name on the Lobby Watch page, from the platform every player reports.

- Mods page: rows with many mods use short names with hover and a "+N more" expansion.

## Kick and Ban

- Kick and Ban are now two separate buttons. Kick is the soft kick; Ban uses the game's ban, which stops the player rejoining.

- Auto-kick and the blacklist can each be set to Kick or Ban in the config.

- Auto-kick now also removes players with a single 100% flag and players using a cheat mod.

- Fixed a false "kick while kick mode is off" flag at the ending scene and credits.

- Fixed the kick-mode check never reading the lobby's real kick setting, so kicks by players without kick mode (for example PeakKick) were allowed. Such kicks are flagged and dropped, and a log line is written if the setting cannot be read.

## Mod detector

- Added a known-mods registry (BadScoutWatcher.KnownMods.txt) built from thousands of mod DLLs. It names mods that you don't have installed, by their RPCs and player properties.

- When several mods share one signal, it is one row with short names (for example PkSt / PkStEx). Hover a short name to see that mod's full name. Rows that are too long get a "+N more" button that lists every mod. Blacklisting the row blacklists all of them with their full names.

- Added cheat-mod markers: Cherry, Atlas, PEAK-MX, Peak Admin Menu, Cube X and Advanced Console. They are listed on the Mods page and count for "kick cheat-mod users".

- Mod property names (for example ImCritter.Mod) are now shown as mods, not as unidentified signals.

- When the host has PEAKLib.Core, the host's exact plugin list is shown on the host's Mods page.

## Fewer false flags

- Ending cutscene and credits no longer trigger air checks.

- Dead (ghost), spectating and knocked-out scouts are no longer flagged for movement.

- Cold/heat: huddling (within 3.2 m of another scout), lit lanterns, stoves, geysers and hot springs, and items that remove cold or heat (Heat Pack, Cure-All, Scout's Tenacity, Napberry, Blowgun) are no longer flagged. Weather and campfires that affect several players at once are skipped.

- Force spam: several players pushing the same scout at the same moment (a game event) is no longer flagged, and dead scouts can't shove.

- Teleport spikes over 40 m no longer give a huge Airborne flag, and the Airborne number now shows the real threshold.

## Lobby log

- Detailed lobby log with SKIP, EVIDENCE, LAG and item-trace lines.

- Each lobby now gets its own folder in BepInEx/BSWLobbyLogs (for example "LobbyLog 2026-11-15_12-45") with BSWLogs.log (the lobby log), UnityLogs.log (Unity errors and Photon/RPC messages) and BepInExLogs.log (what BepInEx logged during the lobby). Steam account numbers are removed from all three. The last two can be switched off with LogUnityMessages and LogBepInExMessages.

- New Settings > Logs page: read the lobby logs inside the game. Pick one of the newest 6 lobbies and one of its three logs, see the last lines, refresh, or open the folder.

- A LOBBY RESULT block at the end of each lobby log with CLEAN / FLAGGED / LIKELY CHEATING for every player.

## Fixes

- One failing step in the update loop can no longer stop the hotkeys, overlay or banners. The error is logged once.

- Compatible with the game update that changed WarpPlayerRPC.

- Fixed the Mods button disappearing when a game starts, and the camera freezing while the menu is open.

- Added the Ban button to every language, and a Requirements section in the README (BepInExPack PEAK, ModConfig).

## 1.1.3

- Adding opacity for Boxes / Bubbles.

- Fixed Corner Roundness.

- Fixed some UI and Text.

- And some changes.

## 1.1.2
- Adding the lobby logs, you can now view flags and the history of the lobbies in a folder called BadScoutWatcherLobbyLogs.

## 1.1.1
- Fixing the mute button and some optimizations.

## 1.1.0
- Added coloring wheel, item flood, anti-fling, sync, banner, and player voice mute fixes.

## 1.0.4
- Delete or stop item spamming under testing in this version.

## 1.0.3
- Fixed the text clipping. The banner now has more vertical padding and extra height around its measured text, and button padding is smaller so labels fit inside fixed-height buttons.

## 1.0.2
- Updated the item-spam rapid-drop interval to 300 ms. The existing threshold of more than four drops within one second remains unchanged.

## 1.0.1
I found and fixed several sync hazards, then built BadScoutWatcher 1.0.1.

- The RPC Shield now warns about high RPC rates without dropping valid game RPCs, which could interrupt movement or spectating updates.
- Clients no longer warp remote character copies locally, and disabling Anti-Fling no longer writes a cached position back onto a replicated character.
- Remote recovery now requires a suspected fling. Stable, near-ground packets that incorrectly report "not grounded" are treated as ground contact after 0.75 seconds.

The existing BepInEx log showed no RPC drops or movement-detector errors, so I can't confirm those caused the freeze. It did show implausible height readings, including about 5,004 m. I also couldn't verify Alpine Extended's blizzard behavior directly; its wind may still trigger a speed warning because the mod has no weather-state integration.