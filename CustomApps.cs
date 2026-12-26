using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Launchpad
{
    /// <summary>
    /// Programs the user added by hand (Gear > Add app, or dropped on WAL), for .exe files that
    /// Windows doesn't list as installed apps. Kept only on this PC in %LOCALAPPDATA%\WAL\custom-apps.json.
    /// </summary>
    internal static class CustomApps
    {
        public static readonly string[] Extensions = { ".exe", ".lnk", ".bat", ".cmd" };

        private static readonly object Gate = new();
        private static string FilePath => Path.Combine(LaunchpadSettings.Dir, "custom-apps.json");
        private static string PendingPath => Path.Combine(LaunchpadSettings.Dir, "pending-add.txt");

        public static bool IsSupported(string path)
        {
            try
            {
                return !string.IsNullOrWhiteSpace(path) && File.Exists(path) &&
                       Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) &&
                       !string.Equals(Path.GetFullPath(path), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Added programs whose file is still there (a missing USB drive just hides them).</summary>
        public static List<AppItem> Items() => Paths().Where(File.Exists).Select(ToItem).ToList();

        public static AppItem ToItem(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            return new AppItem { Name = name, Id = path, Target = path, Initials = AppCatalog.MakeInitials(name) };
        }

        public static void Add(string path)
        {
            lock (Gate)
            {
                var list = Paths();
                if (list.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
                list.Add(path);
                Save(list);
            }
        }

        public static void Remove(string path)
        {
            lock (Gate)
            {
                var list = Paths();
                if (list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0) Save(list);
            }
        }

        private static List<string> Paths()
        {
            lock (Gate)
            {
                try
                {
                    if (File.Exists(FilePath))
                        return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new List<string>();
                }
                catch
                {
                    // A broken file just means no added apps.
                }
                return new List<string>();
            }
        }

        private static void Save(List<string> list)
        {
            try
            {
                Directory.CreateDirectory(LaunchpadSettings.Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Not fatal: the app stays in the list until WAL quits.
            }
        }

        // ---- Files dropped on WAL.exe or its shortcut, handed to the copy that's already running ----

        public static void QueuePending(IEnumerable<string> paths)
        {
            try
            {
                Directory.CreateDirectory(LaunchpadSettings.Dir);
                File.AppendAllLines(PendingPath, paths.Select(Path.GetFullPath));
            }
            catch
            {
                // Nothing to add then.
            }
        }

        public static List<string> TakePending()
        {
            try
            {
                if (!File.Exists(PendingPath)) return new List<string>();
                var lines = File.ReadAllLines(PendingPath);
                File.Delete(PendingPath);
                return lines.Where(IsSupported).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }
    }
}
