using System;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnip
{
    internal static class Program
    {
        public const string Name = "QuickSnip";
        public const string SnipEvent = @"Local\QuickSnip.Snip";
        public const string QuitEvent = @"Local\QuickSnip.Quit";

        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.FirstOrDefault() ?? "";
            // The download is this same exe named QuickSnip-Setup-<version>.exe: double-clicking it installs.
            string file = System.IO.Path.GetFileName(typeof(Program).Assembly.Location);
            if (mode == "" && file.StartsWith("QuickSnip-Setup", StringComparison.OrdinalIgnoreCase)) mode = "--install";
            if (mode == "--service")
            {
                ServiceBase.Run(new LauncherService());
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (mode == "--install") return Installer.Run(install: true);
            if (mode == "--uninstall") return Installer.Run(install: false);

            // --background is how the service starts us: stay quiet in the tray.
            bool background = mode == "--background";
            using (var mutex = new Mutex(true, @"Local\QuickSnip.Running", out bool first))
            {
                if (!first)
                {
                    if (!background)
                    {
                        Native.AllowSetForegroundWindow(-1);
                        Signal(SnipEvent);
                    }
                    return 0;
                }
                Application.Run(new TrayApp(showWelcome: !background));
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>Signals the copy running in this session, if there is one.</summary>
        public static void Signal(string name)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(name, out var handle))
                    using (handle) handle.Set();
            }
            catch (UnauthorizedAccessException) { }
        }
    }
}
