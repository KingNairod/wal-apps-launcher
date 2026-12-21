using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Launchpad
{
    /// <summary>User choices, saved in %LOCALAPPDATA%\Launchpad\settings.json.</summary>
    internal sealed class LaunchpadSettings
    {
        /// <summary>blur, wallpaper, image, or a solid color key (dark, black, navy, purple, green).</summary>
        public string Background { get; set; } = "blur";
        public string ImagePath { get; set; }
        /// <summary>How dark the tint over blur, wallpaper or picture is (0 to 1).</summary>
        public double Dim { get; set; } = 0.69;
        public bool ShowMostUsed { get; set; } = true;

        internal static string Dir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad");

        private static string FilePath => Path.Combine(Dir, "settings.json");

        public static LaunchpadSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<LaunchpadSettings>(File.ReadAllText(FilePath)) ?? new LaunchpadSettings();
            }
            catch
            {
                // A broken file just means defaults.
            }
            return new LaunchpadSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Not fatal: the choice still applies until the launcher quits.
            }
        }
    }

    /// <summary>Loads background pictures once and reuses them until the file changes.</summary>
    internal static class BackgroundPicture
    {
        private static string _cachedKey;
        private static System.Windows.Media.Imaging.BitmapImage _cached;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern bool SystemParametersInfo(int action, int param, System.Text.StringBuilder value, int winIni);

        public static string WallpaperPath()
        {
            try
            {
                var sb = new System.Text.StringBuilder(520);
                if (SystemParametersInfo(0x0073 /* SPI_GETDESKWALLPAPER */, sb.Capacity, sb, 0) && File.Exists(sb.ToString()))
                    return sb.ToString();
            }
            catch
            {
                // Fall through.
            }
            // Slideshows and some themes only keep Windows' own copy.
            string transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes\TranscodedWallpaper");
            return File.Exists(transcoded) ? transcoded : null;
        }

        /// <param name="small">Decode at low resolution: enough for a blurred picture, and much faster.</param>
        public static System.Windows.Media.Imaging.BitmapImage Load(string path, bool small)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + small;
                if (key == _cachedKey) return _cached;

                var image = new System.Windows.Media.Imaging.BitmapImage();
                using (var stream = File.OpenRead(path))   // stream: works for files without an extension too
                {
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = small ? 960 : (int)Math.Min(3840, System.Windows.SystemParameters.PrimaryScreenWidth * 1.5);
                    image.StreamSource = stream;
                    image.EndInit();
                }
                image.Freeze();
                _cachedKey = key;
                _cached = image;
                return image;
            }
            catch
            {
                return null;
            }
        }
    }

    internal sealed class UsageEntry
    {
        public int Count { get; set; }
        public DateTime LastUtc { get; set; }
    }

    /// <summary>
    /// Counts launches from Launchpad, kept only on this PC in %LOCALAPPDATA%\Launchpad\usage.json.
    /// Recent use counts more: a launch loses half its weight every 30 days.
    /// </summary>
    internal static class Usage
    {
        private static Dictionary<string, UsageEntry> _data;
        private static string FilePath => Path.Combine(LaunchpadSettings.Dir, "usage.json");

        private static Dictionary<string, UsageEntry> Data
        {
            get
            {
                if (_data != null) return _data;
                try
                {
                    if (File.Exists(FilePath))
                        _data = JsonSerializer.Deserialize<Dictionary<string, UsageEntry>>(File.ReadAllText(FilePath));
                }
                catch
                {
                    // Start fresh.
                }
                _data ??= new Dictionary<string, UsageEntry>();
                return _data;
            }
        }

        public static double Score(string id)
        {
            if (id == null || !Data.TryGetValue(id, out var e) || e.Count <= 0) return 0;
            double days = Math.Max(0, (DateTime.UtcNow - e.LastUtc).TotalDays);
            return e.Count * Math.Pow(0.5, days / 30);
        }

        public static void Record(string id)
        {
            if (id == null) return;
            if (!Data.TryGetValue(id, out var e)) Data[id] = e = new UsageEntry();
            e.Count++;
            e.LastUtc = DateTime.UtcNow;
            Save();
        }

        public static void Forget(string id)
        {
            if (id != null && Data.Remove(id)) Save();
        }

        public static void Clear()
        {
            Data.Clear();
            Save();
        }

        public static List<AppItem> Top(IEnumerable<AppItem> apps, int count) =>
            apps.Select(a => (app: a, score: Score(a.Id)))
                .Where(t => t.score > 0)
                .OrderByDescending(t => t.score)
                .Take(count)
                .Select(t => t.app)
                .ToList();

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(LaunchpadSettings.Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Data));
            }
            catch
            {
                // Not fatal.
            }
        }
    }
}
