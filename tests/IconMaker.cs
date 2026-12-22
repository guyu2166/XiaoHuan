using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;

namespace DotWake
{
    internal static class IconMaker
    {
        // Compile against src/Art.cs. Pass the application directory as the first argument.
        static void Main(string[] args)
        {
            string path = args.Length == 0 ? "." : args[0];
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            var images = new byte[sizes.Length][];
            string iconFile = Path.Combine(path, "app.ico");
            using (var file = new BinaryWriter(File.Create(iconFile)))
            {
                file.Write((ushort)0); file.Write((ushort)1); file.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; ++i)
                {
                    int n = sizes[i];
                    using (var bitmap = Art.Render(0, n))
                    using (var memory = new MemoryStream())
                    {
                        if (n == 256) bitmap.Save(memory, ImageFormat.Png);
                        else
                        {
                            using (var dib = new BinaryWriter(memory))
                            {
                                dib.Write(40); dib.Write(n); dib.Write(n * 2);
                                dib.Write((ushort)1); dib.Write((ushort)32);
                                dib.Write(0); dib.Write(4 * n * n);
                                for (int j = 0; j < 4; j++) dib.Write(0);
                                for (int y = n - 1; y >= 0; --y)
                                    for (int x = 0; x < n; ++x) dib.Write(bitmap.GetPixel(x, y).ToArgb());
                                for (int y = n - 1; y >= 0; --y)
                                {
                                    byte[] row = new byte[((n + 31) / 32) * 4];
                                    for (int x = 0; x < n; ++x)
                                        if (bitmap.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(128 >> (x % 8));
                                    dib.Write(row);
                                }
                            }
                        }
                        images[i] = memory.ToArray();
                    }
                    file.Write((byte)(n % 256)); file.Write((byte)(n % 256)); file.Write((ushort)0);
                    file.Write((ushort)1); file.Write((ushort)32);
                    file.Write(images[i].Length); file.Write(offset); offset += images[i].Length;
                }
                foreach (var bytes in images) file.Write(bytes);
            }
            using (var icon = new Icon(iconFile, 16, 16))
                if (icon.Width != 16) throw new Exception("Invalid icon");
            using (var preview = new Bitmap(960, 424))
            using (var graph = Graphics.FromImage(preview))
            using (var font = new Font("Microsoft YaHei UI", 11))
            using (var dark = new SolidBrush(Color.FromArgb(31, 36, 44)))
            using (var format = new StringFormat { Alignment = StringAlignment.Center })
            {
                graph.Clear(Color.FromArgb(247, 249, 252));
                graph.FillRectangle(dark, 0, 212, 960, 212);
                graph.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (int i = 0; i < Art.Names.Length; i++)
                {
                    using (var tray = Art.Make(i))
                    {
                        int x = 80 + 160 * i;
                        foreach (int y in new[] { 0, 212 })
                        {
                            Art.Draw(graph, new Rectangle(x - 44, y + 21, 88, 88), i);
                            graph.DrawString(Art.Names[i], font, y == 0 ? dark : Brushes.White, x, y + 119, format);
                            graph.DrawIcon(tray, new Rectangle(x - 48, y + 156, 32, 32));
                            Art.Draw(graph, new Rectangle(x - 5, y + 160, 24, 24), i);
                            Art.Draw(graph, new Rectangle(x + 32, y + 164, 16, 16), i);
                        }
                    }
                }
                preview.Save(Path.Combine(path, "tests", "icons.png"), ImageFormat.Png);
            }
            Console.WriteLine("PASS: 6 tray choices, 10 ICO frames");
        }
    }
}
