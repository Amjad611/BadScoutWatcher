using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace BadScoutWatcher
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    public partial class BadScoutWatcherPlugin : BaseUnityPlugin, IInRoomCallbacks
    {
        public const string PluginGUID = "com.custom.peak.badscoutwatcher";
        public const string PluginName = "BadScoutWatcher";
        public const string PluginVersion = "2.0.2";
        public const float AirborneFlagThresholdSeconds = 10.0f;
        public const float AntiFlingAirborneRecoverySeconds = 5.0f;
        public const float SafeLandingMinFallHeightMeters = 22f;
        public const int ItemFloodTriggerCount = 6;
        public const float ItemFloodRapidWindowSeconds = 0.5f;
        private const float ItemFloodFlagCooldownSeconds = 6f;
        private const int BackpackDataEntryKey = 7;

        public static int CurrentRpcSenderActorNumber;

        public static BadScoutWatcherPlugin? Instance;

        private float pollTimer = 0f;

        private const float POLL_INTERVAL = 0.20f;

        private void Awake()
        {
            Instance = this;

            SteamCheck.Run(Config); // before anything else: it may show a message box when Steam is closed

            ConfigToggleKey = Config.Bind("General", "ToggleKey", KeyCode.F2, "Keybind to toggle the UI overlay.");
            ConfigOpenOnStartup = Config.Bind("General", "OpenOnStartup", true, "Open the UI automatically when the game starts.");
            ConfigBgColor = Config.Bind("UI Theme", "BackgroundColor", new Color(0.10f, 0.10f, 0.12f, 0.95f), "Window background color.");
            ConfigBubbleColor = Config.Bind("UI Theme", "BubbleColor", new Color(0.18f, 0.18f, 0.22f, 0.90f), "Item bubble/box background color.");
            ConfigHeaderColor = Config.Bind("UI Theme", "HeaderColor", new Color(0.25f, 0.25f, 0.30f, 1.00f), "Top header color.");
            ConfigCornerRadius = Config.Bind("UI Theme", "CornerRadius", 8, "Corner roundness radius (px) of the main menu UI.");
            ConfigBannerCornerRadius = Config.Bind("UI Theme", "BannerCornerRadius", 0, new ConfigDescription("Corner roundness radius (px) of the warning banner.", new AcceptableValueRange<int>(0, 20)));
            ConfigOverlayCornerRadius = Config.Bind("UI Theme", "OverlayCornerRadius", 0, new ConfigDescription("Corner roundness radius (px) of the player overlay.", new AcceptableValueRange<int>(0, 20)));
            ConfigLauncherCornerRadius = Config.Bind("UI Theme", "LauncherCornerRadius", 0, new ConfigDescription("Corner roundness radius (px) of the launcher button.", new AcceptableValueRange<int>(0, 12)));
            ConfigButtonColor = Config.Bind("UI Theme", "ButtonColor", new Color(0.207f, 0.207f, 0.253f, 1f), "Color of the buttons and tabs in the menu (separate from the page background color).");
            ConfigListColor = Config.Bind("UI Theme", "ListColor", new Color(0.20f, 0.85f, 0.95f, 1f), "Color of the list bars and highlighted buttons in the menu.");
            ConfigMenuLineColor = Config.Bind("UI Theme", "TopLineColor", new Color(0.20f, 0.85f, 0.95f, 1f), "Color of the line along the top edge of the menu windows.");
            BindColorEffects(Config);
            BindOverlayConfig();
            BindLauncherConfig();
            BindOriginalChecksConfig();
            BindItemTraceConfig();
            BindHoverItemsConfig();
            BindNameConfig();
            BindLanguageConfig();
            BindPrivacyConfig();
            BindModScanConfig();
            BindBlacklistConfig();
            BindLogDetailConfig();
            BindIdentityConfig();
            BindRpcBlockConfig();
            BindMenuInputConfig();
            ConfigAutoKick = Config.Bind("Host Rules", "AutoKick", true, "When you host, kick players the evidence clearly marks as cheating (never trusted players, never while the lobby is lagging). Rules: a forced run end; two proof-level violations; two item floods; one proof-level violation plus 60% threat; or threat at AutoKickThreat from at least 3 flags by at least 2 different checks.");
            ConfigAutoKickThreat = Config.Bind("Host Rules", "AutoKickThreat", 100, new ConfigDescription("Threat % at which a player with flags from several different checks is auto-kicked.", new AcceptableValueRange<int>(60, 100)));
            ConfigItemDeletion = Config.Bind("Host Rules", "DeleteItems", true, "Remove the items created during an item flood after the player is flagged. The host removes them for everyone; clients remove them from their own game only.");
            ConfigShieldEnabled = Config.Bind("Protection", "ShieldEnabled", true, "Reject malformed incoming RPCs and warn about unusually high RPC rates without dropping valid game RPCs.");
            ConfigAntiFlingEnabled = Config.Bind("Protection", "AntiFlingEnabled", false, "Ignore fling collisions and recover after 5 seconds of suspected fling airtime.");
            ConfigSaveLobbyLogs = Config.Bind("Logging", "SaveLobbyLogs", true, "Save a log of each lobby (joins, leaves, flags, kicks, mute/trust) as BSWLogs.log in its own folder under BepInEx/BSWLobbyLogs.");

            ConfigLogUnityMessages = Config.Bind("Logging", "LogUnityMessages", true, "Save a separate UnityLogs.log in each lobby's folder under BepInEx/BSWLobbyLogs with Unity errors and Photon/RPC messages (for example \"Received RPC ... does not exist\" or a prefab that could not be loaded). Only first lines are kept, with no stack traces or account ids, and nothing is captured outside a lobby.");
            ConfigLogBepInExMessages = Config.Bind("Logging", "LogBepInExMessages", true, "Save a separate BepInExLogs.log in each lobby's folder under BepInEx/BSWLobbyLogs with everything BepInEx logged (all mods) while you were in the lobby, with account ids removed. The full BepInEx/LogOutput.log is not changed.");
            UnityLogCapture.Start();

            BindDetectorConfig();

            if (ConfigOpenOnStartup != null) ShowUI = ConfigOpenOnStartup.Value;

            UpdateCursorState();
            Logger.LogInfo($"{PluginName} v{PluginVersion} loaded!");
            LogRetention.Run();

            try
            {
                Harmony harmony = new Harmony(PluginGUID);
                // Patch class by class: one patch that cannot be applied (for example after a game update) is logged
                // and skipped instead of stopping every patch after it.
                int applied = 0, failed = 0;
                foreach (Type patchType in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
                {
                    if (patchType.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                    try
                    {
                        harmony.CreateClassProcessor(patchType).Patch();
                        applied++;
                    }
                    catch (Exception patchError)
                    {
                        failed++;
                        Logger.LogError($"Patch {patchType.Name} failed and was skipped: {patchError.Message}");
                    }
                }
                Logger.LogInfo($"Harmony patches registered: {applied} applied, {failed} failed.");
                try { IdShield.Apply(harmony); }
                catch (Exception shieldError) { Logger.LogWarning($"IdShield could not be applied and is off: {shieldError.Message}"); }
                try { CustomName.Apply(harmony); }
                catch (Exception nameError) { Logger.LogWarning($"CustomName could not be applied and is off: {nameError.Message}"); }
            }
            catch (Exception ex)
            {
                Logger.LogError($"Harmony patching error: {ex}");
            }
        }

        private readonly HashSet<string> loggedStepErrors = new HashSet<string>();

        private void GuardedStep(string name, Action step)
        {
            try { step(); }
            catch (Exception ex)
            {
                if (loggedStepErrors.Add(name + ex.GetType().Name + ex.Message))
                    Logger.LogError($"Update step '{name}' failed (logged once): {ex}");
            }
        }

        private void Update()
        {
            // One failing step must never stop the hotkeys below, so each step is guarded and its error is logged once.
            GuardedStep("UpdateLagState", UpdateLagState);
            GuardedStep("UpdateLocalAntiFlingRecovery", UpdateLocalAntiFlingRecovery);
            GuardedStep("UpdateAntiFlingCollisionGuard", UpdateAntiFlingCollisionGuard);
            GuardedStep("ResetExpiredItemFloodWindows", ResetExpiredItemFloodWindows);
            GuardedStep("RefreshMutedPlayers", RefreshMutedPlayers);
            GuardedStep("ExtraDetectorEngine.Tick", Detectors.ExtraDetectorEngine.Tick);
            GuardedStep("NetworkRuleEngine.CheckBypass", Detectors.NetworkRuleEngine.CheckBypass);
            if (isListeningForKey || configListening != null) return;
            if (!SearchFieldFocused)
            {
                HandleOverlayHotkeys();
                HandleLauncherHotkey();
            }

            KeyCode currentKey = ConfigToggleKey != null ? ConfigToggleKey.Value : KeyCode.F2;
            if (Input.GetKeyDown(currentKey))
            {
                ShowUI = !ShowUI;
                UpdateCursorState();
            }

            pollTimer += Time.deltaTime;
            if (pollTimer >= POLL_INTERVAL)
            {
                pollTimer = 0f;
                PollPhotonLobbyPlayers();
                ModScanTick();
                BlacklistTick();
                LobbyDetailTick();
                IdentityTick();
                CleanupDisconnectedPlayers();
                LobbyLogger.Tick();
                foreach (PlayerData candidate in Players.Values.ToList())
                    if (candidate != null) TryAutoKick(candidate);
            }

            float timeNow = Time.time;
            foreach (var kvp in Players)
            {
                PlayerData p = kvp.Value;
                if (p != null && p.ThreatScore > 0)
                {
                    if (p.LastDecayTime <= 0f)
                    {
                        p.LastDecayTime = timeNow;
                    }
                    else if (timeNow - p.LastDecayTime >= 60.0f)
                    {
                        int decaySteps = Mathf.FloorToInt((timeNow - p.LastDecayTime) / 60f);
                        p.ThreatScore = Mathf.Max(0, p.ThreatScore - decaySteps * 10);
                        p.LastDecayTime += decaySteps * 60f;
                    }
                }
            }
        }

        private void OnDestroy()
        {
            LobbyLogger.EndSession("Plugin unloaded");
            UnityLogCapture.Stop();
            RestoreAllAntiFlingCollisions();
            Detectors.ExtraDetectorEngine.Shutdown();
            if (hueWheelTexture != null) Destroy(hueWheelTexture);
            DestroyHuePickerTextures();
            DestroyRoundedFills();
            if (saturationBrightnessTexture != null) Destroy(saturationBrightnessTexture);
            if (Instance == this) Instance = null;
        }
    }
}
