using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BadScoutWatcher
{
    // Platform logos shown next to a player's name (Lobby Watch page). The images are small raw RGBA files embedded in the DLL
    // (64 x 64, from UI/PlatformIcons), so the mod needs no extra files and no extra Unity module to load them.
    public partial class BadScoutWatcherPlugin
    {
        private const int PlatformIconPixels = 64;
        private static readonly Dictionary<string, Texture2D> platformIcons = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> platformIconsFailed = new HashSet<string>();
        private static Texture2D? platformPlate;

        // A white rounded square with soft edges, used (tinted and see-through) as the plate behind a platform logo.
        private static Texture2D PlatformPlate()
        {
            if (platformPlate != null) return platformPlate;
            const int size = 64;
            const float radius = 14f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Distance outside the rounded rectangle (negative inside), measured from the nearest corner centre.
                    float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                    float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                    float dx = x + 0.5f - cx;
                    float dy = y + 0.5f - cy;
                    float outside = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - outside) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }
            platformPlate = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            platformPlate.SetPixels32(pixels);
            platformPlate.Apply(false, false);
            return platformPlate;
        }

        // The platform logo for a key ("pc", "ps", "xbox", "switch", "mac", "linux"), or null when it cannot be loaded.
        private static Texture2D? PlatformIcon(string key)
        {
            // A texture Unity destroyed (for example on a scene change) compares equal to null, so it is loaded again.
            if (platformIcons.TryGetValue(key, out Texture2D? cached) && cached != null) return cached;
            if (platformIconsFailed.Contains(key)) return null;
            try
            {
                using (Stream? stream = typeof(BadScoutWatcherPlugin).Assembly.GetManifestResourceStream("BadScoutWatcher.PlatformIcons." + key + ".rgba"))
                {
                    if (stream != null)
                    {
                        var bytes = new byte[stream.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = stream.Read(bytes, read, bytes.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        if (read == PlatformIconPixels * PlatformIconPixels * 4)
                        {
                            var texture = new Texture2D(PlatformIconPixels, PlatformIconPixels, TextureFormat.RGBA32, false)
                            {
                                filterMode = FilterMode.Bilinear,
                                wrapMode = TextureWrapMode.Clamp,
                                hideFlags = HideFlags.HideAndDontSave
                            };
                            texture.LoadRawTextureData(bytes);
                            texture.Apply(false, false);
                            platformIcons[key] = texture;
                            return texture;
                        }
                    }
                }
            }
            catch { }
            platformIconsFailed.Add(key);
            return null;
        }
    }
}
