using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>Shows the frozen screen, dimmed, and lets the user drag out an area.</summary>
    internal sealed class OverlayForm : Form
    {
        private const string Hint = "Drag to select an area   •   Enter for full screen   •   Esc to cancel";

        private readonly Bitmap _shot, _dim;
        private readonly Rectangle _screen, _hint;
        private Point _start;
        private bool _dragging;

        /// <summary>The chosen area, in pixels of the captured image.</summary>
        public Rectangle Selection { get; private set; }

        public OverlayForm(Bitmap shot, Rectangle screen)
        {
            _shot = shot;
            _screen = screen;
            _dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_dim))
            using (var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                g.DrawImage(shot, new Rectangle(Point.Empty, shot.Size), new Rectangle(Point.Empty, shot.Size), GraphicsUnit.Pixel);
                g.FillRectangle(shade, 0, 0, shot.Width, shot.Height);
            }

            Text = "QuickSnip capture";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            Font = new Font("Segoe UI", 11f);
            Bounds = screen;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

            Size text = TextRenderer.MeasureText(Hint, Font);
            Rectangle primary = Screen.PrimaryScreen.Bounds;
            _hint = new Rectangle(primary.X - screen.X + (primary.Width - text.Width) / 2 - 16, primary.Y - screen.Y + 32,
                text.Width + 32, text.Height + 16);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = _screen;
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
            if (e.Button != MouseButtons.Left) return;
            _start = e.Location;
            _dragging = true;
            Selection = Rectangle.Empty;
            Invalidate(_hint);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_dragging) return;
            Rectangle old = Selection;
            Selection = Rectangle.Intersect(Between(_start, e.Location), ClientRectangle);
            Rectangle dirty = old.IsEmpty ? Selection : Rectangle.Union(old, Selection);
            dirty.Inflate(200, 60); // room for the border and the size label
            Invalidate(dirty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            Selection = Rectangle.Intersect(Between(_start, e.Location), ClientRectangle);
            if (Selection.Width >= 4 && Selection.Height >= 4) DialogResult = DialogResult.OK;
            else { Selection = Rectangle.Empty; Invalidate(); } // a stray click, not a drag
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            if (key == Keys.Enter)
            {
                Selection = new Rectangle(Point.Empty, _shot.Size);
                DialogResult = DialogResult.OK;
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);

            if (Selection.Width > 0 && Selection.Height > 0)
            {
                g.DrawImage(_shot, Selection, Selection, GraphicsUnit.Pixel);
                g.CompositingMode = CompositingMode.SourceOver;
                g.PixelOffsetMode = PixelOffsetMode.Default;
                using (var pen = new Pen(Theme.Accent, 2)) g.DrawRectangle(pen, Selection);

                string label = Selection.Width + " × " + Selection.Height;
                Size size = TextRenderer.MeasureText(label, Font);
                int y = Selection.Y - size.Height - 8;
                if (y < 0) y = Selection.Y + 6;
                var box = new Rectangle(Selection.X, y, size.Width + 8, size.Height + 4);
                using (var back = new SolidBrush(Theme.Rail)) g.FillRectangle(back, box);
                TextRenderer.DrawText(g, label, Font, box, Color.White);
            }
            else if (!_dragging)
            {
                g.CompositingMode = CompositingMode.SourceOver;
                using (var back = new SolidBrush(Theme.Rail)) g.FillRectangle(back, _hint);
                TextRenderer.DrawText(g, Hint, Font, _hint, Color.White);
            }
        }

        internal static Rectangle Between(Point a, Point b) =>
            Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

        protected override void Dispose(bool disposing)
        {
            if (disposing) _dim.Dispose();
            base.Dispose(disposing);
        }
    }
}
