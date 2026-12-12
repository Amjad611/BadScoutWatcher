using System;
using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    public partial class BadScoutWatcherPlugin
    {
        // Color effects, chosen in the Color Picker next to the color:
        //  - Color cycle: the chosen color slowly runs through the rainbow, all of it at the same time;
        //  - Rainbow wave: a rainbow that moves along a line or bar (only where one is drawn: the menu top line, the banner accent bar,
        //    the overlay accent line and the launcher box).
        // They only change what is drawn; the saved color stays the one the player picked. The menu background and boxes are baked into
        // textures when the styles are built, so they have no effect.
        internal static readonly string[] ColorEffectNames = { "None", "Color cycle", "Rainbow wave" };
        private const float EffectHueSecondsAtSpeedOne = 8f;   // one full trip through the rainbow at speed 1
        private const float EffectSegmentWidth = 4f;           // the wave is drawn in strips this wide (pixels)

        internal sealed class ColorEffectSlot
        {
            public ConfigEntry<string>? Effect;
            public ConfigEntry<float>? Speed;
            public bool AllowWave;
        }

        // Picker target number -> its effect (targets: see PickerTargetNames). Null for the menu background and boxes.
        private static readonly ColorEffectSlot?[] EffectSlots = new ColorEffectSlot?[13];

        internal static ColorEffectSlot? EffectSlot(int target) => target >= 0 && target < EffectSlots.Length ? EffectSlots[target] : null;

        private static void BindColorEffects(ConfigFile config)
        {
            void Add(int target, string section, string key, string what, bool allowWave)
            {
                string[] values = allowWave ? ColorEffectNames : new[] { ColorEffectNames[0], ColorEffectNames[1] };
                string options = allowWave ? "None, Color cycle (the color runs through the rainbow) or Rainbow wave (a moving rainbow)" : "None or Color cycle (the color runs through the rainbow)";
                EffectSlots[target] = new ColorEffectSlot
                {
                    AllowWave = allowWave,
                    Effect = config.Bind(section, key, "None", new ConfigDescription("Color effect for " + what + ": " + options + ".", new AcceptableValueList<string>(values))),
                    Speed = config.Bind(section, key + "Speed", 1f, new ConfigDescription("Speed of the color effect for " + what + " (1 = one trip through the rainbow in about 8 seconds).", new AcceptableValueRange<float>(0.1f, 3f)))
                };
            }
            Add(2, "UI Theme", "TopLineEffect", "the menu top line", true);
            Add(5, "Colors", "BannerBackgroundEffect", "the banner background", false);
            Add(6, "Colors", "BannerTitleEffect", "the banner title", false);
            Add(7, "Colors", "BannerDetailEffect", "the banner detail text", false);
            Add(8, "Colors", "BannerAccentBarEffect", "the banner accent bar", true);
            Add(9, "Colors", "OverlayBackgroundEffect", "the overlay background", false);
            Add(10, "Colors", "OverlayNamesEffect", "the overlay names", false);
            Add(11, "Colors", "OverlayAccentLineEffect", "the overlay accent line", true);
            Add(12, "Launcher", "ButtonEffect", "the launcher box", true);
        }

        private static string EffectOf(int target) => EffectSlot(target)?.Effect?.Value ?? ColorEffectNames[0];
        private static float EffectSpeedOf(int target) => EffectSlot(target)?.Speed?.Value ?? 1f;
        private static bool HasEffect(string? effect) => effect == ColorEffectNames[1] || effect == ColorEffectNames[2];

        // The color to draw at position 0..1 along a line / box. A color cycle ignores the position.
        private static Color EffectColor(Color baseColor, string effect, float speed, float position)
        {
            float time = Time.unscaledTime * Mathf.Clamp(speed, 0.1f, 3f) / EffectHueSecondsAtSpeedOne;
            Color.RGBToHSV(baseColor, out float hue, out float saturation, out float value);
            if (saturation < 0.2f) saturation = 0.85f; // a grey cannot cycle, so give it the usual rainbow strength
            if (value < 0.4f) value = 0.9f;            // same for a very dark color
            if (effect == ColorEffectNames[1]) hue += time;
            else hue = position + time;
            Color result = Color.HSVToRGB(Mathf.Repeat(hue, 1f), saturation, value);
            result.a = baseColor.a;
            return result;
        }

        // A flat color of a picker target with its effect applied (a wave counts as a cycle here).
        private static Color ThemedColor(int target, Color baseColor)
        {
            string effect = EffectOf(target);
            return HasEffect(effect) ? EffectColor(baseColor, ColorEffectNames[1], EffectSpeedOf(target), 0f) : baseColor;
        }

        // Fills a rectangle with the effect: one color for a cycle, side-by-side strips for a wave. Leaves GUI.color changed; callers restore it.
        private static void DrawEffectFill(Rect rect, Color baseColor, string effect, float speed, float alpha, float lighten, bool vertical = false)
        {
            Color Shade(Color c) => new Color(Mathf.Clamp01(c.r + lighten), Mathf.Clamp01(c.g + lighten), Mathf.Clamp01(c.b + lighten), alpha);
            if (effect == ColorEffectNames[2])
            {
                float length = vertical ? rect.height : rect.width;
                int count = Mathf.Max(1, Mathf.CeilToInt(length / EffectSegmentWidth));
                float step = length / count;
                for (int i = 0; i < count; i++)
                {
                    GUI.color = Shade(EffectColor(baseColor, effect, speed, (i + 0.5f) / count));
                    Rect strip = vertical ? new Rect(rect.x, rect.y + i * step, rect.width, step + 0.5f) : new Rect(rect.x + i * step, rect.y, step + 0.5f, rect.height);
                    GUI.DrawTexture(strip, Texture2D.whiteTexture);
                }
            }
            else
            {
                GUI.color = Shade(EffectColor(baseColor, effect, speed, 0f));
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
            }
        }

        // A bar or line in the color of a picker target, with that target's effect. Leaves GUI.color changed; callers restore it.
        private static void DrawAccentBar(Rect rect, Color baseColor, int target, float alpha, bool vertical)
        {
            string effect = EffectOf(target);
            if (HasEffect(effect))
            {
                Color withAlpha = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
                DrawEffectFill(rect, withAlpha, effect, EffectSpeedOf(target), alpha, 0f, vertical);
                return;
            }
            GUI.color = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
        }

        // The line along the top edge of a menu window (and of the launcher box), in the Menu top line color and effect.
        private static void DrawMenuLine(Rect rect) => DrawAccentBar(rect, MenuLineColor, 2, 1f, false);

        // Effect chips and speed slider under the Color Picker, for the colors that have an effect.
        private void DrawColorEffectControls(int target)
        {
            ColorEffectSlot? slot = EffectSlot(target);
            if (slot == null || slot.Effect == null) return;
            ConfigEntry<string> effect = slot.Effect;
            GUILayout.Space(4);
            GUILayout.Label(Tr("Effect:"), MenuLabel);
            SearchMark("Effect");
            int count = slot.AllowWave ? 3 : 2;
            string[] names = new string[count];
            for (int i = 0; i < count; i++) names[i] = Tr(ColorEffectNames[i]);
            int selected = Array.IndexOf(ColorEffectNames, effect.Value);
            int click = DrawChipFlow(names, selected, windowRect.width - 90f, count);
            if (click >= 0 && click != selected) effect.Value = ColorEffectNames[click];
            if (HasEffect(effect.Value) && slot.Speed != null)
            {
                GUILayout.Label(Tr("Effect speed: {0}x", slot.Speed.Value.ToString("0.0")), MenuLabel);
                float newSpeed = GUILayout.HorizontalSlider(slot.Speed.Value, 0.1f, 3f);
                newSpeed = Mathf.Round(newSpeed * 10f) / 10f;
                if (Mathf.Abs(newSpeed - slot.Speed.Value) > 0.04f) slot.Speed.Value = newSpeed;
            }
        }
    }
}
