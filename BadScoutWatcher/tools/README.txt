tools/peak_mod_registry.py  (NOT part of the mod; it is never loaded by the game)

Builds the known-mods registry from Thunderstore. Run it on your PC when you want a fresh list:

    py -m pip install dnfile
    py peak_mod_registry.py --out peak_registry

It downloads the public package list and each mod's latest zip (only plain GET requests to thunderstore.io), reads the DLLs
as data only (never loaded or run), and writes peak_registry/registry.txt and report.txt.

Copy registry.txt to  BepInEx/config/BadScoutWatcher.KnownMods.txt  (or next to BadScoutWatcher.dll) and restart the game.
Lines look like  "rpc: GetHostPluginsRPC = PEAKLib"  or  "prop: peaksentinel.version = Peak Sentinel".
A name used by several mods is written as "= ambiguous"; the mod scanner then shows it as "used by several mods".
