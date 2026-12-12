using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BadScoutWatcher
{
    /// <summary>
    /// Runs once when the mod loads (before the game's first scene). If Steam is not running it shows a Windows message box and offers to
    /// start Steam, because PEAK freezes on a white screen after the studio logos when it is started without Steam (some launchers, for
    /// example Vortex / the Nexus launcher, start the game without starting Steam). Nothing is started without the player saying Yes.
    /// It only looks at the process list, never touches Steam's files or the game, and never throws: any problem means "do nothing".
    /// Skipped when the install is inside a Thunderstore mod manager profile (those managers start Steam themselves) unless the player
    /// turned the setting on, and under Proton (the Steam client is then not in the Windows process list). The SteamAppId / SteamGameId
    /// environment variables are NOT used: launchers such as the Nexus one set them without starting Steam.
    /// </summary>
    internal static class SteamCheck
    {
        private const uint MbOk = 0x0, MbYesNo = 0x4, MbIconWarning = 0x30, MbIconInfo = 0x40, MbSetForeground = 0x10000, MbTopmost = 0x40000;
        private const int IdYes = 6;
        private const uint WmClose = 0x0010;
        private const string WaitCaption = "BadScoutWatcher - starting Steam";
        private const int WaitSeconds = 120;
        private static volatile bool waitBoxDone;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
        private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
        private static extern IntPtr FindWindow(string? className, string windowName);

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public static void Run(ConfigFile config)
        {
            try
            {
                ConfigEntry<bool> enabled = config.Bind("General", "WarnWhenSteamIsClosed", !IsManagerProfileInstall(),
                    "When the game starts and Steam is not running, show a message box and offer to start Steam (without Steam the game can freeze on a white screen after the studio logos). " +
                    "The default is on for installs in the game folder (Nexus / Vortex or manual) and off for Thunderstore mod managers (r2modman, Thunderstore app, Gale), which start Steam themselves.");
                bool managerProfile = IsManagerProfileInstall();
                string steamVariable = StartedBySteam();
                Debug.Log($"[BadScoutWatcher] Steam check: setting={enabled.Value}, thunderstoreManagerInstall={managerProfile}, platform={Application.platform}, " +
                          $"protonVariable={(steamVariable.Length > 0 ? steamVariable : "none")}.");
                if (!enabled.Value) { Debug.Log("[BadScoutWatcher] Steam check: switched off in the config (WarnWhenSteamIsClosed), nothing done."); return; }
                if (Application.platform != RuntimePlatform.WindowsPlayer) { Debug.Log("[BadScoutWatcher] Steam check: not the Windows player, nothing done."); return; }
                if (steamVariable.Length > 0) { Debug.Log("[BadScoutWatcher] Steam check: running under Proton (the Steam client is not visible to the process list), nothing done."); return; }

                bool? running = IsSteamRunning();
                if (running == null) { Debug.Log("[BadScoutWatcher] Steam check: the process list could not be read, nothing done."); return; }
                if (running.Value) { Debug.Log("[BadScoutWatcher] Steam check: a Steam process was found, nothing done."); return; }

                Debug.LogWarning("[BadScoutWatcher] Steam check: Steam is not running. The game can freeze on a white screen without it.");
                int answer = MessageBox(IntPtr.Zero,
                    "Steam is not running.\n\n" +
                    "PEAK needs Steam to be open before the game starts. Without it the game can freeze on a white screen after the studio logos.\n\n" +
                    "Start Steam now?\n\n" +
                    "Yes: start Steam, then wait until it has finished loading.\n" +
                    "No: continue without Steam.",
                    "BadScoutWatcher", MbYesNo | MbIconWarning | MbSetForeground | MbTopmost);
                if (answer != IdYes) { Debug.Log("[BadScoutWatcher] Steam check: continuing without Steam (the player chose No)."); return; }

                try
                {
                    Process.Start(new ProcessStartInfo("steam://open/main") { UseShellExecute = true });
                    Debug.Log("[BadScoutWatcher] Steam check: asked Windows to start Steam.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BadScoutWatcher] Steam check: could not start Steam: {ex.Message}");
                    MessageBox(IntPtr.Zero, "BadScoutWatcher could not start Steam.\n\nStart Steam yourself and restart the game.", "BadScoutWatcher", MbOk | MbIconWarning | MbSetForeground | MbTopmost);
                    return;
                }

                // A background thread watches for Steam and closes this box by itself when Steam is ready, so the game continues
                // automatically. The box has its own message loop (the game window is never frozen) and OK continues at once.
                waitBoxDone = false;
                Thread watcher = new Thread(WatchUntilSteamIsReady) { IsBackground = true, Name = "BadScoutWatcher Steam watcher" };
                watcher.Start();
                MessageBox(IntPtr.Zero,
                    "Steam is starting.\n\nThe game continues by itself as soon as Steam is ready. You can click OK to continue now.",
                    WaitCaption, MbOk | MbIconInfo | MbSetForeground | MbTopmost);
                waitBoxDone = true;
                bool? after = IsSteamRunning();
                if (after == true && IsSteamReady()) Debug.Log("[BadScoutWatcher] Steam check: Steam is ready.");
                else if (after == true) Debug.LogWarning("[BadScoutWatcher] Steam check: Steam is running but not logged in / ready yet; the game may still fail to start Steamworks.");
                else Debug.LogWarning("[BadScoutWatcher] Steam check: Steam is still not running; the game may freeze.");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BadScoutWatcher] Steam check skipped: {ex.Message}");
            }
        }

        // Runs on a background thread: waits until Steam is ready (or WaitSeconds pass), then closes the waiting message box.
        private static void WatchUntilSteamIsReady()
        {
            try
            {
                DateTime started = DateTime.UtcNow;
                while (!waitBoxDone && (DateTime.UtcNow - started).TotalSeconds < WaitSeconds)
                {
                    if (IsSteamReady(DateTime.UtcNow - started)) { Thread.Sleep(1500); break; } // a short grace period after Steam reports ready
                    Thread.Sleep(500);
                }
                for (int i = 0; i < 50 && !waitBoxDone; i++)
                {
                    IntPtr box = FindWindow(null, WaitCaption);
                    if (box != IntPtr.Zero) PostMessage(box, WmClose, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(100);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[BadScoutWatcher] Steam check watcher stopped: {ex.Message}"); }
        }

        // Steam is ready when its client is running and a user is logged in. Steam publishes both under HKCU\Software\Valve\Steam\ActiveProcess
        // (the Steam API reads the same values). The registry is read by reflection so the mod needs no extra reference; when it cannot be
        // read, a steamwebhelper process that has been up for 10 s is taken as ready.
        private static bool IsSteamReady(TimeSpan? waited = null)
        {
            try
            {
                int? pid = ReadSteamRegistryNumber("pid");
                int? user = ReadSteamRegistryNumber("ActiveUser");
                if (pid != null && user != null)
                {
                    if (pid.Value == 0 || user.Value == 0) return false;
                    try { Process.GetProcessById(pid.Value).Dispose(); return true; }
                    catch { return false; }
                }
            }
            catch { /* fall through to the process fallback */ }
            return IsSteamRunning() == true && waited != null && waited.Value.TotalSeconds >= 10;
        }

        private static int? ReadSteamRegistryNumber(string name)
        {
            Type? registry = Type.GetType("Microsoft.Win32.Registry, mscorlib");
            MethodInfo? getValue = registry?.GetMethod("GetValue", new[] { typeof(string), typeof(string), typeof(object) });
            if (getValue == null) return null;
            object? value = getValue.Invoke(null, new object?[] { "HKEY_CURRENT_USER\\Software\\Valve\\Steam\\ActiveProcess", name, 0 });
            return value == null ? (int?)null : Convert.ToInt32(value);
        }

        // BepInEx lives in the game folder for Nexus / Vortex and manual installs. The Thunderstore mod managers keep BepInEx in a profile
        // folder outside the game folder and start the game through Steam.
        private static bool IsManagerProfileInstall()
        {
            try
            {
                string game = Normalize(Paths.GameRootPath);
                string bepinex = Normalize(Paths.BepInExRootPath);
                return !bepinex.StartsWith(game, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static string Normalize(string path) => System.IO.Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/') + "/";

        // Only Proton sets these (the process list cannot show the Steam client there). Returns the first one that is set, or "".
        private static string StartedBySteam()
        {
            foreach (string name in new[] { "STEAM_COMPAT_DATA_PATH", "STEAM_COMPAT_CLIENT_INSTALL_PATH" })
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))) return name;
            return "";
        }

        // true / false = the process list says so; null = it could not be read.
        private static bool? IsSteamRunning()
        {
            try
            {
                foreach (string name in new[] { "steam", "steamwebhelper" })
                {
                    Process[] found = Process.GetProcessesByName(name);
                    bool any = found.Length > 0;
                    foreach (Process p in found) p.Dispose();
                    if (any) return true;
                }
                return false;
            }
            catch { return null; }
        }
    }
}
