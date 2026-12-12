using BepInEx.Configuration;
using UnityEngine;

namespace BadScoutWatcher
{
    // A small "BSW" box in the top-right corner of the screen. Clicking it opens the main menu. It is only drawn while the menu
    // is closed, it can be turned off in Settings > General, and an optional key (Settings > Keybinds) turns it on and off.
    // Drag it to move it (the position is saved); Settings > General has a button that puts it back. It can only be used while the
    // game shows the mouse cursor; with the cursor locked, use the menu key.
    public partial class BadScoutWatcherPlugin
    {
        public static ConfigEntry<bool>? ConfigLauncherEnabled;
        public static ConfigEntry<KeyCode>? ConfigLauncherKey;
        public static ConfigEntry<float>? ConfigLauncherX;
        public static ConfigEntry<float>? ConfigLauncherY;
        private static bool listeningLauncherKey;

        private static float LauncherWidth => 54f * LauncherSize;    // UI size: Launcher button
        private static float LauncherHeight => 28f * LauncherSize;
        private const float LauncherMargin = 12f;
        private const float LauncherDragThreshold = 4f;

        private static Vector2 launcherPosition = new Vector2(-1f, -1f);
        private static bool launcherPositionLoaded;
        private static bool launcherPressed;
        private static bool launcherDragging;
        private static Vector2 launcherGrabOffset;
        private static Vector2 launcherPressStart;

        private void BindLauncherConfig()
        {
            ConfigLauncherColor = Config.Bind("Launcher", "ButtonColor", new Color(0.10f, 0.10f, 0.12f, 1f), "Color of the small launcher box in the top-right corner (it gets lighter when the mouse is over it).");
            ConfigLauncherEnabled = Config.Bind("Launcher", "Enabled", true, "Show a small box in the top-right corner that opens the menu when clicked.");
            ConfigLauncherKey = Config.Bind("Keybinds", "ToggleLauncher", KeyCode.None, "Key that shows or hides the small launcher box. None = no key.");
            ConfigLauncherX = Config.Bind("Launcher", "X", -1f, "Launcher box left edge in pixels (-1 = top-right corner). Drag the box to move it.");
            ConfigLauncherY = Config.Bind("Launcher", "Y", -1f, "Launcher box top edge in pixels (-1 = top-right corner). Drag the box to move it.");
        }

        // Called every frame from Update.
        private void HandleLauncherHotkey()
        {
            if (listeningLauncherKey) return;
            if (ConfigLauncherKey != null && ConfigLauncherKey.Value != KeyCode.None && Input.GetKeyDown(ConfigLauncherKey.Value) && ConfigLauncherEnabled != null)
                ConfigLauncherEnabled.Value = !ConfigLauncherEnabled.Value;
        }

        internal static void ResetLauncherPosition()
        {
            launcherPosition = new Vector2(-1f, -1f);
            launcherPressed = false;
            launcherDragging = false;
            if (ConfigLauncherX != null) ConfigLauncherX.Value = -1f;
            if (ConfigLauncherY != null) ConfigLauncherY.Value = -1f;
        }

