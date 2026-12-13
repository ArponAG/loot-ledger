namespace LootLedger
{
    using GameHelper;
    using Newtonsoft.Json;

    // item name -> art path -> png made by tools/export_icons.py from the player's own game files
    internal sealed class Icons
    {
        private readonly string dir;
        private readonly string learnedPath;
        private readonly Dictionary<string, string> art = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> learned = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (IntPtr Ptr, string File)> loaded = new(StringComparer.OrdinalIgnoreCase);
        private bool dirty;

        public Icons(string pluginDir)
        {
            this.dir = Path.Join(pluginDir, "icons");
            this.learnedPath = Path.Join(pluginDir, "config", "art.json");
            Merge(this.art, Path.Join(pluginDir, "default-art.json"));
            Merge(this.learned, this.learnedPath);
            foreach (var kv in this.learned)
            {
                this.art[kv.Key] = kv.Value;
            }
        }

        public IEnumerable<string> CurrencyNames =>
            this.art.Where(kv => kv.Value.Contains("/Currency/", StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key);

        public int Available => Directory.Exists(this.dir) ? Directory.GetFiles(this.dir, "*.png").Length : 0;

        // remember art paths of items we see, so the export script can grab them next time
        public void Learn(string name, string artPath)
        {
            if (artPath.Length == 0 || (this.art.TryGetValue(name, out var known) && known == artPath))
            {
                return;
            }

            this.art[name] = artPath;
            this.learned[name] = artPath;
            this.dirty = true;
        }

        public void Save()
        {
            if (!this.dirty)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.learnedPath)!);
                File.WriteAllText(this.learnedPath, JsonConvert.SerializeObject(this.learned, Formatting.Indented));
                this.dirty = false;
            }
            catch
            {
            }
        }

        // render thread only
        public IntPtr Get(string name)
        {
            if (this.loaded.TryGetValue(name, out var hit))
            {
                return hit.Ptr;
            }

            var ptr = IntPtr.Zero;
            var file = string.Empty;
            if (this.art.TryGetValue(name, out var artPath))
            {
                file = Path.Join(this.dir, Path.GetFileNameWithoutExtension(artPath).ToLowerInvariant() + ".png");
                if (File.Exists(file))
                {
                    try
                    {
                        Core.Overlay.AddOrGetImagePointer(file, false, out ptr, out _, out _);
                    }
                    catch
                    {
                        ptr = IntPtr.Zero;
                    }
                }
            }

            // also caches misses, so we don't hit the disk every frame
            this.loaded[name] = (ptr, ptr == IntPtr.Zero ? string.Empty : file);
            return ptr;
        }

        public void Unload()
        {
            foreach (var (ptr, file) in this.loaded.Values)
            {
                if (ptr != IntPtr.Zero)
                {
                    Core.Overlay.RemoveImage(file);
                }
            }

            this.loaded.Clear();
        }

        private static void Merge(Dictionary<string, string> into, string file)
        {
            try
            {
                if (File.Exists(file) &&
                    JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(file)) is { } data)
                {
                    foreach (var kv in data)
                    {
                        into[kv.Key] = kv.Value;
                    }
                }
            }
            catch
            {
            }
        }
    }
}
