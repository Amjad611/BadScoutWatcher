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
        // Every colour the picker can edit. Alpha of the banner / overlay colours stays at 1; their opacity sliders control it.
        internal static readonly string[] PickerTargetNames =
        {
            "Menu background", "Menu Page background", "Menu top line", "Menu Lists", "Menu Buttons",
            "Banner background", "Banner title", "Banner detail", "Banner accent bar",
            "Overlay background", "Overlay names", "Overlay accent line",
            "Launcher button"
        };

        private static ConfigEntry<Color>? PickerEntry(int target)
        {
            switch (target)
            {
                case 0: return ConfigBgColor;
                case 1: return ConfigBubbleColor;
                case 2: return ConfigMenuLineColor;
                case 3: return ConfigListColor;
                case 4: return ConfigButtonColor;
                case 5: return ConfigBannerBgColor;
                case 6: return ConfigBannerTitleColor;
                case 7: return ConfigBannerDetailColor;
                case 8: return ConfigBannerAccentColor;
                case 9: return ConfigOverlayBgColor;
                case 10: return ConfigOverlayTextColor;
                case 11: return ConfigOverlayAccentColor;
                default: return ConfigLauncherColor;
            }
        }

        // Colors that are baked into the menu's own styles (menu background, boxes, lists); the others are read when drawn.
        private static bool PickerNeedsStyleRebuild(int target) => target <= 4;

        private Color GetSelectedPickerColor()
        {
            ConfigEntry<Color>? entry = PickerEntry(pickerTarget);
            return entry != null ? entry.Value : Color.white;
        }

        private void SyncPickerFromSelectedColor()
        {
            Color color = GetSelectedPickerColor();
            Color.RGBToHSV(color, out pickerHue, out pickerSaturation, out pickerBrightness);
            pickerHex = FormatPickerHex(color);
            pickerStateInitialized = true;
            UpdateSaturationBrightnessTexture();
        }

        private void DrawThemeColorPicker()
        {
            if (!pickerStateInitialized) SyncPickerFromSelectedColor();

            GUILayout.Space(5);
            // The hue ring with its square or triangle can be swapped for a grid of swatches (button next to "Editing"); the sliders and the hex box stay.
            if (SwatchesShown) DrawColorSwatches();
            else DrawHueRingPicker();

            GUILayout.Space(2);
            GUILayout.Label(Tr("Coloring / saturation: {0}", pickerSaturation.ToString("P0")), MenuLabel);
            float saturation = GUILayout.HorizontalSlider(pickerSaturation, 0f, 1f);
            if (Mathf.Abs(saturation - pickerSaturation) > 0.001f)
            {
                pickerSaturation = saturation;
                ApplyPickerHSVColor();
            }

            GUILayout.Label(Tr("Black / white: {0}", pickerBrightness.ToString("P0")), MenuLabel);
            float brightness = GUILayout.HorizontalSlider(pickerBrightness, 0f, 1f);
            if (Mathf.Abs(brightness - pickerBrightness) > 0.001f)
            {
                pickerBrightness = brightness;
                ApplyPickerHSVColor();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(Tr("Hex:"), MenuLabel, GUILayout.Width(Sz(45f)));
            pickerHex = TrackedTextField(pickerHex, MenuField, GUILayout.MinWidth(Sz(90f)), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Tr("Apply"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(70f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
            {
                if (TryParsePickerHex(pickerHex, out Color parsedColor))
                {
                    Color selected = GetSelectedPickerColor();
                    parsedColor.a = selected.a;
                    SetSelectedPickerColor(parsedColor);
                    SyncPickerFromSelectedColor();
                }
                else
                {
                    pickerHex = FormatPickerHex(GetSelectedPickerColor());
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(Tr("Enter a 6-digit RGB hex code, such as #B51A68."), MenuLabel);
            // The reset buttons for one color / all colors are next to the target lists at the top (DrawPickerTargetBar).
        }

        private void ApplyPickerHSVColor()
        {
            Color color = Color.HSVToRGB(pickerHue, pickerSaturation, pickerBrightness);
            color.a = GetSelectedPickerColor().a;
            SetSelectedPickerColor(color);
            pickerHex = FormatPickerHex(color);
            UpdateSaturationBrightnessTexture();
        }

        private void SetSelectedPickerColor(Color color)
        {
            ConfigEntry<Color>? entry = PickerEntry(pickerTarget);
            if (entry != null) entry.Value = color;
            if (PickerNeedsStyleRebuild(pickerTarget)) RebuildUIStyles(); // only the menu itself needs its styles rebuilt
        }

        private static string FormatPickerHex(Color color)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
            return $"#{r:X2}{g:X2}{b:X2}";
        }

        private static bool TryParsePickerHex(string value, out Color color)
        {
            color = Color.white;
            string hex = (value ?? string.Empty).Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if (hex.Length != 6) return false;

            try
            {
                byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                color = new Color32(r, g, b, 255);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void UpdateSaturationBrightnessTexture()
        {
            if (saturationBrightnessTexture != null && Mathf.Abs(saturationBrightnessTextureHue - pickerHue) < 0.001f)
                return;

            if (saturationBrightnessTexture != null) Destroy(saturationBrightnessTexture);
            const int width = 128;
            const int height = 96;
            saturationBrightnessTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "BadScoutWatcherSaturationBrightness",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color[] pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                float value = y / (float)(height - 1);
                for (int x = 0; x < width; x++)
                {
                    float saturation = x / (float)(width - 1);
                    pixels[y * width + x] = Color.HSVToRGB(pickerHue, saturation, value);
                }
            }
            saturationBrightnessTexture.SetPixels(pixels);
            saturationBrightnessTexture.Apply();
            saturationBrightnessTextureHue = pickerHue;
        }
    }
}