        private static Rect LauncherRect()
        {
            if (!launcherPositionLoaded)
            {
                launcherPositionLoaded = true;
                if (ConfigLauncherX != null && ConfigLauncherY != null && ConfigLauncherX.Value >= 0f && ConfigLauncherY.Value >= 0f)
                    launcherPosition = new Vector2(ConfigLauncherX.Value, ConfigLauncherY.Value);
            }
            float x = launcherPosition.x >= 0f ? launcherPosition.x : Screen.width - LauncherWidth - LauncherMargin;
            float y = launcherPosition.y >= 0f ? launcherPosition.y : LauncherMargin;
            // Always keep the box on the screen, also after a resolution change.
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, Screen.width - LauncherWidth));
            y = Mathf.Clamp(y, 0f, Mathf.Max(0f, Screen.height - LauncherHeight));
            return new Rect(x, y, LauncherWidth, LauncherHeight);
        }

        private Texture2D? launcherTexture;
        private int launcherTextureRadius = -1;
        private int launcherTextureWidth, launcherTextureHeight;

        // The launcher box with rounded corners (the same roundness as the menu, at most 12 px). The rounded shape is a white texture of the exact
        // size of the box, tinted by GUI.color; a rainbow wave is drawn as strips in the middle with the two rounded ends cut from the texture.
        private void DrawLauncherFill(Rect rect, Color baseColor, string effect, bool hover, int radius)
        {
            int textureWidth = Mathf.RoundToInt(rect.width), textureHeight = Mathf.RoundToInt(rect.height);
            if (launcherTexture == null || launcherTextureRadius != radius || launcherTextureWidth != textureWidth || launcherTextureHeight != textureHeight)
            {
                if (launcherTexture != null) Destroy(launcherTexture);
                launcherTexture = CreateRoundedTexture(textureWidth, textureHeight, Color.white, radius);
                launcherTextureRadius = radius;
                launcherTextureWidth = textureWidth;
                launcherTextureHeight = textureHeight;
            }
            float alpha = hover ? 0.95f : 0.85f;
            Color Tint(Color c, float lighten) => new Color(Mathf.Clamp01(c.r + lighten), Mathf.Clamp01(c.g + lighten), Mathf.Clamp01(c.b + lighten), alpha);
            float speed = EffectSpeedOf(12);

            if (effect == ColorEffectNames[2])
            {
                float lighten = hover ? 0.08f : 0f;
                float cap = Mathf.Max(1f, radius);
                float uv = cap / rect.width;
                GUI.color = Tint(EffectColor(baseColor, effect, speed, 0f), lighten);
                GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y, cap, rect.height), launcherTexture, new Rect(0f, 0f, uv, 1f));
                GUI.color = Tint(EffectColor(baseColor, effect, speed, 1f), lighten);
                GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - cap, rect.y, cap, rect.height), launcherTexture, new Rect(1f - uv, 0f, uv, 1f));
                float middle = rect.width - cap * 2f;
                int count = Mathf.Max(1, Mathf.CeilToInt(middle / EffectSegmentWidth));
                float step = middle / count;
                for (int i = 0; i < count; i++)
                {
                    float position = (cap + (i + 0.5f) * step) / rect.width;
                    GUI.color = Tint(EffectColor(baseColor, effect, speed, position), lighten);
                    GUI.DrawTexture(new Rect(rect.x + cap + i * step, rect.y, step + 0.5f, rect.height), Texture2D.whiteTexture);
                }
            }
            else if (effect == ColorEffectNames[1])
            {
                GUI.color = Tint(EffectColor(baseColor, effect, speed, 0f), hover ? 0.08f : 0f);
                GUI.DrawTexture(rect, launcherTexture);
            }
            else
            {
                GUI.color = hover
                    ? new Color(Mathf.Clamp01(baseColor.r + 0.10f), Mathf.Clamp01(baseColor.g + 0.10f), Mathf.Clamp01(baseColor.b + 0.14f), 0.95f)
                    : new Color(baseColor.r, baseColor.g, baseColor.b, 0.85f);
                GUI.DrawTexture(rect, launcherTexture);
            }
        }

        private void DrawLauncherButton()
        {
            if (ShowUI || ConfigLauncherEnabled == null || !ConfigLauncherEnabled.Value)
            {
                launcherPressed = false;
                launcherDragging = false;
                return;
            }

            Rect rect = LauncherRect();
            Event e = Event.current;

            // Press on the box, drag to move it, release without moving to open the menu.
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                launcherPressed = true;
                launcherDragging = false;
                launcherGrabOffset = e.mousePosition - new Vector2(rect.x, rect.y);
                launcherPressStart = e.mousePosition;
                e.Use();
            }
            else if (launcherPressed && e.type == EventType.MouseDrag)
            {
                if (!launcherDragging && (e.mousePosition - launcherPressStart).magnitude >= LauncherDragThreshold) launcherDragging = true;
                if (launcherDragging)
                {
                    launcherPosition = e.mousePosition - launcherGrabOffset;
                    rect = LauncherRect();
                    launcherPosition = new Vector2(rect.x, rect.y);
                }
                e.Use();
            }
            else if (launcherPressed && e.type == EventType.MouseUp && e.button == 0)
            {
                launcherPressed = false;
                if (launcherDragging)
                {
                    launcherDragging = false;
                    if (ConfigLauncherX != null) ConfigLauncherX.Value = launcherPosition.x;
                    if (ConfigLauncherY != null) ConfigLauncherY.Value = launcherPosition.y;
                }
                else
                {
                    ShowUI = true;
                    UpdateCursorState();
                }
                e.Use();
            }

            bool hover = rect.Contains(e.mousePosition) || launcherDragging;
            Color previous = GUI.color;
            Color baseColor = ConfigLauncherColor != null ? ConfigLauncherColor.Value : new Color(0.10f, 0.10f, 0.12f, 1f);
            string effect = EffectOf(12);
            bool animated = HasEffect(effect);
            int radius = Mathf.Clamp(ConfigLauncherCornerRadius != null ? ConfigLauncherCornerRadius.Value : 0, 0, 12);
            DrawLauncherFill(rect, baseColor, effect, hover, radius);
            // The line on top stays inside the rounded corners.
            DrawMenuLine(new Rect(rect.x + radius, rect.y, Mathf.Max(1f, rect.width - radius * 2f), 2f));
            GUI.color = previous;

            if (launcherStyle == null)
            {
                launcherStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0)
                };
            }
            launcherStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(14f * LauncherSize));
            // Dark text on a light color so the letters stay readable whatever color is chosen.
            bool lightBox = baseColor.r * 0.299f + baseColor.g * 0.587f + baseColor.b * 0.114f > 0.6f;
            Color textColor = lightBox && !animated ? new Color(0.03f, 0.07f, 0.09f, 1f) : Color.white;
            if (animated)
            {
                // The color keeps changing, so the letters get a dark shadow and stay readable on every color.
                GUI.color = new Color(0f, 0f, 0f, 0.65f);
                GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), "BSW", launcherStyle);
            }
            GUI.color = hover ? textColor : new Color(textColor.r, textColor.g, textColor.b, 0.85f);
            GUI.Label(rect, "BSW", launcherStyle);
            GUI.color = previous;
        }

        private static GUIStyle? launcherStyle;
    }
}
