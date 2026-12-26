using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Launchpad
{
    /// <summary>Reads the same "All apps" list the Start menu uses (classic + Store apps).</summary>
    internal static class AppCatalog
    {
        private const string AppsFolder = "shell:::{4234d49b-0245-4df3-b780-3893943456e1}";

        // Start-menu entries that are documents rather than apps.
        private static readonly HashSet<string> DocExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".chm", ".txt", ".pdf", ".htm", ".html", ".rtf", ".md", ".log" };

        public static List<AppItem> Load()
        {
            var list = new List<AppItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic items = shell.NameSpace(AppsFolder).Items();
            int count = items.Count;

            for (int i = 0; i < count; i++)
            {
                dynamic item = items.Item(i);
                string name = item.Name;
                string id = item.Path;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                if (name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                if (DocExtensions.Contains(SafeExtension(id))) continue;
                // Website links ("Visit EaseUS", "Steam Support Center"...) aren't apps. Game links like steam:// stay.
                if (id.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                // Don't list the launcher itself.
                if (string.Equals(id, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(id)) continue;

                list.Add(new AppItem { Name = name, Id = id, Initials = MakeInitials(name) });
            }

            // Programs the user added by hand.
            foreach (var custom in CustomApps.Items())
                if (seen.Add(custom.Id)) list.Add(custom);

            return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string ParsingName(AppItem app) => app.Target ?? @"shell:AppsFolder\" + app.Id;

        public static void Launch(AppItem app)
        {
            if (app.Target != null)
            {
                // An added program: run the file itself, from its own folder.
                try
                {
                    Process.Start(new ProcessStartInfo(app.Target)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(app.Target),
                    });
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(ParsingName(app)) { UseShellExecute = true });
            }
            catch
            {
                try { Process.Start("explorer.exe", "\"" + ParsingName(app) + "\""); } catch { }
            }
        }

        private static string SafeExtension(string id)
        {
            try { return Path.GetExtension(id); } catch { return ""; }
        }

        internal static string MakeInitials(string name) =>
            new string(name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
                           .Select(w => w[0]).ToArray());
    }

    /// <summary>Keeps icons on disk so the launcher opens fast after the first run.</summary>
    internal static class IconCache
    {
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WAL", "IconCache");

        private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

        public static BitmapSource Get(AppItem app, int size)
        {
            string file = Path.Combine(Dir, Hash(app.Id + "|" + size) + ".png");

            try
            {
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < MaxAge)
                {
                    var cached = new BitmapImage();
                    cached.BeginInit();
                    cached.CacheOption = BitmapCacheOption.OnLoad;
                    cached.UriSource = new Uri(file);
                    cached.EndInit();
                    cached.Freeze();
                    return cached;
                }
            }
            catch
            {
                // Fall through and rebuild the icon.
            }

            var icon = ShellIcon.Get(AppCatalog.ParsingName(app), size);
            if (icon == null) return null;

            try
            {
                Directory.CreateDirectory(Dir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(icon));
                using var stream = File.Create(file);
                encoder.Save(stream);
            }
            catch
            {
                // Caching is optional.
            }
            return icon;
        }

        private static string Hash(string s)
        {
            using var sha = System.Security.Cryptography.SHA1.Create();
            return Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s)));
        }
    }

    /// <summary>Gets an app's icon from the shell, keeping transparency.</summary>
    internal static class ShellIcon
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

        [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int size, out BITMAP bm);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

        public static BitmapSource Get(string parsingName, int size)
        {
            object obj = null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out obj);
                var factory = (IShellItemImageFactory)obj;
                if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY, out hbm) != 0 || hbm == IntPtr.Zero)
                    return null;
                return ToBitmapSource(hbm);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hbm != IntPtr.Zero) DeleteObject(hbm);
                if (obj != null) Marshal.ReleaseComObject(obj);
            }
        }

        private static BitmapSource ToBitmapSource(IntPtr hbm)
        {
            GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bm);
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0) return null;

            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,          // ask for top-down rows
                biPlanes = 1,
                biBitCount = 32,
            };
            var pixels = new byte[w * h * 4];
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(hdc, hbm, 0, (uint)h, pixels, ref header, 0) == 0) return null;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }

            // Some old icons have no alpha channel at all: treat them as opaque.
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] != 0) { hasAlpha = true; break; }

            var format = hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
            var source = BitmapSource.Create(w, h, 96, 96, format, null, pixels, w * 4);
            source.Freeze();
            return source;
        }
    }

    /// <summary>Window placement and the blurred backdrop.</summary>
    internal static class NativeWindow
    {
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static readonly IntPtr HWND_TOPMOST = new(-1);

        /// <summary>Fill the whole screen the mouse is on, like Launchpad.</summary>
        public static void CoverMonitorUnderCursor(IntPtr hwnd)
        {
            GetCursorPos(out var p);
            var monitor = MonitorFromPoint(p, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return;
            var r = info.rcMonitor;
            SetWindowPos(hwnd, HWND_TOPMOST, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x0010 /* SWP_NOACTIVATE */);
        }

        // Windows 11's own blurred "acrylic" backdrop, drawn by the system (cheap and smooth).
        [StructLayout(LayoutKind.Sequential)] private struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        private const int DWMSBT_TRANSIENTWINDOW = 3; // acrylic

        public static void EnableBackdrop(IntPtr hwnd)
        {
            try
            {
                int on = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
                var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                DwmExtendFrameIntoClientArea(hwnd, ref margins);
                int backdrop = DWMSBT_TRANSIENTWINDOW;
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
            catch
            {
                // No blur is fine: the dark tint still works.
            }
        }
    }
}
