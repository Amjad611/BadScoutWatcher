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
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<KeyCode>? ConfigToggleKey;
        public static ConfigEntry<Color>? ConfigBgColor;
        public static ConfigEntry<Color>? ConfigMenuLineColor;     // line along the top edge of the menu windows
        public static ConfigEntry<Color>? ConfigButtonColor;       // buttons and tabs of the menu
        public static ConfigEntry<Color>? ConfigListColor;         // list bars and highlighted buttons of the menu
        public static ConfigEntry<Color>? ConfigLauncherColor;     // the launcher box in the top-right corner
        public static ConfigEntry<Color>? ConfigBubbleColor;
        public static ConfigEntry<Color>? ConfigHeaderColor;
        public static ConfigEntry<int>? ConfigCornerRadius;
        public static ConfigEntry<int>? ConfigBannerCornerRadius;
        public static ConfigEntry<int>? ConfigOverlayCornerRadius;
        public static ConfigEntry<int>? ConfigLauncherCornerRadius;
        public static ConfigEntry<bool>? ConfigAutoKick;
        public static ConfigEntry<int>? ConfigAutoKickThreat;
        public static ConfigEntry<bool>? ConfigItemDeletion;
        public static ConfigEntry<bool>? ConfigShieldEnabled;
        public static ConfigEntry<bool>? ConfigAntiFlingEnabled;
        public static ConfigEntry<bool>? ConfigOpenOnStartup;
        public static ConfigEntry<bool>? ConfigSaveLobbyLogs;
        public static ConfigEntry<bool>? ConfigLogUnityMessages;
        public static ConfigEntry<bool>? ConfigLogBepInExMessages;
    }
}
