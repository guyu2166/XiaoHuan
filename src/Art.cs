using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DotWake
{
    internal static class Art
    {
        internal static readonly string[] Names =
            { "薄荷机器人", "黑白机器人", "像素机器人", "黑白花结", "彩虹花结", "彩色声波" };

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        internal static Icon Make(int index)
        {
            using (Bitmap bitmap = Render(index, 32))
            {
                IntPtr h = bitmap.GetHicon();
                try
                {
                    using (Icon shared = Icon.FromHandle(h)) return (Icon)shared.Clone();
                }
                finally { DestroyIcon(h); }
            }
        }

        internal static Bitmap Render(int index, int size)
        {
            var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(image)) Draw(g, new Rectangle(0, 0, size, size), index);
            return image;
        }

        internal static void Draw(Graphics g, Rectangle rect, int index)
        {
            int size = Math.Min(rect.Width, rect.Height);
            if (size <= 0) return;
            int x = rect.X + (rect.Width - size) / 2, y = rect.Y + (rect.Height - size) / 2;
            if (index < 0 || index >= Names.Length) index = 0;
            // Rasterize the curves at high resolution. Keep the pixel robot on its 16 x 16 grid.
            int n = index == 2 ? 16 : Math.Max(128, size * 2);
            using (var canvas = new Bitmap(n, n, PixelFormat.Format32bppPArgb))
            {
                using (var cg = Graphics.FromImage(canvas))
                {
                    if (index == 2) Pixel(cg);
                    else
                    {
                        cg.SmoothingMode = SmoothingMode.AntiAlias;
                        cg.ScaleTransform(n / 32f, n / 32f);
                        if (index == 0) Mint(cg);
                        else if (index == 1) Mono(cg);
                        else if (index == 5) Audio(cg);
                        else Bloom(cg, index == 4);
                    }
                }
                GraphicsState saved = g.Save();
                try
                {
                    g.InterpolationMode = index == 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(canvas, new Rectangle(x, y, size, size), 0, 0, n, n, GraphicsUnit.Pixel);
                }
                finally { g.Restore(saved); }
            }
        }

        static Color C(int hex) { return Color.FromArgb(unchecked((int)0xff000000) | hex); }

        static void Round(Graphics g, Brush brush, float x, float y, float w, float h, float r)
        {
            float d = r * 2;
            using (var path = new GraphicsPath())
            {
                path.AddArc(x, y, d, d, 180, 90);
                path.AddArc(x + w - d, y, d, d, 270, 90);
                path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                path.AddArc(x, y + h - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        static void Mint(Graphics g)
        {
            using (var ink = new SolidBrush(C(0x0B343A)))
            using (var shell = new LinearGradientBrush(new Point(6, 8), new Point(24, 30), C(0xA0FFE4), C(0x19DDC2)))
            using (var glow = new SolidBrush(C(0x88FFEC)))
            using (var eye = new SolidBrush(C(0xDAFFF6)))
            {
                g.FillRectangle(ink, 14.4f, 3, 3.2f, 6);
                g.FillEllipse(ink, 12.4f, 0, 7.2f, 7.2f);
                g.FillEllipse(glow, 13.9f, 1.5f, 4.2f, 4.2f);
                Round(g, ink, 0, 14, 32, 10, 3);
                Round(g, glow, 1.35f, 15.4f, 29.3f, 7.2f, 1.7f);
                Round(g, ink, 2.3f, 6.7f, 27.4f, 23.8f, 8.6f);
                Round(g, shell, 4, 8.4f, 24, 20.4f, 7.1f);
                Round(g, ink, 6.2f, 12.3f, 19.6f, 12.5f, 5.6f);
                Round(g, eye, 9.8f, 15.25f, 3.5f, 6.4f, 1.75f);
                Round(g, eye, 18.7f, 15.25f, 3.5f, 6.4f, 1.75f);
            }
        }

        static void Mono(Graphics g)
        {
            using (var ink = new SolidBrush(C(0x101113)))
            {
                g.FillEllipse(Brushes.White, 12, 0, 8, 8);
                g.FillRectangle(Brushes.White, 13.6f, 4, 4.8f, 6);
                g.FillEllipse(ink, 13.2f, 1.2f, 5.6f, 5.6f);
                g.FillRectangle(ink, 14.8f, 4, 2.4f, 6);
                Round(g, Brushes.White, 0, 13, 32, 11, 3);
                Round(g, ink, 1, 14, 30, 9, 2);
                Round(g, Brushes.White, 2.4f, 6.6f, 27.2f, 24, 6.7f);
                Round(g, ink, 3.5f, 7.7f, 25, 21.8f, 5.6f);
                Round(g, Brushes.White, 6, 10.2f, 20, 16.8f, 3.1f);
                Round(g, ink, 9.6f, 13.5f, 3.6f, 6.4f, 1.8f);
                Round(g, ink, 18.8f, 13.5f, 3.6f, 6.4f, 1.8f);
                Round(g, ink, 12, 22, 8, 2.3f, 1.15f);
            }
        }

        static void Pixel(Graphics g)
        {
            string[] grid = {
                "................", "...cc......cc...", "...pp......pp...", "....pp....pp....",
                "..aaaaaaaaaaaa..", "..appppppppppa..", ".apddddddddddpa.", "ppddccddddccddpp",
                "ppddccddddccddpp", "ppddccddddccddpp", ".ppddddddddddpp.", "..pppppppppppp..",
                "...vvvvvvvvvv...", "....vv....vv....", "...aaa....aaa...", "................"
            };
            const string chars = "capdv";
            int[] colors = { 0x85FFEA, 0xDCBAFF, 0x9960FF, 0x251750, 0x643DCA };
            for (int i = 0; i < chars.Length; i++)
                using (var b = new SolidBrush(C(colors[i])))
                    for (int y = 0; y < 16; y++)
                        for (int x = 0; x < 16; x++) if (grid[y][x] == chars[i]) g.FillRectangle(b, x, y, 1, 1);
        }

        // Six bent loops share a hexagonal opening. Their long tangent sides form a pinwheel.
        static void Bloom(Graphics g, bool color)
        {
            int[] hues = { 0xFF5370, 0xFFAA26, 0x3BDA95, 0x1DBCEF, 0x7656FF, 0xE549EE };
            using (var loop = new GraphicsPath())
            {
                loop.StartFigure();
                loop.AddBezier(12, 12, 10.3f, 6.2f, 12.4f, 2.9f, 16.5f, 2.9f);
                loop.AddBezier(16.5f, 2.9f, 19.6f, 2.9f, 21.6f, 5.2f, 23.6f, 8.9f);
                loop.AddLine(23.6f, 8.9f, 17.46f, 10.54f);
                loop.CloseFigure();
                g.TranslateTransform(16, 16);
                g.RotateTransform(-10);
                g.TranslateTransform(-16, -16);
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i < 6; i++)
                    {
                        using (var gradient = new LinearGradientBrush(new Point(11, 10), new Point(23, 4),
                            C(hues[i]), C(hues[(i + 1) % 6])))
                        using (var pen = new Pen(pass == 0 ? Brushes.White :
                            color ? (Brush)gradient : Brushes.Black, pass == 0 ? 5.7f : 3.5f))
                        {
                            pen.StartCap = pen.EndCap = LineCap.Round;
                            pen.LineJoin = LineJoin.Round;
                            g.DrawPath(pen, loop);
                        }
                        g.TranslateTransform(16, 16);
                        g.RotateTransform(60);
                        g.TranslateTransform(-16, -16);
                    }
            }
        }

        static void Audio(Graphics g)
        {
            int[] colors = { 0x57EAFC, 0x60FFC0, 0xFFE478, 0xFF8B79, 0xD29BFF };
            float[] heights = { 8, 17, 24, 13, 8 };
            using (var dark = new SolidBrush(C(0x162140)))
                Round(g, dark, 0.5f, 0.5f, 31, 31, 10);
            for (int i = 0; i < colors.Length; i++)
                using (var brush = new SolidBrush(C(colors[i])))
                    Round(g, brush, 4.3f + 5 * i, 16 - heights[i] / 2, 3.4f, heights[i], 1.7f);
        }
    }
}
