using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FlowSnip
{
    internal enum Tool { None, Crop, Blur, Text, Box, Circle, Arrow }

    /// <summary>Preview window with crop, blur, text, shapes, undo and copy. Every change is saved to the snip's file.</summary>
    internal sealed class EditorForm : Form
    {
        private const int MaxUndo = 20;

        private static readonly (string Name, Color Ink)[] Inks =
        {
            ("Red", Color.FromArgb(0xE5, 0x39, 0x35)), ("Orange", Color.FromArgb(0xFB, 0x8C, 0x00)), ("Yellow", Color.FromArgb(0xFD, 0xD8, 0x35)),
            ("Green", Color.FromArgb(0x2E, 0xA0, 0x43)), ("Blue", Color.FromArgb(0x1E, 0x88, 0xE5)), ("Purple", Color.FromArgb(0x8E, 0x24, 0xAA)),
            ("Black", Color.Black), ("White", Color.White)
        };

        // Kept for the next snip, until FlowSnip exits.
        private static Color _ink = Inks[0].Ink;
        private static int _inkSize = 1;

        private readonly SnipFile _file = new SnipFile();
        private readonly List<Bitmap> _undo = new List<Bitmap>(), _redo = new List<Bitmap>();
        private readonly Canvas _canvas = new Canvas { Dock = DockStyle.Fill };
        private readonly Dictionary<Tool, FlowButton> _tools = new Dictionary<Tool, FlowButton>();
        private readonly FlowButton _undoButton, _redoButton, _moreInks;
        private readonly List<ColorDot> _dots = new List<ColorDot>();
        private readonly List<FlowButton> _sizes = new List<FlowButton>();
        private readonly FlowLayoutPanel _inkBar;
        private readonly Label _status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _size = new Label { Dock = DockStyle.Right, ForeColor = Theme.SubtleText, TextAlign = ContentAlignment.MiddleRight };
        private readonly ToolTip _tips = new ToolTip();
        private Bitmap _image;

        public event Action NewSnipRequested;

        public EditorForm(Bitmap image)
        {
            _image = image;
            Text = "FlowSnip";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Chrome;
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;

            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            int S(int v) => (int)(v * scale);

            FlowButton Make(string text, string glyph, string tip, ButtonLook look, Action click)
            {
                var b = new FlowButton(text, glyph, look, scale);
                b.Click += (s, e) => click();
                _tips.SetToolTip(b, tip);
                return b;
            }

            // Side rail
            var rail = new Panel { Dock = DockStyle.Left, Width = S(76), BackColor = Theme.Rail };
            var logo = new Panel { Dock = DockStyle.Top, Height = S(66), BackColor = Theme.Rail };
            logo.Paint += (s, e) => Theme.DrawLogo(e.Graphics, new Rectangle(S(18), S(12), S(40), S(40)));
            void AddTool(Tool tool, string text, string glyph, string tip) => _tools[tool] = Make(text, glyph, tip, ButtonLook.Rail, () => SetTool(tool));
            AddTool(Tool.Crop, "Crop", "\uE7A8", "Drag over the part to keep (C)");
            AddTool(Tool.Blur, "Blur", "\uE727", "Drag over anything to hide it (B)");
            AddTool(Tool.Text, "Text", "\uE8D2", "Click on the picture and type (T)");
            AddTool(Tool.Box, "Box", "\uE739", "Drag to draw a box (R)");
            AddTool(Tool.Circle, "Circle", "\uEA3A", "Drag to draw a circle (O)");
            AddTool(Tool.Arrow, "Arrow", "\uE72A", "Drag from the tail to the tip (A)");
            _undoButton = Make("Undo", "\uE7A7", "Undo (Ctrl+Z)", ButtonLook.Rail, () => Step(_undo, _redo));
            _redoButton = Make("Redo", "\uE7A6", "Redo (Ctrl+Y)", ButtonLook.Rail, () => Step(_redo, _undo));
            var newSnip = Make("New", "\uE710", "New snip (Ctrl+N)", ButtonLook.Rail, RequestNewSnip);
            var about = Make("About", "\uE946", "About FlowSnip (F1)", ButtonLook.Rail, () => AboutForm.Open(this));
            about.Dock = DockStyle.Bottom;
            // Docked controls stack in reverse of the order they are added.
            foreach (var b in new[] { _redoButton, _undoButton, _tools[Tool.Arrow], _tools[Tool.Circle], _tools[Tool.Box], _tools[Tool.Text], _tools[Tool.Blur], _tools[Tool.Crop], newSnip })
            {
                b.Dock = DockStyle.Top;
                rail.Controls.Add(b);
            }
            rail.Controls.Add(logo);
            rail.Controls.Add(about);

            // Header
            var header = new Panel { Dock = DockStyle.Top, Height = S(62), BackColor = Theme.Window };
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, S(11), S(12), 0), BackColor = Theme.Window
            };
            actions.Controls.Add(Make("Copy", "\uE8C8", "Copy to clipboard (Ctrl+C)", ButtonLook.Primary, CopyImage));
            actions.Controls.Add(Make("Open in Paint", "\uE790", "Edit the saved file in Paint (P)", ButtonLook.Outline, OpenInPaint));
            actions.Controls.Add(Make("Show in folder", "\uE838", "Show the saved file", ButtonLook.Outline, ShowInFolder));
            header.Controls.Add(new Label { Text = "Screenshot", Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.HeaderText, AutoSize = true, Location = new Point(S(16), S(6)) });
            header.Controls.Add(new Label { Text = "Crop, blur, add text and shapes, then copy", ForeColor = Theme.SubtleText, AutoSize = true, Location = new Point(S(18), S(34)) });
            header.Controls.Add(actions);

            // Colour and size, shown while a text or shape tool is active
            _inkBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(42), BackColor = Theme.Chrome, WrapContents = false, Padding = new Padding(S(12), S(4), 0, 0), Visible = false };
            foreach (var ink in Inks)
            {
                var dot = new ColorDot(ink.Name, ink.Ink, scale) { Margin = new Padding(0, S(3), S(2), 0) };
                dot.Click += (s, e) => SetInk(ink.Ink, _inkSize);
                _tips.SetToolTip(dot, ink.Name);
                _dots.Add(dot);
                _inkBar.Controls.Add(dot);
            }
            _moreInks = Make("More colours", null, "Choose any colour", ButtonLook.Outline, PickInk);
            _moreInks.Margin = new Padding(S(6), 0, S(16), 0);
            _inkBar.Controls.Add(_moreInks);
            foreach (string name in new[] { "Small", "Medium", "Large" })
            {
                int index = _sizes.Count;
                var b = Make(name, null, name + " text and lines", ButtonLook.Outline, () => SetInk(_ink, index));
                b.Margin = new Padding(0, 0, S(4), 0);
                _sizes.Add(b);
                _inkBar.Controls.Add(b);
            }

            // Status bar
            var status = new Panel { Dock = DockStyle.Bottom, Height = S(28), BackColor = Theme.Window, Padding = new Padding(S(10), 0, S(10), 0) };
            _size.Width = S(110);
            status.Controls.Add(_status);
            status.Controls.Add(_size);

            _canvas.UiScale = scale;
            _canvas.AreaSelected += ApplyTool;
            _canvas.ShapeDrawn += (from, to, width) => Change(ImageOps.WithShape(_image, _canvas.Tool, from, to, _ink, width), _canvas.Tool + " added, saved to ");
            _canvas.TextEntered += (text, at, pixels) => Change(ImageOps.WithText(_image, text, at, pixels, _ink), "Text added, saved to ");
            SetInk(_ink, _inkSize);
            Controls.Add(_canvas); // first, so it fills what the other panels leave
            Controls.Add(_inkBar);
            Controls.Add(header);
            Controls.Add(rail);
            Controls.Add(status);

            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(S(800), work.Width), Math.Min(S(640), work.Height));
            Size = new Size(
                Math.Max(MinimumSize.Width, Math.Min(image.Width + S(124), work.Width * 9 / 10)),
                Math.Max(MinimumSize.Height, Math.Min(image.Height + S(160), work.Height * 9 / 10)));
            StartPosition = FormStartPosition.Manual;
            Location = new Point(work.X + (work.Width - Width) / 2, work.Y + (work.Height - Height) / 2);

            SaveImage("Saved to ");
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.StyleWindow(Handle, Theme.Rail);
        }

        /// <summary>Coming back from Paint: pick up what was saved there, so the next edit here doesn't overwrite it.</summary>
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            try
            {
                Bitmap changed = _file.ReadIfChanged();
                if (changed == null) return;
                PushUndo();
                _image = changed;
                ShowImage();
                SetStatus("Loaded the changes made in another program", false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                SetStatus("Couldn't read the changed file: " + ex.Message, true);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _canvas.CommitText(); // also runs when a new snip replaces this one
            base.OnFormClosing(e);
        }

        private void RequestNewSnip()
        {
            _canvas.CommitText();
            NewSnipRequested?.Invoke();
        }

        private void SetInk(Color ink, int size)
        {
            _ink = ink;
            _inkSize = size;
            bool preset = false;
            foreach (var dot in _dots)
            {
                bool match = dot.Ink.ToArgb() == ink.ToArgb();
                dot.Selected = match;
                preset |= match;
            }
            _moreInks.Selected = !preset;
            for (int i = 0; i < _sizes.Count; i++) _sizes[i].Selected = i == size;
            _canvas.SetInk(ink, size);
        }

        private void PickInk()
        {
            using (var dialog = new ColorDialog { Color = _ink, FullOpen = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) SetInk(dialog.Color, _inkSize);
        }

        private void SetTool(Tool tool)
        {
            _canvas.CommitText();
            // Pressing the active tool again puts it away.
            _canvas.Tool = _canvas.Tool == tool ? Tool.None : tool;
            foreach (var pair in _tools) pair.Value.Selected = pair.Key == _canvas.Tool;
            _inkBar.Visible = _canvas.Tool >= Tool.Text;
        }

        private void ApplyTool(Rectangle area)
        {
            Tool tool = _canvas.Tool;
            Bitmap next = tool == Tool.Crop ? ImageOps.Crop(_image, area) : ImageOps.Blur(_image, area);
            if (tool == Tool.Crop) SetTool(Tool.Crop); // one crop is usually enough; the other tools stay on
            Change(next, tool == Tool.Crop ? "Cropped, saved to " : "Blurred, saved to ");
        }

        private void Change(Bitmap next, string message)
        {
            PushUndo();
            _image = next;
            SaveImage(message);
        }

        private void PushUndo()
        {
            _undo.Add(_image);
            if (_undo.Count > MaxUndo) { _undo[0].Dispose(); _undo.RemoveAt(0); }
            Clear(_redo);
        }

        private void Step(List<Bitmap> from, List<Bitmap> to)
        {
            _canvas.CommitText();
            if (from.Count == 0) return;
            to.Add(_image);
            _image = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            SaveImage("Saved to ");
        }

        private void ShowImage()
        {
            _canvas.Image = _image;
            _undoButton.Enabled = _undo.Count > 0;
            _redoButton.Enabled = _redo.Count > 0;
            _size.Text = _image.Width + " × " + _image.Height;
        }

        /// <summary>Refreshes the view and rewrites the file, so blurred content never stays readable on disk.</summary>
        private void SaveImage(string message)
        {
            ShowImage();
            try
            {
                _file.Write(_image);
                SetStatus(message + _file.FilePath, false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("NOT SAVED: " + ex.Message, true);
            }
        }

        private void SetStatus(string text, bool error)
        {
            _status.Text = text;
            _status.ForeColor = error ? Theme.Bad : Theme.SubtleText;
        }

        private void CopyImage()
        {
            _canvas.CommitText();
            try
            {
                var data = new DataObject();
                data.SetImage(_image);
                data.SetData("PNG", false, new MemoryStream(ImageOps.ToPng(_image)));
                Clipboard.SetDataObject(data, true, 10, 50);
                SetStatus("Copied to clipboard", false);
            }
            catch (ExternalException)
            {
                SetStatus("Couldn't copy: another program is using the clipboard. Try again.", true);
            }
        }

        private void OpenInPaint()
        {
            _canvas.CommitText();
            if (!File.Exists(_file.FilePath))
            {
                SetStatus("The saved file is missing, so Paint can't open it.", true);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo("mspaint.exe", "\"" + _file.FilePath + "\"") { UseShellExecute = true })?.Dispose();
                SetStatus("Opened in Paint. Save there, and the changes show up here.", false);
            }
            catch (Win32Exception ex)
            {
                SetStatus("Couldn't open Paint: " + ex.Message, true);
            }
        }

        private void ShowInFolder()
        {
            string args = File.Exists(_file.FilePath) ? "/select,\"" + _file.FilePath + "\"" : "\"" + SnipFile.Folder + "\"";
            Process.Start("explorer.exe", args);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (_canvas.EditingText)
            {
                // Letters and Ctrl+C, Ctrl+Z and so on belong to the text being typed.
                if (key == Keys.Enter) { _canvas.CommitText(); return true; }
                if (key == Keys.Escape) { _canvas.CancelText(); return true; }
                return base.ProcessCmdKey(ref msg, key);
            }
            switch (key)
            {
                case Keys.Control | Keys.C: CopyImage(); return true;
                case Keys.Control | Keys.Z: Step(_undo, _redo); return true;
                case Keys.Control | Keys.Y: Step(_redo, _undo); return true;
                case Keys.Control | Keys.N: RequestNewSnip(); return true;
                case Keys.C: SetTool(Tool.Crop); return true;
                case Keys.B: SetTool(Tool.Blur); return true;
                case Keys.T: SetTool(Tool.Text); return true;
                case Keys.R: SetTool(Tool.Box); return true;
                case Keys.O: SetTool(Tool.Circle); return true;
                case Keys.A: SetTool(Tool.Arrow); return true;
                case Keys.P: OpenInPaint(); return true;
                case Keys.F1: AboutForm.Open(this); return true;
                case Keys.Escape:
                    if (_canvas.CancelDrag()) return true;
                    if (_canvas.Tool != Tool.None) SetTool(_canvas.Tool); else Close();
                    return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        private static void Clear(List<Bitmap> list)
        {
            foreach (var b in list) b.Dispose();
            list.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _canvas.Image = null;
                Clear(_undo);
                Clear(_redo);
                _image.Dispose();
                _tips.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Draws the image scaled to fit and turns drags into areas in image pixels.</summary>
        private sealed class Canvas : Control
        {
            private Bitmap _image;
            private Tool _tool;
            private Point _start, _end;
            private bool _dragging;
            private Color _ink;
            private int _inkSize;
            private TextBox _box;
            private Point _textAt; // in image pixels, so it holds when the window is resized

            public event Action<Rectangle> AreaSelected;
            public event Action<PointF, PointF, float> ShapeDrawn;   // from, to, line width, in image pixels
            public event Action<string, Point, float> TextEntered;   // text, top left, font size, in image pixels

            public float UiScale { get; set; } = 1;
            public bool EditingText => _box != null;
            private float LineWidth => new[] { 3f, 5f, 9f }[_inkSize] * UiScale;
            private float TextPixels => new[] { 16f, 24f, 40f }[_inkSize] * UiScale;
            private float Zoom => (float)ImageBounds().Width / _image.Width;

            public Canvas()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                BackColor = Theme.Chrome;
                AccessibleName = "Snip preview";
            }

            public Bitmap Image { set { _image = value; LayoutText(); Invalidate(); } }

            public Tool Tool
            {
                get => _tool;
                set { _tool = value; Cursor = value == Tool.None ? Cursors.Default : value == Tool.Text ? Cursors.IBeam : Cursors.Cross; CancelDrag(); }
            }

            public bool CancelDrag()
            {
                bool was = _dragging;
                _dragging = false;
                Invalidate();
                return was;
            }

            public void SetInk(Color ink, int size)
            {
                _ink = ink;
                _inkSize = size;
                if (_box == null) return;
                StyleText();
                _box.Focus();
            }

            private void BeginText(Point at)
            {
                Rectangle view = ImageBounds();
                if (!view.Contains(at)) return;
                // Leave room to type when the click is near the right edge.
                int x = Math.Max(view.X, Math.Min(at.X, view.Right - (int)(120 * UiScale)));
                _textAt = new Point((int)((x - view.X) / Zoom), (int)((at.Y - view.Y) / Zoom));
                _box = new TextBox { Multiline = true, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Text to add" };
                _box.TextChanged += (s, e) => LayoutText();
                StyleText();
                Controls.Add(_box);
                _box.Focus();
            }

            private void StyleText()
            {
                Font old = _box.Font;
                bool owned = _box.Tag != null;
                _box.Font = ImageOps.TextFont(TextPixels);
                _box.Tag = "styled";
                if (owned) old.Dispose();
                _box.ForeColor = _ink;
                _box.BackColor = _ink.GetBrightness() > 0.55f ? Theme.Rail : Color.White; // keep any colour readable
                LayoutText();
            }

            private void LayoutText()
            {
                if (_box == null || _image == null) return;
                Rectangle view = ImageBounds();
                int x = view.X + (int)(_textAt.X * Zoom), y = view.Y + (int)(_textAt.Y * Zoom), room = Math.Max(20, view.Right - x);
                Size size = TextRenderer.MeasureText(_box.Text + "W", _box.Font, new Size(room, int.MaxValue), ImageOps.TextLayout);
                _box.Bounds = new Rectangle(x, y, Math.Min(room, size.Width + 12), size.Height + 8);
            }

            public void CancelText()
            {
                if (_box == null) return;
                TextBox box = _box;
                _box = null;
                Font font = box.Font;
                box.Dispose();
                font.Dispose();
                Focus();
            }

            /// <summary>Puts the typed text on the picture. Returns false if nothing was being typed.</summary>
            public bool CommitText()
            {
                if (_box == null) return false;
                string text = _box.Text.TrimEnd();
                float pixels = TextPixels / Zoom;
                CancelText();
                if (text.Length > 0) TextEntered?.Invoke(text, _textAt, pixels);
                return true;
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                LayoutText();
            }

            private Rectangle ImageBounds()
            {
                const int margin = 12;
                double w = Math.Max(1, Width - margin * 2), h = Math.Max(1, Height - margin * 2);
                double zoom = Math.Min(1, Math.Min(w / _image.Width, h / _image.Height));
                int iw = Math.Max(1, (int)(_image.Width * zoom)), ih = Math.Max(1, (int)(_image.Height * zoom));
                return new Rectangle((Width - iw) / 2, (Height - ih) / 2, iw, ih);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (_tool == Tool.None || e.Button != MouseButtons.Left) return;
                if (_tool == Tool.Text)
                {
                    if (!CommitText()) BeginText(e.Location); // clicking away finishes the current text
                    return;
                }
                _start = _end = e.Location;
                _dragging = true;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (!_dragging) return;
                _end = e.Location;
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (!_dragging || e.Button != MouseButtons.Left) return;
                _end = e.Location;
                _dragging = false;
                Invalidate();

                Rectangle view = ImageBounds(), sel = OverlayForm.Between(_start, _end);
                if (_tool >= Tool.Box)
                {
                    if (sel.Width < 6 && sel.Height < 6) return; // a click, not a drag
                    float zoom = Zoom;
                    ShapeDrawn?.Invoke(new PointF((_start.X - view.X) / zoom, (_start.Y - view.Y) / zoom),
                        new PointF((_end.X - view.X) / zoom, (_end.Y - view.Y) / zoom), LineWidth / zoom);
                    return;
                }
                if (sel.Width < 4 || sel.Height < 4) return;
                double sx = (double)_image.Width / view.Width, sy = (double)_image.Height / view.Height;
                // Round outwards, so everything under the drawn box is covered.
                var area = Rectangle.FromLTRB(
                    (int)Math.Floor((sel.Left - view.X) * sx), (int)Math.Floor((sel.Top - view.Y) * sy),
                    (int)Math.Ceiling((sel.Right - view.X) * sx), (int)Math.Ceiling((sel.Bottom - view.Y) * sy));
                area.Intersect(new Rectangle(Point.Empty, _image.Size));
                if (area.Width > 0 && area.Height > 0) AreaSelected?.Invoke(area);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (_image == null) return;
                var g = e.Graphics;
                Rectangle view = ImageBounds();
                g.InterpolationMode = view.Size == _image.Size ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(_image, view, new Rectangle(Point.Empty, _image.Size), GraphicsUnit.Pixel);
                g.PixelOffsetMode = PixelOffsetMode.Default;
                using (var pen = new Pen(Theme.Border)) g.DrawRectangle(pen, view.X - 1, view.Y - 1, view.Width + 1, view.Height + 1);

                if (!_dragging) return;
                if (_tool >= Tool.Box)
                {
                    g.SetClip(view);
                    ImageOps.PaintShape(g, _tool, _start, _end, _ink, LineWidth);
                    return;
                }
                Rectangle sel = Rectangle.Intersect(OverlayForm.Between(_start, _end), view);
                if (sel.Width <= 0 || sel.Height <= 0) return;
                if (_tool == Tool.Crop)
                {
                    using (var outside = new Region(view))
                    using (var shade = new SolidBrush(Color.FromArgb(140, 0, 0, 0)))
                    {
                        outside.Exclude(sel);
                        g.FillRegion(shade, outside);
                    }
                }
                else
                {
                    using (var tint = new SolidBrush(Color.FromArgb(90, Theme.Accent))) g.FillRectangle(tint, sel);
                }
                using (var pen = new Pen(Theme.Accent, 2)) g.DrawRectangle(pen, sel);
            }
        }
    }
}
