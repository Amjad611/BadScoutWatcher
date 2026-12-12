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
        private static GUIStyle? windowStyle;
        private static GUIStyle? bubbleStyle;
        private static GUIStyle? flatButtonStyle;
        private static GUIStyle? tabButtonStyle;
        private static GUIStyle? warningStyle;
        private static GUIStyle? warningDetailStyle;
        private static Texture2D? windowBgTexture;
        private static Texture2D? bubbleBgTexture;
        private static Texture2D? buttonNormalTexture;
        private static Texture2D? buttonHoverTexture;
        private static Texture2D? buttonActiveTexture;
        private static Texture2D? tabNormalTexture;
        private static Texture2D? tabHoverTexture;
        private static Texture2D? chipActiveTexture;
        private static Texture2D? chipActiveHoverTexture;
        private static Texture2D? navHoverTexture;
        private static GUIStyle? chipStyle;
        private static GUIStyle? chipActiveStyle;
        private static GUIStyle? navTabStyle;
        private static GUIStyle? navTabActiveStyle;
        private static GUIStyle? headingStyle;
        private static GUIStyle? menuTitleStyle;
        private static GUIStyle? menuVersionStyle;

        // Accent used by the menu, the same cyan as the overlay's accent line.
        private static readonly Color MenuAccent = new Color(0.20f, 0.85f, 0.95f, 1f);

        // The line along the top edge of the menu windows (and of the launcher box): the Color Picker's "Menu top line".
        private static Color ListColor => ConfigListColor != null ? ConfigListColor.Value : MenuAccent;
        private static Color MenuLineColor => ConfigMenuLineColor != null ? ConfigMenuLineColor.Value : MenuAccent;

        private void InitStyles()
        {
            ApplyPendingStyleRebuild();
            int r = ConfigCornerRadius != null ? ConfigCornerRadius.Value : 8;
            // Rounded corners can never be larger than half the height of the element they are drawn on.
            // Tabs are 24 px tall and bubble rows about 22 px, so their radius is capped; beyond that
            // Unity squashes the 9-slice border and the corners turn square.
            int tabRadius = Mathf.Clamp(r, 0, 12);
            int bubbleBorder = Mathf.Clamp(r, 0, 11);
            // The texture's rounded corner must fit inside the 9-slice border, otherwise the transparent corner
            // pixels get stretched across the whole box and its corners look cut off.
            int bubbleTexRadius = Mathf.Max(0, bubbleBorder - 2);
            int btnRadius = Mathf.Clamp(r - 2, 2, 8);
            Color bgColor = ConfigBgColor != null ? ConfigBgColor.Value : new Color(0.10f, 0.10f, 0.12f, 0.95f);
            Color bubbleColor = ConfigBubbleColor != null ? ConfigBubbleColor.Value : new Color(0.18f, 0.18f, 0.22f, 0.90f);

            if (windowBgTexture == null) windowBgTexture = CreateRoundedTexture(64, 64, bgColor, r);
            if (bubbleBgTexture == null) bubbleBgTexture = CreateRoundedTexture(64, 64, bubbleColor, bubbleTexRadius);

            // Buttons and tabs have their own color (Color Picker: Lists / buttons); the page background color only colors the boxes.
            Color buttonColor = ConfigButtonColor != null ? ConfigButtonColor.Value : new Color(0.207f, 0.207f, 0.253f, 1f);
            Color Shade(float factor, float alpha) => new Color(Mathf.Clamp01(buttonColor.r * factor), Mathf.Clamp01(buttonColor.g * factor), Mathf.Clamp01(buttonColor.b * factor), alpha);

            if (buttonNormalTexture == null) buttonNormalTexture = CreateRoundedTexture(64, 32, Shade(1f, 0.95f), btnRadius);
            if (buttonHoverTexture == null) buttonHoverTexture = CreateRoundedTexture(64, 32, Shade(1.26f, 1f), btnRadius);
            if (buttonActiveTexture == null) buttonActiveTexture = CreateRoundedTexture(64, 32, Shade(0.74f, 1f), btnRadius);

            if (tabNormalTexture == null) tabNormalTexture = CreateRoundedTexture(64, 32, Shade(1.39f, 0.95f), tabRadius);
            if (tabHoverTexture == null) tabHoverTexture = CreateRoundedTexture(64, 32, Shade(1.74f, 1f), tabRadius);

            if (windowStyle == null)
            {
                windowStyle = new GUIStyle(GUI.skin.window);
                windowStyle.normal.background = windowBgTexture;
                windowStyle.onNormal.background = windowBgTexture;
                windowStyle.padding = new RectOffset(12, 12, 10, 12);
                windowStyle.border = new RectOffset(r + 2, r + 2, r + 2, r + 2);
            }

            if (bubbleStyle == null)
            {
                bubbleStyle = new GUIStyle(GUI.skin.box);
                bubbleStyle.normal.background = bubbleBgTexture;
                bubbleStyle.onNormal.background = bubbleBgTexture;
                bubbleStyle.padding = new RectOffset(8, 8, 6, 6);
                // No side margin: boxes sit flush with the window padding, so the left edge matches the right and bottom.
                bubbleStyle.margin = new RectOffset(0, 0, 4, 4);
                bubbleStyle.border = new RectOffset(bubbleBorder, bubbleBorder, bubbleBorder, bubbleBorder);
            }

            if (flatButtonStyle == null)
            {
                flatButtonStyle = new GUIStyle(GUI.skin.button);
                flatButtonStyle.normal.background = buttonNormalTexture;
                flatButtonStyle.hover.background = buttonHoverTexture;
                flatButtonStyle.active.background = buttonActiveTexture;
                flatButtonStyle.normal.textColor = Color.white;
                flatButtonStyle.hover.textColor = Color.white;
                flatButtonStyle.active.textColor = Color.white;
                flatButtonStyle.alignment = TextAnchor.MiddleCenter;
                flatButtonStyle.border = new RectOffset(btnRadius, btnRadius, btnRadius, btnRadius);
                flatButtonStyle.padding = new RectOffset(6, 6, 1, 1);
                flatButtonStyle.fontStyle = FontStyle.Bold;
            }

            if (tabButtonStyle == null)
            {
                tabButtonStyle = new GUIStyle(GUI.skin.button);
                tabButtonStyle.normal.background = tabNormalTexture;
                tabButtonStyle.hover.background = tabHoverTexture;
                tabButtonStyle.active.background = tabHoverTexture;
                tabButtonStyle.normal.textColor = Color.white;
                tabButtonStyle.hover.textColor = Color.white;
                tabButtonStyle.active.textColor = Color.white;
                tabButtonStyle.alignment = TextAnchor.MiddleCenter;
                tabButtonStyle.border = new RectOffset(tabRadius, tabRadius, tabRadius, tabRadius);
                tabButtonStyle.padding = new RectOffset(8, 8, 2, 2);
                tabButtonStyle.margin = new RectOffset(0, 0, 4, 4);
                tabButtonStyle.fontStyle = FontStyle.Bold;
            }

            // ---- Menu look shared with the banner and the overlay: bold text, cyan accent, flat dark panels ----
            if (chipActiveTexture == null) chipActiveTexture = CreateRoundedTexture(64, 32, new Color(ListColor.r * 0.85f, ListColor.g * 0.85f, ListColor.b * 0.85f, 1f), btnRadius); // same radius as the style border (chipStyle uses the button border), or the corners are cut off
            if (chipActiveHoverTexture == null) chipActiveHoverTexture = CreateRoundedTexture(64, 32, ListColor, btnRadius);
            if (navHoverTexture == null) navHoverTexture = CreateRoundedTexture(64, 32, new Color(1f, 1f, 1f, 0.07f), tabRadius);

            if (chipStyle == null)
            {
                chipStyle = new GUIStyle(flatButtonStyle!);
                chipStyle.margin = new RectOffset(2, 2, 3, 3);
            }
            if (chipActiveStyle == null)
            {
                chipActiveStyle = new GUIStyle(chipStyle);
                chipActiveStyle.normal.background = chipActiveTexture;
                chipActiveStyle.hover.background = chipActiveHoverTexture;
                chipActiveStyle.active.background = chipActiveHoverTexture;
                // Dark text on light list colors, light text on dark ones.
                Color list = ListColor;
                bool lightList = 0.299f * list.r + 0.587f * list.g + 0.114f * list.b > 0.5f;
                Color dark = lightList ? new Color(0.03f, 0.07f, 0.09f, 1f) : new Color(0.96f, 0.97f, 0.98f, 1f);
                chipActiveStyle.normal.textColor = dark;
                chipActiveStyle.hover.textColor = dark;
                chipActiveStyle.active.textColor = dark;
            }
            if (navTabStyle == null)
            {
                navTabStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    margin = new RectOffset(0, 0, 2, 0),
                    padding = new RectOffset(8, 8, 3, 6),
                    border = new RectOffset(tabRadius, tabRadius, tabRadius, tabRadius)
                };
                navTabStyle.normal.background = null;
                navTabStyle.hover.background = navHoverTexture;
                navTabStyle.active.background = navHoverTexture;
                navTabStyle.normal.textColor = new Color(0.66f, 0.69f, 0.76f);
                navTabStyle.hover.textColor = Color.white;
                navTabStyle.active.textColor = Color.white;
            }
            if (navTabActiveStyle == null)
            {
                navTabActiveStyle = new GUIStyle(navTabStyle);
                navTabActiveStyle.normal.textColor = Color.white;
                navTabActiveStyle.hover.textColor = Color.white;
            }
            if (headingStyle == null)
            {
                headingStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    richText = false,
                    margin = new RectOffset(0, 0, 0, 0),
                    padding = new RectOffset(0, 0, 0, 0)
                };
                headingStyle.normal.textColor = Color.white;
            }
            if (menuTitleStyle == null)
            {
                menuTitleStyle = new GUIStyle(headingStyle) { fontSize = 20 };
                menuVersionStyle = new GUIStyle(headingStyle) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
                menuVersionStyle.normal.textColor = new Color(0.62f, 0.66f, 0.74f);
            }

        }

        private Texture2D CreateRoundedTexture(int width, int height, Color color, int radius)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[width * height];
            // Corners cannot be larger than half the texture, and a radius of 0 must stay fully opaque.
            radius = Mathf.Clamp(radius, 0, Mathf.Min(width, height) / 2);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float dist = 0;
                    if (x < radius && y < radius) dist = Vector2.Distance(new Vector2(x, y), new Vector2(radius, radius));
                    else if (x >= width - radius && y < radius) dist = Vector2.Distance(new Vector2(x, y), new Vector2(width - radius - 1, radius));
                    else if (x < radius && y >= height - radius) dist = Vector2.Distance(new Vector2(x, y), new Vector2(radius, height - radius - 1));
                    else if (x >= width - radius && y >= height - radius) dist = Vector2.Distance(new Vector2(x, y), new Vector2(width - radius - 1, height - radius - 1));

                    if (radius > 0 && dist > radius) pixels[y * width + x] = Color.clear;
                    else if (radius > 0 && dist > radius - 1f) pixels[y * width + x] = new Color(color.r, color.g, color.b, color.a * (1f - (dist - (radius - 1f))));
                    else pixels[y * width + x] = color;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private bool stylesDirty;

        // Style changes are applied at the start of the next OnGUI call, never in the middle of
        // drawing, so no control is ever drawn with half-rebuilt (null) styles.
        private void RebuildUIStyles()
        {
            stylesDirty = true;
        }

        private void ApplyPendingStyleRebuild()
        {
            if (!stylesDirty) return;
            stylesDirty = false;

            if (windowBgTexture != null) Destroy(windowBgTexture);
            if (bubbleBgTexture != null) Destroy(bubbleBgTexture);
            if (buttonNormalTexture != null) Destroy(buttonNormalTexture);
            if (buttonHoverTexture != null) Destroy(buttonHoverTexture);
            if (buttonActiveTexture != null) Destroy(buttonActiveTexture);
            if (tabNormalTexture != null) Destroy(tabNormalTexture);
            if (tabHoverTexture != null) Destroy(tabHoverTexture);
            if (chipActiveTexture != null) Destroy(chipActiveTexture);
            if (chipActiveHoverTexture != null) Destroy(chipActiveHoverTexture);
            if (navHoverTexture != null) Destroy(navHoverTexture);

            windowBgTexture = null;
            bubbleBgTexture = null;
            buttonNormalTexture = null;
            buttonHoverTexture = null;
            buttonActiveTexture = null;
            tabNormalTexture = null;
            tabHoverTexture = null;
            windowStyle = null;
            bubbleStyle = null;
            flatButtonStyle = null;
            tabButtonStyle = null;
            chipActiveTexture = null;
            chipActiveHoverTexture = null;
            navHoverTexture = null;
            chipStyle = null;
            chipActiveStyle = null;
            navTabStyle = null;
            navTabActiveStyle = null;
            headingStyle = null;
            menuTitleStyle = null;
            menuVersionStyle = null;
        }

        // Section heading: bold text with a short accent bar, like the banner's side bar.
        private static void DrawHeading(string text)
        {
            GUILayout.Space(2);
            Rect rect = GUILayoutUtility.GetRect(1f, Sz(22f), GUILayout.ExpandWidth(true));
            Color previous = GUI.color;
            GUI.color = MenuAccent;
            GUI.DrawTexture(new Rect(rect.x, rect.y + 3f, 4f, rect.height - 6f), Texture2D.whiteTexture);
            GUI.color = previous;
            DrawMenuShadowText(new Rect(rect.x + 11f, rect.y, rect.width - 11f, rect.height), text, headingStyle ?? GUI.skin.label, Color.white);
            SearchMark(text);
        }

        // Text with a dark 1 px shadow so it stays readable over any background (not affected by the overlay opacity).
        private static void DrawMenuShadowText(Rect rect, string text, GUIStyle style, Color color)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, style);
            GUI.color = color;
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        private static GUIStyle? toggleBoxStyle;
        private static GUIStyle? toggleLabelStyle;

        private bool DrawCustomToggle(bool value, string label)
        {
            // Tight spacing: no right margin on the box, no left margin on the label.
            if (toggleBoxStyle == null)
            {
                toggleBoxStyle = new GUIStyle(GUI.skin.toggle);
                toggleBoxStyle.margin = new RectOffset(4, 0, 4, 4);
            }
            if (toggleLabelStyle == null)
            {
                toggleLabelStyle = new GUIStyle(GUI.skin.label);
                toggleLabelStyle.margin = new RectOffset(0, 8, 4, 4);
            }

            GUILayout.BeginHorizontal();
            bool newVal = GUILayout.Toggle(value, "", toggleBoxStyle, GUILayout.Width(Sz(16f)), GUILayout.MinHeight(Sz(20f)));
            if (GUILayout.Button(label, toggleLabelStyle, GUILayout.MinHeight(Sz(20f))))
            {
                newVal = !value;
            }
            GUILayout.EndHorizontal();
            SearchMark(label);
            return newVal;
        }
    }
}
