using System.Drawing;
using System.Windows.Forms;

namespace QuickSnip
{
    internal sealed class AboutForm : Form
    {
        private static AboutForm _open;

        public static void Open(IWin32Window owner)
        {
            if (_open != null) { _open.Activate(); return; }
            using (_open = new AboutForm(owner == null))
            {
                try { _open.ShowDialog(owner); }
                finally { _open = null; }
            }
        }

        private AboutForm(bool fromTray)
        {
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            int S(int v) => (int)(v * scale);

            Text = "About QuickSnip";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = fromTray;
            StartPosition = fromTray ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            BackColor = Theme.Window;
            ClientSize = new Size(S(380), S(206));

            var logo = new Panel { Bounds = new Rectangle(S(24), S(24), S(56), S(56)), BackColor = Theme.Window };
            logo.Paint += (s, e) => Theme.DrawLogo(e.Graphics, new Rectangle(0, 0, logo.Width - 1, logo.Height - 1));
            Controls.Add(logo);

            void Line(string text, string font, float size, Color color, int x, int y) => Controls.Add(new Label
            {
                Text = text, Font = new Font(font, size), ForeColor = color, AutoSize = true, Location = new Point(S(x), S(y))
            });
            string version = Application.ProductVersion.Split('+')[0];
            Line("QuickSnip " + version, "Segoe UI Semibold", 14f, Theme.HeaderText, 94, 22);
            Line("Developed by SP", "Segoe UI Semibold", 10f, Theme.Accent, 95, 54);
            Line("Screenshots with crop and blur. Press Ctrl+~ to start.", "Segoe UI", 9f, Theme.SubtleText, 22, 102);

            var ok = new FlowButton("OK", null, ButtonLook.Primary, scale) { DialogResult = DialogResult.OK };
            ok.Width = S(90);
            ok.Location = new Point(ClientSize.Width - ok.Width - S(20), ClientSize.Height - ok.Height - S(18));
            Controls.Add(ok);
            AcceptButton = CancelButton = ok;
        }

        protected override void OnHandleCreated(System.EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.StyleWindow(Handle, Theme.Rail);
        }
    }
}
