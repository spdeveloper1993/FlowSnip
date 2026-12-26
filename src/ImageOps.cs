using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace FlowSnip
{
    internal static class ImageOps
    {
        public static Bitmap CaptureScreen(out Rectangle bounds)
        {
            bounds = Native.VirtualScreen;
            var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                return bmp;
            }
            catch { bmp.Dispose(); throw; }
        }

        public static Bitmap Crop(Bitmap src, Rectangle area)
        {
            var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(src, new Rectangle(Point.Empty, area.Size), area, GraphicsUnit.Pixel);
            }
            return bmp;
        }

        /// <summary>
        /// Returns a copy with <paramref name="area"/> blurred. Each block is first averaged to a single
        /// colour, which discards the detail for good, then smoothed so it looks like a blur.
        /// </summary>
        public static Bitmap Blur(Bitmap src, Rectangle area)
        {
            // Larger areas can hold larger text, which needs a stronger blur to be unreadable.
            int block = Math.Max(16, Math.Min(48, Math.Min(area.Width, area.Height) / 4)), radius = block / 2;
            var bmp = Crop(src, new Rectangle(Point.Empty, src.Size));
            var data = bmp.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
            try
            {
                int w = area.Width, h = area.Height;
                var px = new int[w * h];
                for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w, w);

                Pixelate(px, w, h, block);
                var tmp = new int[px.Length];
                for (int pass = 0; pass < 2; pass++)
                {
                    BoxBlur(px, tmp, h, w, w, 1, radius); // rows
                    BoxBlur(tmp, px, w, h, 1, w, radius); // columns
                }

                for (int y = 0; y < h; y++) Marshal.Copy(px, y * w, data.Scan0 + y * data.Stride, w);
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        private static void Pixelate(int[] px, int w, int h, int block)
        {
            for (int by = 0; by < h; by += block)
                for (int bx = 0; bx < w; bx += block)
                {
                    int x2 = Math.Min(bx + block, w), y2 = Math.Min(by + block, h);
                    int r = 0, g = 0, b = 0, n = (x2 - bx) * (y2 - by);
                    for (int y = by; y < y2; y++)
                        for (int x = bx; x < x2; x++)
                        {
                            int c = px[y * w + x];
                            r += (c >> 16) & 255; g += (c >> 8) & 255; b += c & 255;
                        }
                    int avg = Pack(r / n, g / n, b / n);
                    for (int y = by; y < y2; y++)
                        for (int x = bx; x < x2; x++) px[y * w + x] = avg;
                }
        }

        /// <summary>Sliding-window average along one axis; edges repeat so nothing outside the area bleeds in.</summary>
        private static void BoxBlur(int[] src, int[] dst, int lines, int length, int lineStep, int step, int radius)
        {
            int n = radius * 2 + 1;
            for (int line = 0; line < lines; line++)
            {
                int start = line * lineStep, r = 0, g = 0, b = 0;
                int At(int i) => src[start + Math.Max(0, Math.Min(length - 1, i)) * step];
                for (int i = -radius; i <= radius; i++)
                {
                    int c = At(i);
                    r += (c >> 16) & 255; g += (c >> 8) & 255; b += c & 255;
                }
                for (int i = 0; i < length; i++)
                {
                    dst[start + i * step] = Pack(r / n, g / n, b / n);
                    int add = At(i + radius + 1), sub = At(i - radius);
                    r += ((add >> 16) & 255) - ((sub >> 16) & 255);
                    g += ((add >> 8) & 255) - ((sub >> 8) & 255);
                    b += (add & 255) - (sub & 255);
                }
            }
        }

        private static int Pack(int r, int g, int b) => unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;

        public static byte[] ToPng(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    /// <summary>The PNG in the user's Pictures\QuickSnip folder that belongs to one snip.</summary>
    internal sealed class SnipFile
    {
        // Asks Windows for the folder, so a Pictures folder moved to OneDrive or another drive works.
        // The folder keeps the app's first name, so older and newer snips stay together.
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "QuickSnip");

        public string FilePath { get; }

        public SnipFile()
        {
            string stem = Path.Combine(Folder, "Snip " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
            FilePath = stem + ".png";
            for (int i = 2; File.Exists(FilePath); i++) FilePath = stem + " (" + i + ").png";
        }

        private DateTime _written;

        public void Write(Bitmap image)
        {
            Directory.CreateDirectory(Folder); // every time, in case it was deleted while we were running
            File.WriteAllBytes(FilePath, ImageOps.ToPng(image));
            _written = File.GetLastWriteTimeUtc(FilePath);
        }

        /// <summary>The image, if another program has changed the file since we last wrote or read it; otherwise null.</summary>
        public Bitmap ReadIfChanged()
        {
            if (!File.Exists(FilePath)) return null;
            DateTime time = File.GetLastWriteTimeUtc(FilePath);
            if (time == _written) return null;
            using (var stream = new MemoryStream(File.ReadAllBytes(FilePath)))
            using (var image = new Bitmap(stream))
            {
                image.SetResolution(96, 96);
                Bitmap copy = ImageOps.Crop(image, new Rectangle(Point.Empty, image.Size));
                _written = time;
                return copy;
            }
        }
    }
}
