using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // Second half of Settings > Privacy and Rules (drawn right after DrawProtectionCategory): the Steam id scrambler, the custom name
        // and streamer mode. The log privacy settings and the log export are on the Logs page (LogsPage.cs).
        private static string? scrambleExceptionsInput;
        private static string? customNameInput;

        // Assembly names of the mods you have installed (what the scrambler's exception list matches), without BadScoutWatcher itself. Cached for a frame.
        private static System.Collections.Generic.List<string> pluginNamesCache = new System.Collections.Generic.List<string>();
        private static int pluginNamesFrame = -1;

        private static System.Collections.Generic.List<string> InstalledPluginAssemblyNames()
        {
            if (pluginNamesFrame == Time.frameCount) return pluginNamesCache;
            pluginNamesFrame = Time.frameCount;
            var names = new System.Collections.Generic.SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string own = typeof(BadScoutWatcherPlugin).Assembly.GetName().Name ?? string.Empty;
                foreach (BepInEx.PluginInfo info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                {
                    string? assemblyName = info.Instance != null ? info.Instance.GetType().Assembly.GetName().Name : null;
                    string fileName = string.IsNullOrEmpty(info.Location) ? string.Empty : Path.GetFileNameWithoutExtension(info.Location);
                    if (!string.IsNullOrEmpty(assemblyName) && !string.Equals(assemblyName, own, StringComparison.OrdinalIgnoreCase)) names.Add(assemblyName!);
                    if (fileName.Length > 0 && !string.Equals(fileName, own, StringComparison.OrdinalIgnoreCase)) names.Add(fileName);
                }
            }
            catch { }
            pluginNamesCache = names.ToList();
            return pluginNamesCache;
        }

        private void DrawPrivacyCategory()
        {
            // One "Privacy" box: the Steam id scrambler (Patches/IdShield.cs), the custom name (Patches/CustomName.cs) and streamer mode.
            DrawHeading(Tr("Privacy"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            bool scramble = DrawCustomToggle(ConfigScrambleIdsForMods != null && ConfigScrambleIdsForMods.Value, Tr("Steam ID scrambler"));
            if (ConfigScrambleIdsForMods != null) ConfigScrambleIdsForMods.Value = scramble;
            if (scramble && ConfigScrambleExceptions != null)
            {
                if (scrambleExceptionsInput == null) scrambleExceptionsInput = ConfigScrambleExceptions.Value;
                GUILayout.Space(4);
                GUILayout.Label(Tr("Mods that still get the real id (DLL names, separated by commas):"), MenuLabel);

                // Search results for the name being typed (the part after the last comma): the mods you have installed. Enter picks the one that is
                // spelled exactly like the text, or the only result; with several results nothing is picked, so you can choose. Picking saves at once.
                string typedText = scrambleExceptionsInput;
                int lastComma = Math.Max(typedText.LastIndexOf(','), typedText.LastIndexOf(';'));
                string typedPrefix = lastComma >= 0 ? typedText.Substring(0, lastComma + 1) : string.Empty;
                string typedPart = typedText.Substring(lastComma + 1).Trim();
                var listed = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in typedPrefix.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) listed.Add(entry.Trim());
                var scrambleMatches = new System.Collections.Generic.List<string>();
                if (typedPart.Length > 0)
                {
                    foreach (string installed in InstalledPluginAssemblyNames())
                        if (installed.IndexOf(typedPart, StringComparison.OrdinalIgnoreCase) >= 0 && !listed.Contains(installed)) scrambleMatches.Add(installed);
                    scrambleMatches.Sort((x, y) =>
                    {
                        int byStart = (y.StartsWith(typedPart, StringComparison.OrdinalIgnoreCase) ? 1 : 0) - (x.StartsWith(typedPart, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                        return byStart != 0 ? byStart : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                    });
                }
                string? scramblePick = null;
                foreach (string m in scrambleMatches) if (string.Equals(m, typedPart, StringComparison.OrdinalIgnoreCase)) scramblePick = m;
                if (scramblePick == null && scrambleMatches.Count == 1) scramblePick = scrambleMatches[0];

                Event scrambleEvent = Event.current;
                bool scrambleEnter = scrambleEvent.type == EventType.KeyDown && (scrambleEvent.keyCode == KeyCode.Return || scrambleEvent.keyCode == KeyCode.KeypadEnter)
                                     && GUI.GetNameOfFocusedControl() == "BSWScrambleField";
                GUILayout.BeginHorizontal();
                GUI.SetNextControlName("BSWScrambleField");
                scrambleExceptionsInput = TrackedTextField(scrambleExceptionsInput, 200, MenuField, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(22f)));
                bool scrambleSave = GUILayout.Button(Tr("Save"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f)));
                GUILayout.EndHorizontal();

                string? scrambleClicked = null;
                if (typedPart.Length > 0)
                {
                    if (scrambleMatches.Count == 0) GUILayout.Label(Tr("No installed mod matches that name."), MenuLabel);
                    int shown = Math.Min(scrambleMatches.Count, 6);
                    for (int i = 0; i < shown; i++)
                        if (GUILayout.Button((string.Equals(scrambleMatches[i], scramblePick, StringComparison.Ordinal) ? "> " : "+ ") + scrambleMatches[i], flatButtonStyle ?? GUI.skin.button, GUILayout.MinHeight(Sz(20f))))
                            scrambleClicked = scrambleMatches[i];
                    if (scrambleMatches.Count > shown) GUILayout.Label(Tr("{0} more results", scrambleMatches.Count - shown), MenuLabel);
                }

                string? chosen = scrambleClicked;
                if (chosen == null && scrambleEnter)
                {
                    scrambleEvent.Use();
                    if (scramblePick != null) chosen = scramblePick;
                    else if (scrambleMatches.Count == 0) scrambleSave = true;
                }
                if (chosen != null)
                {
                    scrambleExceptionsInput = (typedPrefix.TrimEnd().Length > 0 ? typedPrefix.TrimEnd() + " " : string.Empty) + chosen;
                    ConfigScrambleExceptions.Value = scrambleExceptionsInput;
                }
                else if (scrambleSave)
                {
                    scrambleExceptionsInput = scrambleExceptionsInput.Trim();
                    ConfigScrambleExceptions.Value = scrambleExceptionsInput;
                }
                GUILayout.Label(Tr("Mods in BepInEx/plugins that read a player's Steam id get a fake number instead. The game and BadScoutWatcher always get the real id. It is not a lock: a mod can still ask Steam directly."), MenuLabel);
            }

            GUILayout.Space(3);
            bool customName = DrawCustomToggle(ConfigCustomNameEnabled != null && ConfigCustomNameEnabled.Value, Tr("Custom name"));
            if (ConfigCustomNameEnabled != null) ConfigCustomNameEnabled.Value = customName;
            if (customName && ConfigCustomName != null)
            {
                if (customNameInput == null) customNameInput = ConfigCustomName.Value;
                GUILayout.Space(4);
                GUILayout.Label(Tr("Name shown to other players:"), MenuLabel);
                GUILayout.BeginHorizontal();
                customNameInput = TrackedTextField(customNameInput, 32, MenuField, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(22f)));
                if (GUILayout.Button(Tr("Save"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(60f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f))))
                {
                    customNameInput = CustomName.Clean(customNameInput);
                    ConfigCustomName.Value = customNameInput;
                }
                if (GUILayout.Button(Tr("Random"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(70f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(22f))))
                {
                    customNameInput = CustomName.RandomName();
                    ConfigCustomName.Value = customNameInput;
                }
                GUILayout.EndHorizontal();
                GUILayout.Label(Tr("Other players and every mod see this name instead of your Steam name, also right away in a lobby you are already in. Formatting tags are removed and the name is cut at 32 characters. Leave it empty to keep your own name."), MenuLabel);
            }

            GUILayout.Space(3);
            bool streamer = DrawCustomToggle(ConfigStreamerMode != null && ConfigStreamerMode.Value, Tr("Streamer mode"));
            if (ConfigStreamerMode != null) ConfigStreamerMode.Value = streamer;
            GUILayout.Label(Tr("Lobby Watch, the warning banner, the player list and the mods page show \"Player 3\" or \"You\" instead of names, and the log viewer is hidden. The game's own screens do not change."), MenuLabel);
            GUILayout.EndVertical();
        }
    }
}
