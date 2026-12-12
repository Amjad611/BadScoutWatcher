using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigFreezeCameraInMenu;

        private void BindMenuInputConfig()
        {
            ConfigFreezeCameraInMenu = Config.Bind("General", "FreezeCameraWhileMenuOpen", true,
                "While the BadScoutWatcher menu is open the mouse moves the cursor only: the game camera stays where it is.");
        }

        internal static bool FreezeCameraNow =>
            ShowUI && (ConfigFreezeCameraInMenu == null || ConfigFreezeCameraInMenu.Value);
    }
}

// The menu frees the cursor, but the game still read the same mouse movement as camera look. CharacterMovement.CameraLook adds
// character.input.lookInput (filled by CharacterInput.Sample) to the view angles, so clearing lookInput right after Sample
// freezes the camera and leaves the cursor and every other input alone.
[HarmonyPatch]
public static class AntiCheatMenuLookPatch
{
    private static bool Prepare() => TargetMethod() != null;

    private static MethodBase? TargetMethod()
    {
        try { return AccessTools.Method(typeof(CharacterInput), "Sample"); }
        catch { return null; }
    }

    [HarmonyPostfix]
    public static void Postfix(CharacterInput __instance)
    {
        try
        {
            if (BadScoutWatcher.BadScoutWatcherPlugin.FreezeCameraNow) __instance.lookInput = Vector2.zero;
        }
        catch { }
    }
}
