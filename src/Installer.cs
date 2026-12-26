using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    /// <summary>Installs to Program Files and registers the service, or undoes both. Needs administrator rights.</summary>
    internal static class Installer
    {
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QuickSnip";

        // Program Files, because the service runs as LocalSystem and only administrators may change its exe.
        private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Program.Name);
        private static readonly string Exe = Path.Combine(Dir, "QuickSnip.exe");
        private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "QuickSnip.lnk");
        private static readonly string Sc = Path.Combine(Environment.SystemDirectory, "sc.exe");

        public static int Run(bool install)
        {
            string self = typeof(Installer).Assembly.Location;
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                try
                {
                    using (var p = Process.Start(new ProcessStartInfo(self, install ? "--install" : "--uninstall") { Verb = "runas", UseShellExecute = true }))
                    {
                        // When uninstalling, leave at once: this process may be holding the installed exe open.
                        if (!install) return 0;
                        p.WaitForExit();
                        return p.ExitCode;
                    }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return 1223; } // UAC prompt declined
            }

            try
            {
                if (install) Install(self); else Uninstall();
                MessageBox.Show(install
                    ? "QuickSnip is installed and running.\n\nPress Ctrl+~ to take a screenshot. It starts automatically with Windows."
                    : "QuickSnip has been removed. Your screenshots are still in Pictures\\QuickSnip.", Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show((install ? "Install" : "Uninstall") + " failed: " + ex.Message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void Install(string self)
        {
            if (string.Equals(self, Exe, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("QuickSnip is already installed.");
            StopEverything();
            Directory.CreateDirectory(Dir);
            // Not File.Copy, which would also copy the "downloaded from the internet" mark.
            File.WriteAllBytes(Exe, File.ReadAllBytes(self));

            string config = $"{Program.Name} binPath= \"\\\"{Exe}\\\" --service\" start= auto DisplayName= \"QuickSnip\"";
            RunSc((ServiceExists() ? "config " : "create ") + config);
            RunSc($"description {Program.Name} \"Starts the QuickSnip screenshot tool (Ctrl+~) for each signed-in user.\"");
            RunSc($"failure {Program.Name} reset= 86400 actions= restart/5000/restart/5000/restart/60000");

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Exe;
            link.Description = "Take a screenshot";
            link.Save();

            using (var key = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "QuickSnip");
                key.SetValue("DisplayVersion", Application.ProductVersion.Split('+')[0]);
                key.SetValue("DisplayIcon", Exe);
                key.SetValue("InstallLocation", Dir);
                key.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }

            using (var service = new ServiceController(Program.Name))
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            }
        }

        private static void Uninstall()
        {
            StopEverything();
            if (ServiceExists()) RunSc("delete " + Program.Name);
            File.Delete(Shortcut);
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            if (!Directory.Exists(Dir)) return;

            // This exe can't delete itself while it runs, so remove the folder once the message box is closed.
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{Dir}\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
        }

        private static bool ServiceExists()
        {
            var all = ServiceController.GetServices();
            try { return all.Any(s => s.ServiceName == Program.Name); }
            finally { foreach (var s in all) s.Dispose(); }
        }

        private static void StopEverything()
        {
            if (ServiceExists())
                using (var service = new ServiceController(Program.Name))
                    if (service.Status != ServiceControllerStatus.Stopped)
                    {
                        service.Stop();
                        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }

            Program.Signal(Program.QuitEvent); // a copy started by hand, possibly from another folder
            Thread.Sleep(500);

            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName(Program.Name))
                using (p)
                {
                    try
                    {
                        if (p.Id == me || !string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException) { } // already gone
                }
        }

        private static void RunSc(string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Sc, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException(output.Trim());
            }
        }
    }
}
