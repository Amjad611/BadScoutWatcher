using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace BadScoutWatcher
{
    // Always-on player list: danger score on the left, player name on the right, mod name on top.
    // It is display-only (no buttons). While the menu (F2) is open the cursor is free and the overlay can be dragged;
    // when the menu is closed the cursor is locked, so it cannot be touched at all.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigOverlayEnabled;
        public static ConfigEntry<float>? ConfigOverlayX;
        public static ConfigEntry<float>? ConfigOverlayY;
        public static ConfigEntry<float>? ConfigBannerBgOpacity;
        public static ConfigEntry<float>? ConfigBannerTextOpacity;
        public static ConfigEntry<float>? ConfigOverlayBgOpacity;
        public static ConfigEntry<float>? ConfigOverlayTextOpacity;
        private static float overlayTextOpacity = 1f;
        public static ConfigEntry<Color>? ConfigBannerBgColor;
        public static ConfigEntry<Color>? ConfigBannerTitleColor;
        public static ConfigEntry<Color>? ConfigBannerDetailColor;
        public static ConfigEntry<Color>? ConfigBannerAccentColor;
        public static ConfigEntry<Color>? ConfigOverlayBgColor;
        public static ConfigEntry<Color>? ConfigOverlayTextColor;
        public static ConfigEntry<Color>? ConfigOverlayAccentColor;
        public static ConfigEntry<bool>? ConfigBannerEnabled;
        public static ConfigEntry<KeyCode>? ConfigBannerKey;
        public static ConfigEntry<KeyCode>? ConfigOverlayKey;
        private static bool listeningBannerKey;
        private static bool listeningOverlayKey;

        private const int OverlayWindowId = 8890;
        private const float OverlayWidth = 250f;
        private const float OverlayRowHeight = 24f;
        private const float OverlayHeaderHeight = 30f;
        private const float OverlayPadding = 8f;
        private const float OverlayBannerGap = 14f;
        private const int OverlayMaxRows = 10;
        private const float OverlayDefaultX = 20f;
        // Below the largest banner (about 130 px tall at y = 20) plus a gap.
        private const float OverlayDefaultY = 175f;

        private static Rect bannerRect = Rect.zero;
        private static Rect overlayRect = new Rect(OverlayDefaultX, OverlayDefaultY, OverlayWidth, 60f);
        private static bool overlayPositionLoaded;
        private static GUIStyle? overlayHeaderStyle;
        private static GUIStyle? overlayScoreStyle;
        private static GUIStyle? overlayNameStyle;
        private static readonly List<PlayerData> overlayRows = new List<PlayerData>();
        private static int overlayHiddenCount;

        private void BindOverlayConfig()
        {
            ConfigOverlayEnabled = Config.Bind("Overlay", "Enabled", true, "Show the always-on player danger list (score on the left, name on the right).");
            ConfigOverlayX = Config.Bind("Overlay", "X", -1f, "Overlay left edge in pixels (-1 = default). Drag it while the menu is open.");
            ConfigOverlayY = Config.Bind("Overlay", "Y", -1f, "Overlay top edge in pixels (-1 = default). Drag it while the menu is open.");
            ConfigBannerEnabled = Config.Bind("Banner", "Enabled", true, "Show the warning banner when a player is flagged.");
            ConfigBannerKey = Config.Bind("Keybinds", "ToggleBanner", KeyCode.RightBracket, "Key that turns the warning banner on/off (default ]). None = no key.");
            ConfigOverlayKey = Config.Bind("Keybinds", "ToggleOverlay", KeyCode.LeftBracket, "Key that turns the player overlay on/off (default [). None = no key.");
            ConfigBannerBgColor = Config.Bind("Colors", "BannerBackground", new Color(0.07f, 0.04f, 0.05f, 1f), "Warning banner background colour (opacity is set separately).");
            ConfigBannerTitleColor = Config.Bind("Colors", "BannerTitle", new Color(1f, 1f, 1f, 1f), "Warning banner title colour.");
            ConfigBannerDetailColor = Config.Bind("Colors", "BannerDetail", new Color(1f, 0.82f, 0.82f, 1f), "Warning banner detail line colour.");
            ConfigBannerAccentColor = Config.Bind("Colors", "BannerAccent", new Color(1f, 0.23f, 0.23f, 1f), "Warning banner accent bar colour.");
            ConfigOverlayBgColor = Config.Bind("Colors", "OverlayBackground", new Color(0.06f, 0.06f, 0.08f, 1f), "Player overlay background colour (opacity is set separately).");
            ConfigOverlayTextColor = Config.Bind("Colors", "OverlayNames", new Color(1f, 1f, 1f, 1f), "Player overlay title and player-name colour.");
            ConfigOverlayAccentColor = Config.Bind("Colors", "OverlayAccent", new Color(0.20f, 0.85f, 0.95f, 1f), "Player overlay accent line colour.");
            ConfigBannerBgOpacity = Config.Bind("Opacity", "BannerBackground", 0.94f, new ConfigDescription("Warning banner background opacity.", new AcceptableValueRange<float>(0f, 1f)));
            ConfigBannerTextOpacity = Config.Bind("Opacity", "BannerText", 1f, new ConfigDescription("Warning banner text opacity.", new AcceptableValueRange<float>(0.2f, 1f)));
            ConfigOverlayBgOpacity = Config.Bind("Opacity", "OverlayBackground", 0.82f, new ConfigDescription("Player overlay background opacity.", new AcceptableValueRange<float>(0f, 1f)));
            ConfigOverlayTextOpacity = Config.Bind("Opacity", "OverlayText", 1f, new ConfigDescription("Player overlay text opacity.", new AcceptableValueRange<float>(0.2f, 1f)));
        }

        // Called every frame from Update: the optional hotkeys for the banner and the overlay.
        private void HandleOverlayHotkeys()
        {
            if (listeningBannerKey || listeningOverlayKey || listeningLauncherKey) return;
            if (ConfigBannerKey != null && ConfigBannerKey.Value != KeyCode.None && Input.GetKeyDown(ConfigBannerKey.Value) && ConfigBannerEnabled != null)
                ConfigBannerEnabled.Value = !ConfigBannerEnabled.Value;
            if (ConfigOverlayKey != null && ConfigOverlayKey.Value != KeyCode.None && Input.GetKeyDown(ConfigOverlayKey.Value) && ConfigOverlayEnabled != null)
                ConfigOverlayEnabled.Value = !ConfigOverlayEnabled.Value;
        }

        // A key capture started from Settings; the next key press is stored (Escape clears the key).
        private static void CaptureOverlayKey(Event e)
        {
            if (!(listeningBannerKey || listeningOverlayKey || listeningLauncherKey) || !e.isKey || e.type != EventType.KeyDown || e.keyCode == KeyCode.None) return;
            KeyCode key = e.keyCode == KeyCode.Escape ? KeyCode.None : e.keyCode;
            if (listeningBannerKey && ConfigBannerKey != null) ConfigBannerKey.Value = key;
            if (listeningOverlayKey && ConfigOverlayKey != null) ConfigOverlayKey.Value = key;
            if (listeningLauncherKey && ConfigLauncherKey != null) ConfigLauncherKey.Value = key;
            listeningBannerKey = false;
            listeningOverlayKey = false;
            listeningLauncherKey = false;
            e.Use();
        }

        internal static void ResetOverlayPosition()
        {
            overlayRect.x = OverlayDefaultX;
            overlayRect.y = OverlayDefaultY;
            if (ConfigOverlayX != null) ConfigOverlayX.Value = -1f;
            if (ConfigOverlayY != null) ConfigOverlayY.Value = -1f;
        }

        private static Color TierColor(int score)
        {
            if (score >= 100) return new Color32(255, 0, 255, 255);
            if (score >= 75) return new Color32(255, 70, 70, 255);
            if (score >= 50) return new Color32(255, 165, 0, 255);
            if (score >= 25) return new Color32(90, 230, 90, 255);
            return new Color32(217, 217, 230, 255);
        }

        private void DrawPlayerOverlay()
        {
            if (ConfigOverlayEnabled == null || !ConfigOverlayEnabled.Value) return;

            if (!overlayPositionLoaded)
            {
                overlayPositionLoaded = true;
                if (ConfigOverlayX != null && ConfigOverlayX.Value >= 0f) overlayRect.x = ConfigOverlayX.Value;
                if (ConfigOverlayY != null && ConfigOverlayY.Value >= 0f) overlayRect.y = ConfigOverlayY.Value;
            }

            // Remote players only; highest danger first. The host and trusted players show a tag instead of a score.
            overlayRows.Clear();
            foreach (PlayerData p in Players.Values)
            {
                if (p == null || (p.NetPlayer != null && p.NetPlayer.IsLocal)) continue;
                overlayRows.Add(p);
            }
            overlayRows.Sort((a, b) =>
            {
                int ra = IsPlayerHost(a) || a.IsTrusted ? -1 : a.ThreatScore;
                int rb = IsPlayerHost(b) || b.IsTrusted ? -1 : b.ThreatScore;
                int byScore = rb.CompareTo(ra);
                return byScore != 0 ? byScore : string.Compare(a.PlayerName, b.PlayerName, StringComparison.OrdinalIgnoreCase);
            });
            overlayHiddenCount = Mathf.Max(0, overlayRows.Count - OverlayMaxRows);
            int shown = Mathf.Min(overlayRows.Count, OverlayMaxRows);

            int lines = Mathf.Max(1, shown) + (overlayHiddenCount > 0 ? 1 : 0);
            float overlayScale = OverlaySize;   // UI size: Overlay (the content is drawn scaled inside a bigger window)
            float height = (OverlayHeaderHeight + lines * OverlayRowHeight + OverlayPadding * 2f) * overlayScale;
            overlayRect.width = OverlayWidth * overlayScale;
            overlayRect.height = height;
            overlayRect.x = Mathf.Clamp(overlayRect.x, 0f, Mathf.Max(0f, Screen.width - OverlayWidth * overlayScale));
            overlayRect.y = Mathf.Clamp(overlayRect.y, 0f, Mathf.Max(0f, Screen.height - height));

            // Never sit on top of the warning banner: if they overlap, draw the overlay just below it for now.
            Rect drawRect = overlayRect;
            if (bannerRect.width > 0f && drawRect.Overlaps(bannerRect))
                drawRect.y = bannerRect.yMax + OverlayBannerGap;

            overlayTextOpacity = ConfigOverlayTextOpacity != null ? ConfigOverlayTextOpacity.Value : 1f;
            InitOverlayStyles();
            Rect result = GUI.Window(OverlayWindowId, drawRect, DrawOverlayContent, GUIContent.none, GUIStyle.none);

            // Only a real drag (menu open, left button held) changes the stored position.
            if (ShowUI && Input.GetMouseButton(0) && (result.x != drawRect.x || result.y != drawRect.y))
            {
                overlayRect.x = result.x;
                overlayRect.y = result.y;
                overlaySavePending = true;
            }
            else if (overlaySavePending && !Input.GetMouseButton(0))
            {
                overlaySavePending = false;
                if (ConfigOverlayX != null) ConfigOverlayX.Value = overlayRect.x;
                if (ConfigOverlayY != null) ConfigOverlayY.Value = overlayRect.y;
            }
        }

        private static bool overlaySavePending;

        private static void InitOverlayStyles()
        {
            if (overlayHeaderStyle != null) return;
            overlayHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Clip
            };
            overlayScoreStyle = new GUIStyle(overlayHeaderStyle) { alignment = TextAnchor.MiddleLeft, fontSize = 15 };
            overlayNameStyle = new GUIStyle(overlayHeaderStyle) { alignment = TextAnchor.MiddleRight, fontSize = 15, richText = true };
            foreach (GUIStyle style in new[] { overlayHeaderStyle, overlayScoreStyle, overlayNameStyle })
            {
                style.normal.textColor = Color.white;
                style.onNormal.textColor = Color.white;
            }
        }

        // shadowText: plain text used for the dark shadow when the label itself carries color tags (a colored nickname).
        private static void ShadowLabel(Rect rect, string text, GUIStyle style, Color color, string? shadowText = null)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.85f * overlayTextOpacity);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), shadowText ?? text, style);
            GUI.color = new Color(color.r, color.g, color.b, color.a * overlayTextOpacity);
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return Tr("Unknown Scout");
            return name.Length > 18 ? name.Substring(0, 17) + "…" : name;
        }

        private void DrawOverlayContent(int windowId)
        {
            float overlayScale = OverlaySize;
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = previousMatrix * Matrix4x4.Scale(new Vector3(overlayScale, overlayScale, 1f));
            float w = overlayRect.width / overlayScale;
            float h = overlayRect.height / overlayScale;
            Color previous = GUI.color;

            float bg = ConfigOverlayBgOpacity != null ? ConfigOverlayBgOpacity.Value : 0.82f;
            Color bgColor = ThemedColor(9, ConfigOverlayBgColor != null ? ConfigOverlayBgColor.Value : new Color(0.06f, 0.06f, 0.08f, 1f));
            GUI.color = new Color(bgColor.r, bgColor.g, bgColor.b, bg);
            int overlayRadius = Mathf.Clamp(ConfigOverlayCornerRadius != null ? ConfigOverlayCornerRadius.Value : 0, 0, 20);
            overlayRadius = Mathf.Min(overlayRadius, Mathf.FloorToInt(Mathf.Min(w, h) / 2f));
            DrawRoundedFill(new Rect(0f, 0f, w, h), overlayRadius);
            Color accent = ConfigOverlayAccentColor != null ? ConfigOverlayAccentColor.Value : new Color(0.20f, 0.85f, 0.95f, 1f);
            // The line on top stays inside the rounded corners.
            DrawAccentBar(new Rect(overlayRadius, 0f, Mathf.Max(1f, w - overlayRadius * 2f), 3f), accent, 11, Mathf.Max(0.5f, bg), false);
            GUI.color = previous;

            Rect header = new Rect(OverlayPadding, 6f, w - OverlayPadding * 2f, OverlayHeaderHeight - 6f);
            Color nameColor = ThemedColor(10, ConfigOverlayTextColor != null ? ConfigOverlayTextColor.Value : Color.white);
            ShadowLabel(header, "BadScoutWatcher", overlayHeaderStyle!, nameColor);
            GUI.color = new Color(1f, 1f, 1f, 0.25f * overlayTextOpacity);
            GUI.DrawTexture(new Rect(OverlayPadding, OverlayHeaderHeight + 2f, w - OverlayPadding * 2f, 1f), Texture2D.whiteTexture);
            GUI.color = previous;

            float y = OverlayHeaderHeight + OverlayPadding - 2f;
            if (overlayRows.Count == 0)
            {
                ShadowLabel(new Rect(OverlayPadding, y, w - OverlayPadding * 2f, OverlayRowHeight), Tr("No other players"), overlayNameStyle!, new Color(0.8f, 0.8f, 0.85f));
            }
            else
            {
                int shown = Mathf.Min(overlayRows.Count, OverlayMaxRows);
                for (int i = 0; i < shown; i++)
                {
                    PlayerData p = overlayRows[i];
                    string score;
                    Color scoreColor;
                    if (IsPlayerHost(p)) { score = Tr("HOST"); scoreColor = new Color32(0, 255, 255, 255); }
                    else if (p.IsTrusted) { score = Tr("TRUSTED"); scoreColor = new Color32(0, 255, 0, 255); }
                    else { score = p.ThreatScore + "%"; scoreColor = TierColor(p.ThreatScore); }

                    ShadowLabel(new Rect(OverlayPadding, y, 80f, OverlayRowHeight), score, overlayScoreStyle!, scoreColor);
                    ShadowLabel(new Rect(OverlayPadding + 84f, y, w - OverlayPadding * 2f - 84f, OverlayRowHeight), StreamerOn ? StreamerLabel(p) : RichClip(p.RawName, 17), overlayNameStyle!, nameColor, StreamerOn ? StreamerLabel(p) : ShortName(p.PlayerName));
                    y += OverlayRowHeight;
                }
                if (overlayHiddenCount > 0)
                    ShadowLabel(new Rect(OverlayPadding, y, w - OverlayPadding * 2f, OverlayRowHeight), Tr("+{0} more", overlayHiddenCount), overlayNameStyle!, new Color(0.8f, 0.8f, 0.85f));
            }

            // Display only: the sole interaction is dragging, and only while the menu has freed the cursor.
            GUI.matrix = previousMatrix;
            if (ShowUI) GUI.DragWindow();
        }
    }
}
