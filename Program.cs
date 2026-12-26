using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace Launchpad
{
    /// <summary>
    /// Launchpad stays running in the background after the first open.
    /// Clicking the icon again starts a tiny second copy that only tells the running one
    /// to show itself (or hide, if already open) and then exits. That skips all the startup work.
    /// </summary>
    /// <summary>Writes problems to %LOCALAPPDATA%\Launchpad\error.log (kept small).</summary>
    internal static class Log
    {
        private static string FilePath => System.IO.Path.Combine(LaunchpadSettings.Dir, "error.log");
        public static bool Verbose = Environment.GetEnvironmentVariable("LAUNCHPAD_TRACE") == "1";

        public static void Trace(string message)
        {
            if (Verbose) Write("trace: " + message);
        }

        public static void Error(Exception ex)
        {
            if (ex != null) Write("error: " + ex);
        }

        private static void Write(string text)
        {
            try
            {
                System.IO.Directory.CreateDirectory(LaunchpadSettings.Dir);
                var info = new System.IO.FileInfo(FilePath);
                if (info.Exists && info.Length > 256 * 1024) info.Delete();
                System.IO.File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}");
            }
            catch
            {
                // Logging must never break the app.
            }
        }
    }

    internal static class Program
    {
        private const string MutexName = @"Local\WAL.Instance";
        private const string ToggleEventName = @"Local\WAL.Toggle";
        private const string QuitEventName = @"Local\WAL.Quit";
        private const string AddEventName = @"Local\WAL.Add";

        /// <summary>True when Windows started the app at sign-in (the package's startup task).</summary>
        private static bool StartedAtSignIn()
        {
            try
            {
                var activation = Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
                return activation != null && activation.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
            }
            catch
            {
                return false; // Not running as a Store package.
            }
        }

        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
        private const int ASFW_ANY = -1;

        [STAThread]
        private static int Main(string[] args)
        {
            bool background = args.Contains("--background", StringComparer.OrdinalIgnoreCase) || StartedAtSignIn();
            bool quit = args.Contains("--quit", StringComparer.OrdinalIgnoreCase);
            // Programs dropped on WAL.exe or its shortcut arrive as file paths: add them.
            var toAdd = args.Where(a => !a.StartsWith("--") && CustomApps.IsSupported(a)).ToList();

            using var mutex = new Mutex(true, MutexName, out bool firstInstance);

            if (!firstInstance)
            {
                if (toAdd.Count > 0)
                {
                    CustomApps.QueuePending(toAdd);
                    Signal(AddEventName);
                }
                else if (!background) Signal(quit ? QuitEventName : ToggleEventName);
                return 0;
            }
            if (quit) return 0;
            if (toAdd.Count > 0) { CustomApps.QueuePending(toAdd); background = false; }

            using var toggle = new EventWaitHandle(false, EventResetMode.AutoReset, ToggleEventName);
            using var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
            using var addEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AddEventName);

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (_, e) => { Log.Error(e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error(e.ExceptionObject as Exception);
            Log.Trace("starting");
            var window = new MainWindow();
            Log.Trace("window created");

            var listener = new Thread(() =>
            {
                var handles = new WaitHandle[] { toggle, quitEvent, addEvent };
                while (true)
                {
                    int which = WaitHandle.WaitAny(handles);
                    if (which == 0) app.Dispatcher.BeginInvoke(window.Toggle);
                    else if (which == 2) app.Dispatcher.BeginInvoke(window.AddPending);
                    else { app.Dispatcher.BeginInvoke(window.Quit); return; }
                }
            }) { IsBackground = true };
            listener.Start();

            app.Startup += (_, _) =>
            {
                Log.Trace("startup event");
                if (background) window.Prewarm();
                else
                {
                    window.ShowLauncher();
                    window.AddPending();
                }
                Log.Trace("startup done");
            };
            return app.Run();
        }

        private static void Signal(string name)
        {
            // Let the running copy take focus: Windows only lets the program the user clicked do that.
            AllowSetForegroundWindow(ASFW_ANY);

            // The first copy may still be creating its events: retry briefly.
            for (int i = 0; i < 50; i++)
            {
                if (EventWaitHandle.TryOpenExisting(name, out var handle))
                {
                    using (handle) handle.Set();
                    return;
                }
                Thread.Sleep(20);
            }
        }
    }
}
