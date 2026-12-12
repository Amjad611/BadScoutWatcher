using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // Settings > Logs: read the lobby logs without leaving the game. The files are the ones LobbyLogger / UnityLogCapture write into
        // BepInEx/BSWLobbyLogs/LobbyLog <date>_<time>/ (BSWLogs.log, UnityLogs.log, BepInExLogs.log).
        private static readonly string[] LogFileNames = { "BSWLogs.log", "UnityLogs.log", "BepInExLogs.log" };
        private const int LogMaxLines = 150;        // last lines shown
        private const int LogMaxChars = 9000;       // IMGUI cannot draw one label with more text than this (mesh limit)
        private const int LogReadBytes = 96 * 1024; // only the end of the file is read, so a big log stays cheap

        private static string[] logFolders = new string[0];
        private static int logFolderIndex;
        private static int logFileIndex;
        private static string logText = "";
        private static int logShownLines;
        private static float logNextRefresh;
        private static GUIStyle? logTextStyle;
        private static GUIStyle? logTextSource;
        private static readonly int[] KeepLogDayChoices = { 0, 1, 3, 7, 30 };
        private static string exportStatus = "";
        private static string? exportFolder;
        private const int LogListWindowId = 8895;
        private const int LogListMaxEntries = 60;
        private static bool logListClosePending; // a click outside the list: close it at the next Layout event
        private static bool logListOpen;          // the lobby list (a window over the page) is open
        private static Vector2 logListAnchor;     // screen position of the bottom-left corner of the bar, from the last repaint
        private static float logListWidth;
        private static Vector2 logListScroll;
        private static int logListPicked = -1;    // lobby chosen in the list window, applied at the start of the next draw

        private void DrawLogsCategory()
        {
            DrawHeading(Tr("Lobby logs"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);

            if (Time.realtimeSinceStartup >= logNextRefresh) RefreshLogs(false);
            if (logListPicked >= 0)
            {
                if (logListPicked < logFolders.Length && logListPicked != logFolderIndex) { logFolderIndex = logListPicked; RefreshLogs(true); }
                logListPicked = -1;
            }

            if (logFolders.Length == 0)
            {
                GUILayout.Label(Tr("No lobby logs yet. A log is created when you join a lobby."), MenuLabel);
            }
            else
            {
                GUILayout.Label(Tr("Lobby:"), MenuLabel);
                // The chosen lobby is shown on a bar; clicking it opens the list of all lobbies as a window over the page (DrawLogListWindow).
                string currentLobby = Path.GetFileName(logFolders[Mathf.Clamp(logFolderIndex, 0, logFolders.Length - 1)]).Replace("LobbyLog ", "");
                if (GUILayout.Button((logListOpen ? "\u25B2 " : "\u25BC ") + currentLobby, chipActiveStyle ?? GUI.skin.button, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                    logListOpen = !logListOpen;
                if (Event.current.type == EventType.Repaint)
                {
                    Rect bar = GUILayoutUtility.GetLastRect();
                    logListAnchor = GUIUtility.GUIToScreenPoint(new Vector2(bar.x, bar.yMax));
                    logListWidth = bar.width;
                }

                GUILayout.Space(4);
                string[] fileNames = { Tr("Lobby log"), Tr("Unity log"), Tr("BepInEx log") };
                int fileClick = DrawChipFlow(fileNames, logFileIndex, windowRect.width - 90f, 3);
                if (fileClick >= 0 && fileClick != logFileIndex) { logFileIndex = fileClick; RefreshLogs(true); }
            }

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Tr("Refresh"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(80f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                RefreshLogs(true);
            if (GUILayout.Button(Tr("Open folder"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(100f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                OpenLogFolder();
            if (logFolders.Length > 0 && GUILayout.Button(Tr("Export copy"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(100f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                ExportLobbyLog(logFolders[Mathf.Clamp(logFolderIndex, 0, logFolders.Length - 1)]);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            SearchMark("Refresh");
            SearchMark("Open folder");
            SearchMark("Export copy");
            if (exportStatus.Length > 0)
            {
                GUILayout.Space(2);
                GUILayout.BeginHorizontal();
                if (exportFolder != null && GUILayout.Button(Tr("Open shared folder"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(150f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                    OpenFolder(LogExport.SharedDirectory);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Label(exportStatus, LogTextStyle());
            }
            if (logFolders.Length > 0)
                GUILayout.Label(Tr("Export copy makes a cleaned copy of the lobby chosen above in BSWLobbyLogs/Shared: your Windows user name, IP addresses and account ids are removed, player names are not."), MenuLabel);
            GUILayout.EndVertical();

            if (logFolders.Length > 0) DrawLogViewer();
            DrawLogPrivacy();
        }

        // The list of lobbies (Logs page), drawn as a window over the page so it does not push anything down. Called from OnGUI.
        private void DrawLogListWindow()
        {
            if (logListClosePending && Event.current.type == EventType.Layout) { logListClosePending = false; logListOpen = false; }
            bool onLogs = currentPage == 1 && settingsCategory == 6 && logFolders.Length > 0;
            if (!onLogs) { logListOpen = false; return; }
            if (!logListOpen || logListWidth < 1f) return;
            int count = Mathf.Min(logFolders.Length, LogListMaxEntries);
            float height = Mathf.Min(count * (Sz(24f) + 3f) + Sz(16f), Sz(220f));
            Rect rect = new Rect(logListAnchor.x, logListAnchor.y + 2f, logListWidth, height);
            rect.height = Mathf.Max(Sz(60f), Mathf.Min(rect.height, Screen.height - rect.y - 4f));

            // A click outside the list (the bar above it opens and closes it itself) closes it; the click still goes on.
            if (EscapePressed()) logListClosePending = true;
            else if (MousePressed(out Vector2 click) && !rect.Contains(click))
            {
                Rect bar = new Rect(logListAnchor.x, logListAnchor.y - Sz(30f), logListWidth, Sz(30f));
                if (!bar.Contains(click)) logListClosePending = true;
            }
            GUI.Window(LogListWindowId, rect, DrawLogListContent, GUIContent.none, windowStyle ?? GUI.skin.window);
            GUI.BringWindowToFront(LogListWindowId);
        }

        private static void DrawLogListContent(int windowId)
        {
            int count = Mathf.Min(logFolders.Length, LogListMaxEntries);
            logListScroll = GUILayout.BeginScrollView(logListScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            for (int i = 0; i < count; i++)
            {
                GUIStyle style = (i == logFolderIndex ? chipActiveStyle : chipStyle) ?? GUI.skin.button;
                if (GUILayout.Button(Path.GetFileName(logFolders[i]).Replace("LobbyLog ", ""), style, GUILayout.ExpandWidth(true), GUILayout.MinHeight(Sz(24f))))
                {
                    logListPicked = i;
                    logListOpen = false; // the list vanishes once a lobby is chosen
                }
            }
            GUILayout.EndScrollView();
        }

        private void DrawLogViewer()
        {
            DrawHeading(Tr("Showing the last {0} line(s)", logShownLines));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            if (StreamerOn)
                GUILayout.Label(Tr("Hidden while streamer mode is on."), MenuLabel);
            else if (logText.Length == 0)
                GUILayout.Label(logFileIndex == 0 ? Tr("This log is empty.") : Tr("This log was not written (it can be switched off in the config)."), MenuLabel);
            else
                GUILayout.Label(logText, LogTextStyle());
            GUILayout.EndVertical();
        }

        // What the log files may contain and how long they are kept.
        private void DrawLogPrivacy()
        {
            DrawHeading(Tr("Log privacy"));
            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            bool clean = DrawCustomToggle(ConfigCleanLogs != null && ConfigCleanLogs.Value, Tr("Remove my Windows user name and IP addresses from logs"));
            if (ConfigCleanLogs != null) ConfigCleanLogs.Value = clean;
            GUILayout.Space(4);
            GUILayout.Label(Tr("Keep lobby logs for:"), MenuLabel);
            SearchMark("Keep lobby logs for:");
            if (ConfigKeepLogDays != null)
            {
                string[] names = { Tr("Forever"), Tr("1 day"), Tr("3 days"), Tr("7 days"), Tr("30 days") };
                int selected = Array.IndexOf(KeepLogDayChoices, ConfigKeepLogDays.Value);
                int click = DrawChipFlow(names, selected, windowRect.width - 90f, 3);
                if (click >= 0 && click != selected) ConfigKeepLogDays.Value = KeepLogDayChoices[click];
            }
            GUILayout.Label(Tr("Choosing a number deletes older lobby logs right away, and again whenever the game or a lobby starts. Only this mod's own LobbyLog folders and log files are touched."), MenuLabel);
            GUILayout.EndVertical();
        }

        private static void ExportLobbyLog(string lobbyFolder)
        {
            try
            {
                string target = LogExport.Export(lobbyFolder);
                exportFolder = target;
                exportStatus = Tr("Saved: {0}", "BSWLobbyLogs/Shared/" + Path.GetFileName(target));
            }
            catch (Exception ex)
            {
                exportStatus = Tr("Could not export: {0}", ex.Message);
                Debug.LogWarning($"[BadScoutWatcher] Log export failed: {ex.Message}");
            }
        }

        private static void OpenFolder(string target)
        {
            try
            {
                Directory.CreateDirectory(target);
                Application.OpenURL("file:///" + target.Replace('\\', '/'));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Could not open the folder: {ex.Message}");
            }
        }

        // Same look as the other text, but without rich text: player names or log lines containing "<" must not be read as tags.
        private static GUIStyle LogTextStyle()
        {
            GUIStyle source = MenuLabel;
            if (logTextStyle == null || logTextSource != source)
            {
                logTextSource = source;
                logTextStyle = new GUIStyle(source) { richText = false, wordWrap = true };
            }
            return logTextStyle;
        }

        private static void RefreshLogs(bool force)
        {
            logNextRefresh = Time.realtimeSinceStartup + 3f;
            try
            {
                string root = LobbyLogger.LogDirectory;
                logFolders = Directory.Exists(root)
                    ? Directory.GetDirectories(root, "LobbyLog *").OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).ToArray()
                    : new string[0];
                if (logFolderIndex >= logFolders.Length) logFolderIndex = 0;
                logText = "";
                logShownLines = 0;
                if (logFolders.Length == 0) return;

                string path = Path.Combine(logFolders[logFolderIndex], LogFileNames[Mathf.Clamp(logFileIndex, 0, LogFileNames.Length - 1)]);
                if (!File.Exists(path)) return;
                logText = ReadLogTail(path, out logShownLines);
            }
            catch (Exception ex)
            {
                logText = "";
                Debug.LogWarning($"[BadScoutWatcher] Could not read the lobby logs: {ex.Message}");
            }
        }

        // The file is still being written while a lobby is open, so it is opened with sharing allowed. Only the end is read.
        private static string ReadLogTail(string path, out int lineCount)
        {
            string text;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, fs.Length - LogReadBytes);
                fs.Seek(start, SeekOrigin.Begin);
                byte[] buffer = new byte[fs.Length - start];
                int read = fs.Read(buffer, 0, buffer.Length);
                text = Encoding.UTF8.GetString(buffer, 0, read);
                if (start > 0)
                {
                    int firstBreak = text.IndexOf('\n');
                    if (firstBreak >= 0) text = text.Substring(firstBreak + 1); // drop the line that was cut in half
                }
            }

            List<string> lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            if (lines.Count > LogMaxLines) lines = lines.GetRange(lines.Count - LogMaxLines, LogMaxLines);
            StringBuilder sb = new StringBuilder();
            // Count from the end so the newest lines survive the character limit.
            int used = 0, kept = 0;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                int cost = lines[i].Length + 1;
                if (used + cost > LogMaxChars && kept > 0) break;
                used += cost;
                kept++;
            }
            for (int i = lines.Count - kept; i < lines.Count; i++) sb.Append(lines[i]).Append('\n');
            lineCount = kept;
            return sb.ToString().TrimEnd('\n');
        }

        private static void OpenLogFolder()
        {
            try
            {
                string target = logFolders.Length > 0 && logFolderIndex < logFolders.Length ? logFolders[logFolderIndex] : LobbyLogger.LogDirectory;
                Directory.CreateDirectory(target);
                Application.OpenURL("file:///" + target.Replace('\\', '/'));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Could not open the log folder: {ex.Message}");
            }
        }
    }
}
