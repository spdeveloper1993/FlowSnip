using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace FlowSnip
{
    /// <summary>The Flow Dark palette from Dicom Flow.</summary>
    internal static class Theme
    {
        public static readonly Color
            Chrome = C(0x16191E), Window = C(0x1C2026), HeaderText = C(0xE6EBF1), SubtleText = C(0x8D9AA8),
            Accent = C(0x2EC4B6), AccentHover = C(0x46D6C8), OnAccent = C(0x061E1E), Bad = C(0xF87171),
            ButtonBack = C(0x2A3039), ButtonHover = C(0x343B45), Border = C(0x3A424D),
            Rail = C(0x0D1014), RailHover = C(0x1E232A), RailText = C(0x8D9AA8), RailAccent = C(0x2EC4B6);

        private static Color C(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>The teal "FS" badge, in the style of the Dicom Flow one.</summary>
        public static void DrawLogo(Graphics g, Rectangle r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var back = new SolidBrush(RailAccent))
            using (var path = Rounded(r, r.Width * 0.3f)) g.FillPath(back, path);
            using (var font = new Font("Segoe UI Black", r.Width * 0.43f, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, "FS", font, r, Rail,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    internal enum ButtonLook { Rail, Outline, Primary }

    /// <summary>A Dicom Flow style button: a side rail entry, an outlined button, or the solid accent button.</summary>
    internal sealed class FlowButton : Button
    {
        private readonly ButtonLook _look;
        private readonly string _glyph;
        private readonly float _scale;
        private bool _hover, _selected;

        public FlowButton(string text, string glyph, ButtonLook look, float scale)
        {
            Text = text;
            _glyph = glyph;
            _look = look;
            _scale = scale;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", look == ButtonLook.Rail ? 8f : 9f);
            Size = look == ButtonLook.Rail
                ? new Size(S(76), S(50))
                : new Size(TextRenderer.MeasureText(text, Font).Width + S(glyph == null ? 32 : 48), S(34));
        }

        public bool Selected { set { _selected = value; Invalidate(); } }

        private int S(float v) => (int)Math.Round(v * _scale);

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(_look == ButtonLook.Rail ? Theme.Rail : Parent.BackColor);
            if (_look == ButtonLook.Rail) PaintRail(g); else PaintButton(g);

            if (Focused && ShowFocusCues)
                using (var pen = new Pen(_look == ButtonLook.Primary ? Theme.OnAccent : Theme.RailAccent) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, S(4), S(3), Width - S(8) - 1, Height - S(6) - 1);
        }

        private void PaintRail(Graphics g)
        {
            if (Enabled && (_selected || _hover))
                using (var back = new SolidBrush(_selected ? Theme.RailHover : Color.FromArgb(18, 255, 255, 255)))
                using (var path = Theme.Rounded(new RectangleF(S(8), S(2), Width - S(16), Height - S(4)), S(8)))
                    g.FillPath(back, path);
            if (_selected)
                using (var bar = new SolidBrush(Theme.RailAccent))
                    g.FillRectangle(bar, 0, S(11), S(4), Height - S(22));

            Color color = !Enabled ? Color.FromArgb(90, Theme.RailText) : _selected ? Theme.RailAccent : _hover ? Color.White : Theme.RailText;
            DrawGlyph(g, color, new RectangleF(0, S(5), Width, S(22)), S(18));
            using (var brush = new SolidBrush(_selected ? Color.White : color))
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString(Text, Font, brush, new RectangleF(0, S(28), Width, S(20)), center);
        }

        private void PaintButton(Graphics g)
        {
            bool primary = _look == ButtonLook.Primary;
            using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(4)))
            {
                using (var back = new SolidBrush(primary ? (_hover ? Theme.AccentHover : Theme.Accent) : _hover ? Theme.ButtonHover : Theme.ButtonBack))
                    g.FillPath(back, path);
                if (!primary)
                    using (var pen = new Pen(_selected ? Theme.Accent : Theme.Border, _selected ? 2 : 1)) g.DrawPath(pen, path);
            }

            Color text = primary ? Theme.OnAccent : Theme.HeaderText;
            int left = 0;
            if (_glyph != null)
            {
                DrawGlyph(g, primary ? Theme.OnAccent : Theme.Accent, new RectangleF(S(10), 0, S(20), Height), S(15));
                left = S(28);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Width - left - (left > 0 ? S(6) : 0), Height), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private void DrawGlyph(Graphics g, Color color, RectangleF area, float size)
        {
            using (var font = new Font("Segoe MDL2 Assets", size, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(_glyph, font, brush, area, center);
        }
    }

    /// <summary>A round colour button; the chosen one has a ring around it.</summary>
    internal sealed class ColorDot : Button
    {
        private readonly float _scale;
        private bool _selected;

        public Color Ink { get; }
        public bool Selected { set { _selected = value; Invalidate(); } }

        public ColorDot(string name, Color ink, float scale)
        {
            Ink = ink;
            _scale = scale;
            Text = name;
            Cursor = Cursors.Hand;
            Size = new Size((int)(28 * scale), (int)(28 * scale));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            float inset = 6 * _scale, ring = 2 * _scale;
            using (var fill = new SolidBrush(Ink)) g.FillEllipse(fill, inset, inset, Width - inset * 2, Height - inset * 2);
            using (var edge = new Pen(Theme.Border)) g.DrawEllipse(edge, inset, inset, Width - inset * 2, Height - inset * 2);
            if (_selected || (Focused && ShowFocusCues))
                using (var pen = new Pen(_selected ? Theme.Accent : Theme.SubtleText, ring))
                    g.DrawEllipse(pen, ring, ring, Width - ring * 2 - 1, Height - ring * 2 - 1);
        }
    }
}
