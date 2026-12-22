using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Launchpad
{
    /// <summary>
    /// Sorts apps into sections. Order of lookup:
    /// 1. the user's own choices (right-click > Move to), saved in categories.json
    /// 2. the built-in list below
    /// 3. keywords in the app's name or ID, so new installs land somewhere sensible
    /// </summary>
    internal static class Categories
    {
        public const string Other = "Other";

        public static readonly string[] Order =
        {
            "AI", "Engineering & CAD", "Creative", "Development", "Productivity",
            "Internet & Social", "Games", "Media", "Hardware & Drivers",
            "Utilities", "Accessibility", "Windows & System", Other,
        };

        private static readonly string OverridesFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WAL", "categories.json");

        private static Dictionary<string, string> _overrides;

        // Common Windows and popular apps. Anything not listed falls back to the keyword rules below.
        private static readonly Dictionary<string, string> Known = Build(new Dictionary<string, string[]>
        {
            ["AI"] = new[] { "ChatGPT", "Claude", "Copilot", "Microsoft Copilot", "Perplexity", "Ollama", "LM Studio", "Click to Do" },
            ["Development"] = new[]
            {
                "Visual Studio Code", "Visual Studio 2022", "Terminal", "Command Prompt", "Windows PowerShell",
                "Windows PowerShell (x86)", "Windows PowerShell ISE", "Windows PowerShell ISE (x86)", "PowerShell 7 (x64)",
                "Git Bash", "Git GUI", "Docker Desktop", "GitHub Desktop",
            },
            ["Productivity"] = new[]
            {
                "Word", "Excel", "PowerPoint", "Access", "Publisher", "OneNote", "Outlook", "Outlook (classic)",
                "Mail", "Calendar", "Notepad", "Sticky Notes", "Calculator", "Clock", "Microsoft To Do",
                "Power Automate", "Translator", "Weather", "OneDrive", "Notion", "Obsidian",
            },
            ["Internet & Social"] = new[]
            {
                "Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera GX", "Discord", "Slack", "Zoom",
                "Microsoft Teams", "WhatsApp", "Telegram Desktop", "LinkedIn", "Phone Link",
            },
            ["Games"] = new[]
            {
                "Steam", "Epic Games Launcher", "EA", "Battle.net", "Ubisoft Connect", "GOG GALAXY",
                "Rockstar Games Launcher", "Riot Client", "Minecraft Launcher", "Roblox Player", "Xbox", "XBOX", "Game Bar",
            },
            ["Media"] = new[]
            {
                "Media Player", "Windows Media Player Legacy", "Spotify", "VLC media player", "Camera", "Photos",
                "Sound Recorder", "Snipping Tool", "OBS Studio", "Clipchamp",
            },
            ["Creative"] = new[] { "Paint", "Paint 3D", "Blender", "GIMP", "Krita", "Inkscape", "Canva", "Figma" },
            ["Hardware & Drivers"] = new[] { "NVIDIA App", "NVIDIA Control Panel", "AMD Software: Adrenalin Edition", "Realtek Audio Console", "Mixed Reality Portal" },
            ["Utilities"] = new[]
            {
                "7-Zip File Manager", "WinRAR", "PowerToys (Preview)", "PowerToys", "Command Palette", "Everything",
                "Remote Desktop Connection", "Quick Assist", "Character Map", "File Explorer", "Recycle Bin", "Run",
            },
            ["Accessibility"] = new[] { "Narrator", "Magnifier", "On-Screen Keyboard", "Voice access", "Live captions" },
            ["Windows & System"] = new[]
            {
                "Settings", "Control Panel", "Task Manager", "Windows Security", "Windows Backup", "Windows Tools",
                "Services", "Registry Editor", "Event Viewer", "Computer Management", "Component Services",
                "Disk Cleanup", "Defragment and Optimize Drives", "Performance Monitor", "Resource Monitor",
                "Task Scheduler", "System Configuration", "System Information", "Windows Memory Diagnostic",
                "Recovery Drive", "iSCSI Initiator", "ODBC Data Sources (32-bit)", "ODBC Data Sources (64-bit)",
                "Windows Defender Firewall with Advanced Security", "Get Help", "Get Started", "Microsoft Store", "Steps Recorder",
            },
        });

        // Checked in this order for apps not listed above.
        private static readonly (string Category, string[] Words)[] Keywords =
        {
            ("AI", new[] { "chatgpt", "openai", "claude", "anthropic", "gemini", "copilot", "ollama", "lm studio", "llama", "perplexity", "deepseek", "comfyui", "stable diffusion", "jan.ai", "gpt4all" }),
            ("Engineering & CAD", new[] { "autodesk", "fusion", "solidworks", "kicad", "freecad", "autocad", "inventor", "altium", "eagle", "ltspice", "arduino", "prusa", "cura", "bambu", "orcaslicer", "slicer", "onshape", "rhino", "cad" }),
            ("Creative", new[] { "blender", "photoshop", "illustrator", "gimp", "krita", "inkscape", "affinity", "figma", "davinci", "premiere", "after effects", "canva", "clip studio" }),
            ("Development", new[] { "visual studio", "vscode", "python", "git", "terminal", "powershell", "docker", "node.js", "java", "jetbrains", "pycharm", "intellij", "android studio", "wsl", "ubuntu", "postman", "cursor" }),
            ("Games", new[] { "steam://", "steam", "epic games", "gog galaxy", "xbox", "playstation", "ubisoft", "riot", "battle.net", "minecraft", "roblox", "game" }),
            ("Hardware & Drivers", new[] { "nvidia", "intel", "radeon", "amd software", "realtek", "msi ", "logitech", "razer", "corsair", "asus", "armoury", "nahimic", "dell", "lenovo", "canon", "epson", "brother", "printer", "monitor", "driver", "bluetooth" }),
            ("Media", new[] { "player", "music", "spotify", "vlc", "video", "photo", "camera", "obs studio", "audio", "sound", "recorder", "media", "netflix", "youtube" }),
            ("Internet & Social", new[] { "browser", "chrome", "firefox", "edge", "brave", "opera", "discord", "slack", "telegram", "whatsapp", "signal", "zoom", "teams", "skype", "linkedin", "thunderbird" }),
            ("Productivity", new[] { "word", "excel", "powerpoint", "office", "onenote", "outlook", "notion", "obsidian", "calendar", "notes", "pdf", "acrobat", "to do", "mail" }),
            ("Utilities", new[] { "7-zip", "winrar", "zip", "cleaner", "backup", "recovery", "remote", "vpn", "tailscale", "teamviewer", "anydesk", "powertoys", "everything", "etcher", "rufus" }),
        };

        public static string For(AppItem app)
        {
            if (Overrides.TryGetValue(app.Name, out var chosen)) return chosen;
            if (Known.TryGetValue(app.Name, out var known)) return known;

            string text = (app.Name + " " + app.Id).ToLowerInvariant();
            foreach (var (category, words) in Keywords)
                if (words.Any(text.Contains)) return category;
            return Other;
        }

        public static int Rank(string category)
        {
            int i = Array.IndexOf(Order, category);
            return i < 0 ? Order.Length : i;
        }

        public static void SetOverride(AppItem app, string category)
        {
            if (category == null) Overrides.Remove(app.Name);
            else Overrides[app.Name] = category;
            Save();
        }

        public static bool HasOverride(AppItem app) => Overrides.ContainsKey(app.Name);

        private static Dictionary<string, string> Overrides
        {
            get
            {
                if (_overrides != null) return _overrides;
                _overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(OverridesFile))
                    {
                        var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(OverridesFile));
                        if (loaded != null)
                            foreach (var kv in loaded) _overrides[kv.Key] = kv.Value;
                    }
                }
                catch
                {
                    // A broken file just means no custom choices.
                }
                return _overrides;
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OverridesFile));
                var sorted = Overrides.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                                      .ToDictionary(kv => kv.Key, kv => kv.Value);
                File.WriteAllText(OverridesFile, JsonSerializer.Serialize(sorted, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Not fatal: the choice still applies until the launcher closes.
            }
        }

        private static Dictionary<string, string> Build(Dictionary<string, string[]> byCategory)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (category, names) in byCategory)
                foreach (var name in names) map[name] = category;
            return map;
        }
    }
}
