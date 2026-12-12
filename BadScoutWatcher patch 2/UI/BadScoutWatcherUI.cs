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
        public static bool ShowUI = true;
        private int currentPage = 0;
        private Rect windowRect = new Rect(40, 40, 500, 400);
        private Vector2 scrollPos;
        private bool isListeningForKey = false;
        // Which colour the picker edits: see PickerTargetNames in ColorPicker.cs.
        private int pickerTarget;
        private bool pickerStateInitialized = false;
        private float pickerHue;
        private float pickerSaturation;
        private float pickerBrightness;
        private string pickerHex = "";
        private Texture2D? hueWheelTexture;
        private Texture2D? saturationBrightnessTexture;
        private float saturationBrightnessTextureHue = -1f;

        private static readonly float[] ThreatBarThresholds = { 0.20f, 0.45f, 0.70f, 0.95f };

        private static void UpdateCursorState()
        {
            if (ShowUI)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void DrawWarningBanner()
        {
            if (warningStyle == null)
            {
                warningStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = true,
                    fontSize = 20,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0)
                };
                warningStyle.normal.textColor = Color.white;
                warningStyle.onNormal.textColor = Color.white;
                warningDetailStyle = new GUIStyle(warningStyle)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    richText = true
                };
                warningDetailStyle.normal.textColor = Color.white;
                warningDetailStyle.onNormal.textColor = Color.white;
            }

            // First line = title, the rest = detail. A plain "Title: detail" message is split at the first colon.
            string title = StreamerText(latestWarning);
            string detail = string.Empty;
            int newline = title.IndexOf('\n');
            if (newline >= 0)
            {
                detail = title.Substring(newline + 1);
                title = title.Substring(0, newline);
            }
            else
            {
                int colon = title.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0)
                {
                    detail = title.Substring(colon + 2);
                    title = title.Substring(0, colon);
                }
            }

            const float accentWidth = 5f;
            const float pad = 10f;
            float bannerScale = BannerSize;   // UI size: Banner (the whole banner is scaled from its top-left corner)
            float boxWidth = Mathf.Min((Screen.width - 40f) / bannerScale, 340f);
            float textWidth = boxWidth - accentWidth - pad * 2f;
            float titleHeight = Mathf.Min(warningStyle.CalcHeight(new GUIContent(title), textWidth), 52f);
            float detailHeight = detail.Length == 0 ? 0f : Mathf.Min(warningDetailStyle!.CalcHeight(new GUIContent(detail), textWidth), 54f);
            float boxHeight = pad * 2f + titleHeight + (detailHeight > 0f ? detailHeight + 3f : 0f);

            float remaining = latestWarningUntil - Time.time;
            float fade = Mathf.Clamp01(remaining / 0.4f);
            float alpha = fade; // fade-out only; the opacity settings are applied per part below
            float bgOpacity = ConfigBannerBgOpacity != null ? ConfigBannerBgOpacity.Value : 0.94f;
            float textOpacity = ConfigBannerTextOpacity != null ? ConfigBannerTextOpacity.Value : 1f;
            Color bannerBg = ThemedColor(5, ConfigBannerBgColor != null ? ConfigBannerBgColor.Value : new Color(0.07f, 0.04f, 0.05f, 1f));
            Color bannerAccent = ConfigBannerAccentColor != null ? ConfigBannerAccentColor.Value : new Color(1f, 0.23f, 0.23f, 1f);
            Color titleColor = ThemedColor(6, ConfigBannerTitleColor != null ? ConfigBannerTitleColor.Value : Color.white);
            Color detailColor = ThemedColor(7, ConfigBannerDetailColor != null ? ConfigBannerDetailColor.Value : new Color(1f, 0.82f, 0.82f, 1f));
            Rect box = new Rect(20f, 20f, boxWidth, boxHeight);
            bannerRect = new Rect(box.x, box.y, box.width * bannerScale, box.height * bannerScale);
            Color previous = GUI.color;
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = previousMatrix * Matrix4x4.TRS(new Vector3(box.x, box.y, 0f), Quaternion.identity, new Vector3(bannerScale, bannerScale, 1f)) * Matrix4x4.TRS(new Vector3(-box.x, -box.y, 0f), Quaternion.identity, Vector3.one);

            GUI.color = new Color(bannerBg.r, bannerBg.g, bannerBg.b, bgOpacity * alpha);
            int bannerRadius = Mathf.Clamp(ConfigBannerCornerRadius != null ? ConfigBannerCornerRadius.Value : 0, 0, 20);
            bannerRadius = Mathf.Min(bannerRadius, Mathf.FloorToInt(Mathf.Min(box.width, box.height) / 2f));
            DrawRoundedFill(box, bannerRadius);
            // The accent bar stays inside the rounded corners.
            DrawAccentBar(new Rect(box.x, box.y + bannerRadius, accentWidth, Mathf.Max(2f, box.height - bannerRadius * 2f)), bannerAccent, 8, Mathf.Max(0.5f, bgOpacity) * alpha, true);

            float textX = box.x + accentWidth + pad;
            Rect titleRect = new Rect(textX, box.y + pad, textWidth, titleHeight);
            // Dark shadow under the text keeps it readable on any background.
            GUI.color = new Color(0f, 0f, 0f, 0.8f * textOpacity * alpha);
            GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), title, warningStyle);
            GUI.color = new Color(titleColor.r, titleColor.g, titleColor.b, textOpacity * alpha);
            GUI.Label(titleRect, title, warningStyle);
            if (detailHeight > 0f)
            {
                Rect detailRect = new Rect(textX, titleRect.yMax + 3f, textWidth, detailHeight);
                GUI.color = new Color(0f, 0f, 0f, 0.8f * textOpacity * alpha);
                GUI.Label(new Rect(detailRect.x + 1f, detailRect.y + 1f, detailRect.width, detailRect.height), detail, warningDetailStyle);
                GUI.color = new Color(detailColor.r, detailColor.g, detailColor.b, textOpacity * alpha);
                GUI.Label(detailRect, detail, warningDetailStyle);
            }
            GUI.color = previous;
            GUI.matrix = previousMatrix;
        }

        private void DrawAllGUI()
        {
            ReleaseTextFocusOnClickAway();
            if (isListeningForKey && Event.current.isKey && Event.current.keyCode != KeyCode.None)
            {
                if (ConfigToggleKey != null) ConfigToggleKey.Value = Event.current.keyCode;
                isListeningForKey = false;
                Event.current.Use();
            }

            CaptureOverlayKey(Event.current);
            bannerRect = Rect.zero;
            if (Time.time < latestWarningUntil && (ConfigBannerEnabled == null || ConfigBannerEnabled.Value))
            {
                DrawWarningBanner();
            }

            DrawPlayerOverlay();
            DrawLauncherButton();

            if (!ShowUI) return;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            InitStyles();
            GUI.BringWindowToFront(8888);

            // Keep the overlay within the game view, including on portrait or narrow resolutions.
            windowRect.width = Mathf.Min(windowRect.width, Mathf.Max(280f, Screen.width - 20f));
            windowRect.height = Mathf.Min(windowRect.height, Mathf.Max(260f, Screen.height - 20f));
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - windowRect.width));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - windowRect.height));

            windowRect = GUI.Window(
                8888,
                windowRect,
                DrawWindowContent,
                GUIContent.none,
                windowStyle ?? GUI.skin.window
            );

            DrawModPage();
            DrawLanguagePage();
            DrawTabDropdown();
            DrawLogListWindow();
            DrawPickerListWindow();
        }

        private void DrawNavTab(string text, int page)
        {
            bool active = page == 1 ? currentPage >= 1 : currentPage == page; // the config page belongs to Color & Settings
            if (GUILayout.Button(text, (active ? navTabActiveStyle : navTabStyle) ?? GUI.skin.button, GUILayout.Height(Sz(30f))))
                currentPage = page;
            Rect rect = GUILayoutUtility.GetLastRect();
            Color previous = GUI.color;
            GUI.color = active ? MenuAccent : new Color(1f, 1f, 1f, 0.12f);
            GUI.DrawTexture(new Rect(rect.x + 4f, rect.yMax - (active ? 3f : 1f), rect.width - 8f, active ? 3f : 1f), Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void DrawWindowContent(int windowID)
        {
            ApplySearchState();
            float cornerInset = ConfigCornerRadius != null ? Mathf.Clamp(ConfigCornerRadius.Value, 0, 20) : 8f;
            Color previous = GUI.color;
            // Accent line along the top edge, inset so it stays inside the rounded corners.
            DrawMenuLine(new Rect(cornerInset, 0f, Mathf.Max(1f, windowRect.width - cornerInset * 2f), 3f));
            GUI.color = previous;

            // Title row: mod name on the left, version and menu key on the right.
            Rect titleRow = GUILayoutUtility.GetRect(1f, Sz(30f), GUILayout.ExpandWidth(true));
            DrawMenuShadowText(new Rect(titleRow.x, titleRow.y + 2f, titleRow.width, titleRow.height), "BadScoutWatcher", menuTitleStyle ?? GUI.skin.label, Color.white);
            float languageEnd = DrawLanguageButton(titleRow);
            DrawConfigButton(titleRow, languageEnd);

            // Close button (X) in the top-right corner; same effect as the menu key.
            float closeWidth = Sz(30f);
            float closeHeight = Sz(24f);
            Rect closeRect = new Rect(titleRow.xMax - closeWidth, titleRow.y + 2f + (titleRow.height - closeHeight) * 0.5f, closeWidth, closeHeight);
            if (GUI.Button(closeRect, "X", flatButtonStyle ?? GUI.skin.button))
            {
                ShowUI = false;
                UpdateCursorState();
            }

            GUILayout.BeginHorizontal();
            DrawNavTab(Tr("Lobby Watch"), 0);
            GUILayout.Space(4);
            DrawNavTab(Tr("Color & Settings"), 1);
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            if (currentPage == 0) DrawLobbyPage();
            else if (currentPage == 1) DrawSettingsPage();
            else if (currentPage == ConfigPageIndex) DrawConfigPage();

            // Version and menu key hint, at the bottom of the window (it used to sit in the title row, where the close button is now).
            KeyCode toggleKey = ConfigToggleKey != null ? ConfigToggleKey.Value : KeyCode.F2;
            // Drawn a few pixels below its layout line, so it sits near the bottom edge of the window.
            Rect versionRow = GUILayoutUtility.GetRect(1f, Sz(16f), GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(versionRow.x, versionRow.y + Sz(6f), versionRow.width, versionRow.height), Tr("v{0}  ·  {1} to hide", PluginVersion, toggleKey), menuVersionStyle ?? GUI.skin.label);

            GUI.DragWindow();
        }
    }
}
