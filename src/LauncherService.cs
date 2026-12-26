using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace QuickSnip
{
    /// <summary>
    /// The Windows service. Services run in an isolated session with no desktop, so they can't show windows
    /// or receive hotkeys. This one starts the tray app, as the logged-in user, in each user's session.
    /// It restarts the app after a crash but not after the user chooses Exit.
    /// </summary>
    internal sealed class LauncherService : ServiceBase
    {
        private const int StateActive = 0;
        private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(15);

        private sealed class Agent { public IntPtr Process; public DateTime Started; public bool UserQuit; }

        private readonly Dictionary<int, Agent> _agents = new Dictionary<int, Agent>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private volatile bool _stopping;
        private Thread _worker;
        private string _lastError;

        public LauncherService()
        {
            ServiceName = Program.Name;
            CanHandleSessionChangeEvent = true;
            CanShutdown = true;
        }

        protected override void OnStart(string[] args)
        {
            _worker = new Thread(Work) { IsBackground = true };
            _worker.Start();
        }

        protected override void OnShutdown() => OnStop();

        protected override void OnStop()
        {
            _stopping = true;
            _wake.Set();
            _worker?.Join(5000);
        }

        protected override void OnSessionChange(SessionChangeDescription change)
        {
            if (change.Reason == SessionChangeReason.SessionLogoff)
                lock (_agents) Forget(change.SessionId);
            _wake.Set();
        }

        private void Work()
        {
            while (!_stopping)
            {
                try { lock (_agents) CheckSessions(); }
                catch (Exception ex) { Log(ex.Message); }
                _wake.WaitOne(5000);
            }
            lock (_agents)
                foreach (int id in _agents.Keys.ToList())
                {
                    if (_agents[id].Process != IntPtr.Zero) Native.TerminateProcess(_agents[id].Process, 0);
                    Forget(id);
                }
        }

        private void CheckSessions()
        {
            foreach (int session in ActiveSessions())
            {
                if (_agents.TryGetValue(session, out Agent agent))
                {
                    if (agent.UserQuit) continue;
                    if (agent.Process != IntPtr.Zero)
                    {
                        if (Native.WaitForSingleObject(agent.Process, 0) != 0) continue; // still running
                        Native.GetExitCodeProcess(agent.Process, out uint code);
                        Native.CloseHandle(agent.Process);
                        agent.Process = IntPtr.Zero;
                        if (code == 0) { agent.UserQuit = true; continue; }
                    }
                    if (DateTime.UtcNow - agent.Started < RestartDelay) continue;
                }
                Launch(session);
            }
        }

        private void Forget(int session)
        {
            if (!_agents.TryGetValue(session, out Agent agent)) return;
            if (agent.Process != IntPtr.Zero) Native.CloseHandle(agent.Process);
            _agents.Remove(session);
        }

        private static List<int> ActiveSessions()
        {
            var result = new List<int>();
            if (!Native.WTSEnumerateSessions(IntPtr.Zero, 0, 1, out IntPtr info, out int count)) throw new Win32Exception();
            try
            {
                int size = Marshal.SizeOf(typeof(Native.WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    var s = (Native.WTS_SESSION_INFO)Marshal.PtrToStructure(info + i * size, typeof(Native.WTS_SESSION_INFO));
                    if (s.State == StateActive && s.SessionId != 0) result.Add(s.SessionId);
                }
            }
            finally { Native.WTSFreeMemory(info); }
            return result;
        }

        private void Launch(int session)
        {
            // Fails while the sign-in screen is showing; the next check tries again.
            if (!Native.WTSQueryUserToken(session, out IntPtr token)) return;
            IntPtr env = IntPtr.Zero;
            try
            {
                if (!Native.CreateEnvironmentBlock(out env, token, false)) throw new Win32Exception();
                string exe = typeof(LauncherService).Assembly.Location;
                var si = new Native.STARTUPINFO { lpDesktop = @"winsta0\default" };
                si.cb = Marshal.SizeOf(si);
                const uint unicodeEnvironment = 0x400;

                var agent = new Agent { Started = DateTime.UtcNow };
                Forget(session);
                _agents[session] = agent;
                if (!Native.CreateProcessAsUser(token, exe, new StringBuilder("\"" + exe + "\" --background"), IntPtr.Zero, IntPtr.Zero,
                        false, unicodeEnvironment, env, Path.GetDirectoryName(exe), ref si, out var pi))
                    throw new Win32Exception();
                Native.CloseHandle(pi.hThread);
                agent.Process = pi.hProcess;
            }
            finally
            {
                if (env != IntPtr.Zero) Native.DestroyEnvironmentBlock(env);
                Native.CloseHandle(token);
            }
        }

        private void Log(string message)
        {
            if (message == _lastError) return; // don't fill the event log with repeats
            _lastError = message;
            try { EventLog.WriteEntry(message, EventLogEntryType.Error); } catch { }
        }
    }
}
