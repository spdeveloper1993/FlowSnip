using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    internal enum Tool { None, Crop, Blur }

    /// <summary>Preview window with crop, blur, undo and copy. Every change is saved to the snip's file.</summary>
    internal sealed class EditorForm : Form
    {
        private const int MaxUndo = 20;

        private readonly SnipFile _file = new SnipFile();
        private readonly List<Bitmap> _undo = new List<Bitmap>(), _redo = new List<Bitmap>();
        private readonly Canvas _canvas = new Canvas { Dock = DockStyle.Fill };
        private readonly FlowButton _crop, _blur, _undoButton, _redoButton;
        private readonly Label _status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _size = new Label { Dock = DockStyle.Right, ForeColor = Theme.SubtleText, TextAlign = ContentAlignment.MiddleRight };
        private readonly ToolTip _tips = new ToolTip();
        private Bitmap _image;

        public event Action NewSnipRequested;

        public EditorForm(Bitmap image)
        {
            _image = image;
            Text = "QuickSnip";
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
            _crop = Make("Crop", "\uE7A8", "Drag over the part to keep (C)", ButtonLook.Rail, () => SetTool(Tool.Crop));
            _blur = Make("Blur", "\uE727", "Drag over anything to hide it (B)", ButtonLook.Rail, () => SetTool(Tool.Blur));
            _undoButton = Make("Undo", "\uE7A7", "Undo (Ctrl+Z)", ButtonLook.Rail, () => Step(_undo, _redo));
            _redoButton = Make("Redo", "\uE7A6", "Redo (Ctrl+Y)", ButtonLook.Rail, () => Step(_redo, _undo));
            var newSnip = Make("New", "\uE710", "New snip (Ctrl+N)", ButtonLook.Rail, () => NewSnipRequested?.Invoke());
            var about = Make("About", "\uE946", "About QuickSnip (F1)", ButtonLook.Rail, () => AboutForm.Open(this));
            about.Dock = DockStyle.Bottom;
            // Docked controls stack in reverse of the order they are added.
            foreach (var b in new[] { _redoButton, _undoButton, _blur, _crop, newSnip })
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
            header.Controls.Add(new Label { Text = "Crop, blur, then copy or open in Paint", ForeColor = Theme.SubtleText, AutoSize = true, Location = new Point(S(18), S(34)) });
            header.Controls.Add(actions);

            // Status bar
            var status = new Panel { Dock = DockStyle.Bottom, Height = S(28), BackColor = Theme.Window, Padding = new Padding(S(10), 0, S(10), 0) };
            _size.Width = S(110);
            status.Controls.Add(_status);
            status.Controls.Add(_size);

            _canvas.AreaSelected += ApplyTool;
            Controls.Add(_canvas); // first, so it fills what the other panels leave
            Controls.Add(header);
            Controls.Add(rail);
            Controls.Add(status);

            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(S(800), work.Width), Math.Min(S(520), work.Height));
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

        private void SetTool(Tool tool)
        {
            // Pressing the active tool again puts it away.
            _canvas.Tool = _canvas.Tool == tool ? Tool.None : tool;
            _crop.Selected = _canvas.Tool == Tool.Crop;
            _blur.Selected = _canvas.Tool == Tool.Blur;
        }

        private void ApplyTool(Rectangle area)
        {
            Tool tool = _canvas.Tool;
            Bitmap next = tool == Tool.Crop ? ImageOps.Crop(_image, area) : ImageOps.Blur(_image, area);
            PushUndo();
            _image = next;
            if (tool == Tool.Crop) SetTool(Tool.Crop); // one crop is usually enough; blur stays on
            SaveImage(tool == Tool.Crop ? "Cropped, saved to " : "Blurred, saved to ");
        }

        private void PushUndo()
        {
            _undo.Add(_image);
            if (_undo.Count > MaxUndo) { _undo[0].Dispose(); _undo.RemoveAt(0); }
            Clear(_redo);
        }

        private void Step(List<Bitmap> from, List<Bitmap> to)
        {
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
            switch (key)
            {
                case Keys.Control | Keys.C: CopyImage(); return true;
                case Keys.Control | Keys.Z: Step(_undo, _redo); return true;
                case Keys.Control | Keys.Y: Step(_redo, _undo); return true;
                case Keys.Control | Keys.N: NewSnipRequested?.Invoke(); return true;
                case Keys.C: SetTool(Tool.Crop); return true;
                case Keys.B: SetTool(Tool.Blur); return true;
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

            public event Action<Rectangle> AreaSelected;

            public Canvas()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                BackColor = Theme.Chrome;
                AccessibleName = "Snip preview";
            }

            public Bitmap Image { set { _image = value; Invalidate(); } }

            public Tool Tool
            {
                get => _tool;
                set { _tool = value; Cursor = value == Tool.None ? Cursors.Default : Cursors.Cross; CancelDrag(); }
            }

            public bool CancelDrag()
            {
                bool was = _dragging;
                _dragging = false;
                Invalidate();
                return was;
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
