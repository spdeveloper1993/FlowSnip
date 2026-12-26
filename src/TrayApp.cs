using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>Lives in the tray, listens for the hotkey, and runs the capture flow.</summary>
    internal sealed class TrayApp : ApplicationContext
    {
        private const int MsgSnip = Native.WM_APP + 1, MsgQuit = Native.WM_APP + 2;
        private const uint TildeScanCode = 0x29; // the ` ~ key, left of 1, whatever the keyboard layout calls it

        private readonly MessageWindow _window;
        private readonly NotifyIcon _tray;
        private readonly EventWaitHandle _snip, _quit;
        private EditorForm _editor;
        private bool _capturing;

        public static Icon LoadIcon(Size size)
        {
            using (var s = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico"))
                return new Icon(s, size);
        }

        public TrayApp(bool showWelcome)
        {
            _window = new MessageWindow(OnMessage);

            var menu = new ContextMenuStrip();
            menu.Items.Add("New snip\tCtrl+~", null, (s, e) => Snip());
            menu.Items.Add("Open snips folder", null, (s, e) =>
            {
                System.IO.Directory.CreateDirectory(SnipFile.Folder); // may not exist before the first snip
                Process.Start("explorer.exe", "\"" + SnipFile.Folder + "\"");
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("About QuickSnip", null, (s, e) => AboutForm.Open(null));
            menu.Items.Add("Exit", null, (s, e) => ExitThread());

            _tray = new NotifyIcon
            {
                Icon = LoadIcon(SystemInformation.SmallIconSize),
                Text = "QuickSnip (Ctrl+~)",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (s, e) => Snip();

            _snip = Listen(Program.SnipEvent, MsgSnip);
            _quit = Listen(Program.QuitEvent, MsgQuit);

            uint vk = Native.MapVirtualKey(TildeScanCode, 1);
            if (vk == 0) vk = 0xC0;
            bool ok = Native.RegisterHotKey(_window.Handle, 1, Native.MOD_CONTROL | Native.MOD_NOREPEAT, vk);
            // "~" is Shift+`, so accept Ctrl+Shift+` too. Losing only this one is not worth a warning.
            Native.RegisterHotKey(_window.Handle, 2, Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT, vk);

            if (!ok)
                _tray.ShowBalloonTip(8000, "Ctrl+~ is taken", "Another program is using Ctrl+~. Double-click this icon to snip.", ToolTipIcon.Warning);
            else if (showWelcome)
                _tray.ShowBalloonTip(4000, "QuickSnip is running", "Press Ctrl+~ to take a screenshot.", ToolTipIcon.Info);
        }

        private EventWaitHandle Listen(string name, int message)
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            IntPtr target = _window.Handle;
            ThreadPool.RegisterWaitForSingleObject(handle,
                (s, timedOut) => Native.PostMessage(target, message, IntPtr.Zero, IntPtr.Zero), null, -1, false);
            return handle;
        }

        private void OnMessage(int msg)
        {
            if (msg == Native.WM_HOTKEY || msg == MsgSnip) Snip();
            else if (msg == MsgQuit) ExitThread();
        }

        private void Snip()
        {
            if (_capturing) return;
            _capturing = true;
            bool editorHidden = false;
            try
            {
                if (_editor != null && _editor.Visible)
                {
                    _editor.Hide();
                    editorHidden = true;
                    Native.DwmFlush();
                    Thread.Sleep(80); // let the windows underneath repaint
                }

                Bitmap result = null;
                using (var shot = ImageOps.CaptureScreen(out Rectangle bounds))
                using (var overlay = new OverlayForm(shot, bounds))
                {
                    if (overlay.ShowDialog() == DialogResult.OK)
                        result = ImageOps.Crop(shot, overlay.Selection);
                }
                if (result == null) return;

                editorHidden = false;
                _editor?.Close();
                _editor = new EditorForm(result);
                _editor.NewSnipRequested += Snip;
                _editor.FormClosed += (s, e) => { if (ReferenceEquals(_editor, s)) _editor = null; };
                _editor.Show();
                _editor.Activate();
                Native.SetForegroundWindow(_editor.Handle);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                // Windows refuses captures while the lock screen or a UAC prompt is up.
                _tray.ShowBalloonTip(4000, "Couldn't capture the screen", ex.Message, ToolTipIcon.Warning);
            }
            finally
            {
                if (editorHidden) _editor?.Show();
                _capturing = false;
            }
        }

        protected override void ExitThreadCore()
        {
            _tray.Visible = false;
            Native.UnregisterHotKey(_window.Handle, 1);
            Native.UnregisterHotKey(_window.Handle, 2);
            base.ExitThreadCore();
        }

        private sealed class MessageWindow : NativeWindow
        {
            private readonly Action<int> _onMessage;
            public MessageWindow(Action<int> onMessage)
            {
                _onMessage = onMessage;
                CreateHandle(new CreateParams { Caption = "QuickSnip.Messages" });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY || m.Msg == MsgSnip || m.Msg == MsgQuit) _onMessage(m.Msg);
                else base.WndProc(ref m);
            }
        }
    }
}
