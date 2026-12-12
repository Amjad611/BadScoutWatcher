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
        private void DrawLobbyPage()
        {
            // The two host toggles and Refresh share one row when they fit; longer translations stack the second
            // toggle on its own row so no label wraps out of the box.
            string autoKickLabel = Tr("Auto-Kick (Host)");
            string floodLabel = Tr("Anti-Item Flooding (Host)");
            string refreshLabel = Tr("Refresh");
            GUIStyle measure = toggleLabelStyle ?? GUI.skin.label;
            GUIStyle refreshStyle = flatButtonStyle ?? GUI.skin.button;
            float needed = measure.CalcSize(new GUIContent(autoKickLabel)).x + measure.CalcSize(new GUIContent(floodLabel)).x
                         + Sz(16f) * 2f + 30f + Mathf.Max(Sz(84f), refreshStyle.CalcSize(new GUIContent(refreshLabel)).x + 8f) + 40f;
            bool stacked = needed > windowRect.width;

            GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
            GUILayout.BeginHorizontal();
            bool autoKick = DrawCustomToggle(ConfigAutoKick != null && ConfigAutoKick.Value, autoKickLabel);
            if (ConfigAutoKick != null) ConfigAutoKick.Value = autoKick;

            if (!stacked)
            {
                bool itemDeleteInline = DrawCustomToggle(ConfigItemDeletion != null && ConfigItemDeletion.Value, floodLabel);
                if (ConfigItemDeletion != null) ConfigItemDeletion.Value = itemDeleteInline;
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(refreshLabel, refreshStyle, GUILayout.MinWidth(Sz(84f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
            {
                PollPhotonLobbyPlayers();
                CleanupDisconnectedPlayers();
            }
            GUILayout.EndHorizontal();
            if (stacked)
            {
                bool itemDelete = DrawCustomToggle(ConfigItemDeletion != null && ConfigItemDeletion.Value, floodLabel);
                if (ConfigItemDeletion != null) ConfigItemDeletion.Value = itemDelete;
            }
            GUILayout.EndVertical();

            GUILayout.Space(4);

            int flaggedCount = Players.Values.Count(p => p != null && p.Offenses.Count > 0);
            int eventCount = Players.Values.Where(p => p != null).Sum(p => p.Offenses.Count);
            int remoteCount = Players.Values.Count(p => p != null && p.NetPlayer != null && !p.NetPlayer.IsLocal);
            int syncedRemoteCount = Players.Values.Count(p => p != null && p.NetPlayer != null && !p.NetPlayer.IsLocal && p.LastSyncSampleTime >= 0f);
            GUILayout.BeginHorizontal(bubbleStyle ?? GUI.skin.box);
            Color connectionColor = PhotonNetwork.IsConnected ? new Color(0.35f, 1f, 0.55f) : new Color(1f, 0.55f, 0.45f);
            GUI.color = connectionColor;
            GUILayout.Label(PhotonNetwork.IsConnected ? Tr("● LIVE") : Tr("● OFFLINE"), MenuLabel, GUILayout.Width(Sz(96f)));
            GUI.color = Color.white;
            GUILayout.Label(Tr("Players {0}   Flags {1}   Events {2}", Players.Count, flaggedCount, eventCount), MenuLabel);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(bubbleStyle ?? GUI.skin.box);
            GUILayout.Label(Tr("Remote sync: {0}/{1}", syncedRemoteCount, remoteCount), MenuLabel);
            GUILayout.EndHorizontal();

            if (remoteCount == 0 && Players.Count > 0)
            {
                GUI.color = new Color(1f, 0.78f, 0.35f);
                GUILayout.Label(Tr("No remote players connected; local movement and landing checks are active."), MenuLabel);
                GUI.color = Color.white;
            }

            // Fill exactly the space left in the window so the bottom margin matches the side margins.
            scrollPos = GUILayout.BeginScrollView(scrollPos, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            // Unity narrows the content by itself when the vertical scrollbar is shown and uses the full width when it is not. The cards were
            // only covered by the scrollbar because one row was wider than the view (see blockWidth below), so no extra strip is reserved.
            // Remember how wide the cards can be (known after the first layout pass) so a row can shrink its name block instead of
            // making the whole scroll area wider than its view.
            Rect widthProbe = GUILayoutUtility.GetRect(1f, 0f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && widthProbe.width > 1f) lobbyContentWidth = widthProbe.width;

            if (Players.Count == 0)
            {
                GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
                GUILayout.Label(PhotonNetwork.IsConnected ? Tr("No players are being tracked yet.") : Tr("Not connected to Photon. Join a lobby to track players."), MenuLabel);
                if (PhotonNetwork.IsConnected)
                    GUILayout.Label(Tr("If other players are present, wait for their character sync packets."), MenuLabel);
                GUILayout.EndVertical();
            }

            foreach (var kvp in Players
                .OrderByDescending(entry => entry.Value.ThreatScore >= 100)
                .ThenByDescending(entry => IsPlayerHost(entry.Value))
                .ThenByDescending(entry => entry.Value.ThreatScore)
                .ThenBy(entry => entry.Value.PlayerName))
            {
                PlayerData p = kvp.Value;
                if (p == null) continue;

                GUILayout.BeginVertical(bubbleStyle ?? GUI.skin.box);
                GUILayout.BeginHorizontal();

                string displayName = StreamerOn ? StreamerLabel(p) : string.IsNullOrEmpty(p.PlayerName) ? Tr("Unknown Scout") : RichClip(p.RawName, 40);
                // Platform logo first, then the name, in one block that is 230 px wide in total (the width the name alone used to take),
                // so the Mods button stays where it was before the logos were added and the row does not get wider.
                PlatformOf(p, out string badgeKey, out string badgeRaw);
                float badgeSpace = badgeKey.Length > 0 || badgeRaw.Length > 0 ? Sz(24f) + 6f + Sz(5f) : 0f; // logo + its spacing + a small gap before the name
                // 230 px when there is room. With the [HOST] and [LOCAL] tags (or [TRUSTED], or the Blacklist button) the row would be wider than
                // the window, which made the whole scroll area wider than its view and cut every card off on the right (square right corners,
                // clipped Blacklist/Ban buttons and [LOCAL]); so the block shrinks to what is left.
                float blockWidth = Sz(230f);
                bool compactTags = false;
                if (lobbyContentWidth > 1f)
                {
                    bool isHostRow = IsPlayerHost(p), isLocalRow = p.NetPlayer != null && p.NetPlayer.IsLocal;
                    bool blacklistShown = p.NetPlayer != null && !p.NetPlayer.IsLocal && !isHostRow;
                    float cardInner = lobbyContentWidth - (bubbleStyle != null ? bubbleStyle.padding.horizontal : 16f) - Sz(8f);
                    float fixedRight = Sz(90f) + (blacklistShown ? Sz(96f) : 0f) + Sz(12f);
                    float minBlock = badgeSpace + Sz(56f);
                    float tagsEven = ((isHostRow ? 1 : 0) + (isLocalRow ? 1 : 0) + (p.IsTrusted ? 1 : 0)) * (RowTagWidth() + 4f);
                    blockWidth = cardInner - fixedRight - tagsEven;
                    if (blockWidth < minBlock)
                    {
                        // Menu too small for equal-width tags: each tag takes only its own text width so the name still fits.
                        compactTags = true;
                        float tagsCompact = (isHostRow ? RowTagWidth(Tr("[HOST]"), true) + 4f : 0f) + (isLocalRow ? RowTagWidth(Tr("[LOCAL]"), true) + 4f : 0f) + (p.IsTrusted ? RowTagWidth(Tr("[TRUSTED]"), true) + 4f : 0f);
                        blockWidth = cardInner - fixedRight - tagsCompact;
                    }
                    blockWidth = Mathf.Clamp(blockWidth, minBlock, Sz(230f));
                }
                float nameWidth = Mathf.Clamp(MenuLabel.CalcSize(new GUIContent(displayName)).x + 4f, Sz(40f), Mathf.Max(Sz(40f), blockWidth - badgeSpace));
                GUILayout.BeginHorizontal(GUILayout.Width(blockWidth));
                DrawPlatformBadge(p);
                if (badgeSpace > 0f) GUILayout.Space(Sz(5f));
                // The name is cut off at the edge of its own box (never drawn over the Mods button) when the menu is small.
                Rect nameRect = GUILayoutUtility.GetRect(nameWidth, Sz(24f), GUILayout.Width(nameWidth), GUILayout.Height(Sz(24f)));
                GUI.BeginGroup(nameRect);
                GUI.Label(new Rect(0f, 0f, nameRect.width, nameRect.height), displayName, RowTextStyle(false));
                GUI.EndGroup();
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                // The Mods button is centred in the same 24 px line as the logo and the name, then lifted about 3 px to match their text.
                GUILayout.BeginVertical(GUILayout.Height(Sz(24f)));
                GUILayout.FlexibleSpace();
                bool modButtonClicked = DrawModButton(p);
                GUILayout.Space(Sz(6f));
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                if (modButtonClicked) ToggleModPage(p);
                // With a Blacklist button the buttons stay at the right edge. Without one, the [HOST]/[LOCAL]/[TRUSTED] tags follow the
                // Mods button closely instead of sitting at the far right with a wide gap in between.
                bool blacklistInRow = p.NetPlayer != null && !p.NetPlayer.IsLocal && !IsPlayerHost(p);
                if (blacklistInRow) GUILayout.FlexibleSpace();
                else GUILayout.Space(Sz(9f));
                if (p.NetPlayer != null && !p.NetPlayer.IsLocal && !IsPlayerHost(p)
                    && GUILayout.Button(IsBlacklisted(p) ? Tr("Unblacklist") : Tr("Blacklist"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(80f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                    ToggleBlacklist(p);
                if (IsPlayerHost(p))
                {
                    GUI.color = new Color32(0, 255, 255, 255);
                    DrawRowTag(Tr("[HOST]"), compactTags || !blacklistInRow);
                    if (!blacklistInRow) GUILayout.Space(Sz(8f));
                    GUI.color = Color.white;
                }
                if (p.NetPlayer != null && p.NetPlayer.IsLocal)
                {
                    GUI.color = new Color32(190, 190, 200, 255);
                    DrawRowTag(Tr("[LOCAL]"), compactTags || !blacklistInRow);
                    if (!blacklistInRow) GUILayout.Space(Sz(8f));
                    GUI.color = Color.white;
                }
                if (p.IsTrusted)
                {
                    GUI.color = new Color32(0, 255, 0, 255);
                    DrawRowTag(Tr("[TRUSTED]"), compactTags || !blacklistInRow);
                    if (!blacklistInRow) GUILayout.Space(Sz(8f));
                    GUI.color = Color.white;
                }
                if (!blacklistInRow) GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                Color statusColor;
                string tierName;

                if (p.ThreatScore >= 100)
                {
                    tierName = Tr("Cheating");
                    statusColor = new Color32(255, 0, 255, 255);
                }
                else if (p.ThreatScore >= 75)
                {
                    tierName = Tr("High risk");
                    statusColor = new Color32(255, 0, 0, 255);
                }
                else if (p.ThreatScore >= 50)
                {
                    tierName = Tr("Medium risk");
                    statusColor = new Color32(255, 165, 0, 255);
                }
                else if (p.ThreatScore >= 25)
                {
                    tierName = Tr("Low risk");
                    statusColor = new Color32(0, 255, 0, 255);
                }
                else
                {
                    tierName = Tr("Clean");
                    statusColor = new Color32(217, 217, 230, 255);
                }

                string statusText = $"{p.ThreatScore}% ({tierName})";

                // The host and trusted players get no danger meter, mute button or kick button.
                bool showControls = !(p.IsTrusted || IsPlayerHost(p));

                // The host needs no Trust button, so a host row has no button row (and no empty gap) at all.
                // Trust and Kick only mean something for the room host, so clients do not get them.
                bool localIsHost = PhotonNetwork.IsMasterClient;
                bool showTrust = localIsHost && !IsPlayerHost(p);
                bool showButtonRow = showControls || showTrust;
                if (showButtonRow) GUILayout.BeginHorizontal();
                if (showControls)
                {
                    GUI.color = statusColor;
                    GUILayout.Label(statusText, MenuLabel, GUILayout.MinWidth(Sz(100f)), GUILayout.ExpandWidth(false));
                    GUI.color = Color.white;
                }
                if (showButtonRow) GUILayout.FlexibleSpace();

                if (showTrust && GUILayout.Button(p.IsTrusted ? Tr("Untrust") : Tr("Trust"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(80f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                {
                    p.IsTrusted = !p.IsTrusted;
                    LobbyLogger.Record("TRUST", $"{p.PlayerName} (actor {p.ActorNumber}) {(p.IsTrusted ? "trusted" : "untrusted")}");
                }
                if (showControls && GUILayout.Button(p.IsMuted ? Tr("Unmute") : Tr("Mute"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(76f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f))))
                {
                    p.IsMuted = !p.IsMuted;
                    ApplyVoiceMuteState(p);
                    LobbyLogger.Record("MUTE", $"{p.PlayerName} (actor {p.ActorNumber}) {(p.IsMuted ? "muted" : "unmuted")}");
                }
                if (showControls && localIsHost && GUILayout.Button(Tr("Kick"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f)))) ExecuteKick(p, false);
                if (showControls && localIsHost && GUILayout.Button(Tr("Ban"), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(56f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f)))) ExecuteKick(p, true);
                if (showButtonRow) GUILayout.EndHorizontal();

                if (showControls) DrawThreatBar(p.ThreatScore, statusColor);

                GUILayout.BeginHorizontal();
                if (p.Offenses.Count > 0)
                {
                    Offense latest = p.Offenses[0];
                    GUI.color = statusColor;
                    GUILayout.Label(Tr("Latest: {0}  +{1}  ·  {2}", latest.Detector, latest.Points, latest.Timestamp), MenuLabel, GUILayout.ExpandWidth(true));
                    GUI.color = Color.white;
                    p.ShowEvidenceHistory = GUILayout.Toggle(p.ShowEvidenceHistory, Tr("History ({0})", p.Offenses.Count), flatButtonStyle ?? GUI.skin.button, GUILayout.MinWidth(Sz(120f)), GUILayout.ExpandWidth(false), GUILayout.MinHeight(Sz(20f)));
                    GUILayout.EndHorizontal();
                    GUILayout.Label(latest.Description, MenuLabel);
                }
                else
                {
                    GUI.color = new Color(0.78f, 0.78f, 0.82f);
                    string noDetectionMessage;
                    if (p.IsTrusted)
                        noDetectionMessage = Tr("Trusted · suspicion scoring is suppressed.");
                    else if (p.NetPlayer != null && p.NetPlayer.IsLocal)
                        noDetectionMessage = Tr("Local player · movement and landing checks are monitored.");
                    else if (p.LastSyncSampleTime < 0f)
                        noDetectionMessage = Tr("Waiting for remote movement data.");
                    else if (Time.time - p.LastSyncSampleTime > 2f)
                        noDetectionMessage = Tr("No recent movement sync received.");
                    else
                        noDetectionMessage = Tr("Movement sync active · no detections recorded.");
                    GUILayout.Label(noDetectionMessage, MenuLabel);
                    GUI.color = Color.white;
                    GUILayout.EndHorizontal();
                }

                if (p.ShowEvidenceHistory && p.Offenses.Count > 0)
                {
                    int shown = Mathf.Min(5, p.Offenses.Count);
                    for (int i = 0; i < shown; i++)
                    {
                        Offense off = p.Offenses[i];
                        GUILayout.Label($"{off.Timestamp}  ·  {off.Detector} ({off.Severity}, +{off.Points})  ·  {off.Description}", MenuLabel);
                    }
                    if (p.Offenses.Count > shown)
                        GUILayout.Label(Tr("…and {0} older event(s)", p.Offenses.Count - shown), MenuLabel);
                }

                GUILayout.EndVertical();
                // Colored stripe on the card's left edge: host cyan, trusted green, otherwise the danger tier color.
                Rect cardRect = GUILayoutUtility.GetLastRect();
                Color stripe = IsPlayerHost(p) ? new Color32(0, 255, 255, 255) : (p.IsTrusted ? new Color32(0, 255, 0, 255) : statusColor);
                Color stripePrevious = GUI.color;
                GUI.color = stripe;
                GUI.DrawTexture(new Rect(cardRect.x + 2f, cardRect.y + 5f, 4f, Mathf.Max(0f, cardRect.height - 10f)), Texture2D.whiteTexture);
                GUI.color = stripePrevious;
                GUILayout.Space(3);
            }

            GUILayout.EndScrollView();
        }

        private static void DrawThreatBar(int score, Color fillColor)
        {
            Rect barRect = GUILayoutUtility.GetRect(1f, 10f, GUILayout.ExpandWidth(true));
            GUI.color = new Color(0.08f, 0.08f, 0.10f, 1f);
            GUI.DrawTexture(barRect, Texture2D.whiteTexture);

            float fillWidth = barRect.width * Mathf.Clamp01(score / 100f);
            if (fillWidth > 0f)
            {
                GUI.color = fillColor;
                GUI.DrawTexture(new Rect(barRect.x, barRect.y, fillWidth, barRect.height), Texture2D.whiteTexture);
            }

            GUI.color = new Color(1f, 1f, 1f, 0.45f);
            foreach (float threshold in ThreatBarThresholds)
            {
                float x = barRect.x + barRect.width * threshold;
                GUI.DrawTexture(new Rect(x, barRect.y, 1f, barRect.height), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        private static GUIStyle? rowNameStyle;
        private static GUIStyle? rowTagStyleCache;
        private static GUIStyle? rowTextSource;

        // Text styles for the name and the tags of a player row: vertically centred in a 24 px line like the logo, with the text moved
        // up about 4 px (centred text moves half the bottom padding) because the font's own spacing makes centred text sit a little low.
        private static GUIStyle RowTextStyle(bool centered)
        {
            GUIStyle source = MenuLabel;
            if (rowNameStyle == null || rowTagStyleCache == null || rowTextSource != source)
            {
                rowTextSource = source;
                rowNameStyle = new GUIStyle(source) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(source.padding.left, source.padding.right, 0, Mathf.RoundToInt(Sz(2f))) };
                rowTagStyleCache = new GUIStyle(source) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(0, 0, 0, Mathf.RoundToInt(Sz(12f))) };
            }
            return centered ? rowTagStyleCache! : rowNameStyle!;
        }

        // [HOST] / [LOCAL] / [TRUSTED]: all the same width (the widest of the three, so none is cut off), text centred, and the same
        // height as the logo and the Mods button next to them, so the tags in a row line up evenly. The caller sets the colour.
        private static float lobbyContentWidth;

        private static float RowTagWidth()
        {
            GUIStyle rowTagStyle = RowTextStyle(true);
            float width = 0f;
            foreach (string tag in new[] { Tr("[HOST]"), Tr("[LOCAL]"), Tr("[TRUSTED]") })
                width = Mathf.Max(width, rowTagStyle.CalcSize(new GUIContent(tag)).x);
            return Mathf.Min(width + Sz(8f), Sz(120f));
        }

        // compact: only the tag's own text width (used when the menu is too small for equal-width tags).
        private static float RowTagWidth(string text, bool compact)
        {
            return compact ? Mathf.Min(RowTextStyle(true).CalcSize(new GUIContent(text)).x + Sz(4f), Sz(120f)) : RowTagWidth();
        }

        private static void DrawRowTag(string text, bool compact = false)
        {
            GUILayout.Label(text, RowTextStyle(true), GUILayout.Width(RowTagWidth(text, compact)), GUILayout.Height(Sz(24f)));
        }

        // The platform every player sends in the PlatformFamily property ("Windows", "Playstation", "Xbox", ...), as an icon key
        // ("pc", "ps", "xbox", "switch", "mac", "linux") plus the raw value. Key is empty when the platform is not recognised.
        private static void PlatformOf(PlayerData p, out string key, out string raw)
        {
            key = string.Empty;
            raw = string.Empty;
            try
            {
                if (p.NetPlayer?.CustomProperties == null || !p.NetPlayer.CustomProperties.TryGetValue("PlatformFamily", out object? value) || value == null) return;
                raw = value.ToString() ?? string.Empty;
                string lower = raw.ToLowerInvariant();
                if (lower.Contains("windows") || lower == "pc") key = "pc";
                else if (lower.Contains("playstation") || lower == "ps") key = "ps";
                else if (lower.Contains("xbox")) key = "xbox";
                else if (lower.Contains("switch") || lower.Contains("nintendo")) key = "switch";
                else if (lower.Contains("mac") || lower.Contains("osx")) key = "mac";
                else if (lower.Contains("linux")) key = "linux";
            }
            catch { }
        }

        // Draws the platform logo on a soft rounded-looking plate right after the name. Falls back to a short text tag when the logo is
        // unknown or cannot be loaded, and draws nothing when the player sent no platform.
        private static void DrawPlatformBadge(PlayerData p)
        {
            PlatformOf(p, out string key, out string raw);
            if (key.Length == 0 && raw.Length == 0) return;
            Texture2D? icon = key.Length > 0 ? PlatformIcon(key) : null;
            if (icon == null)
            {
                if (raw.Length == 0 || raw.Length > 12) return;
                GUI.color = new Color32(150, 155, 170, 255);
                GUILayout.Label("[" + raw + "]", MenuLabel, GUILayout.ExpandWidth(false));
                GUI.color = Color.white;
                return;
            }

            float plate = Sz(24f);
            Rect rect = GUILayoutUtility.GetRect(plate, plate, GUILayout.Width(plate), GUILayout.Height(plate), GUILayout.ExpandWidth(false));
            if (Event.current.type != EventType.Repaint) return;
            Color previous = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.10f);
            GUI.DrawTexture(rect, PlatformPlate(), ScaleMode.StretchToFill, true);
            GUI.color = Color.white;
            float pad = plate * 0.14f;
            GUI.DrawTexture(new Rect(rect.x + pad, rect.y + pad, rect.width - pad * 2f, rect.height - pad * 2f), icon, ScaleMode.ScaleToFit, true);
            GUI.color = previous;
        }
    }
}
