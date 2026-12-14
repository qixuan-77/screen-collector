using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

internal static class IconBuilder
{
    private static byte[] Make(int size)
    {
        using (var bmp = new Bitmap(size, size))
        using (var g = Graphics.FromImage(bmp))
        using (var ink = new LinearGradientBrush(new Point(8, 0), new Point(50, 64),
            Color.FromArgb(59, 130, 246), Color.FromArgb(27, 78, 212)))
        using (var path = new GraphicsPath())
        using (var p = new Pen(Color.White, 4f))
        using (var mint = new SolidBrush(Color.FromArgb(96, 248, 212)))
        using (var data = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size/64f, size/64f);
            path.AddArc(2, 2, 27, 27, 180, 90);
            path.AddArc(35, 2, 27, 27, 270, 90);
            path.AddArc(35, 35, 27, 27, 0, 90);
            path.AddArc(2, 35, 27, 27, 90, 90);
            path.CloseFigure();
            g.FillPath(ink, path);
            p.StartCap = p.EndCap = LineCap.Round;
            p.LineJoin = LineJoin.Round;
            for (int i = 0; i < 4; i++)
            {
                int x = i % 2 == 0 ? 14 : 50, y = i < 2 ? 16 : 48;
                g.DrawLines(p, new Point[] { new Point(x + (x < 32 ? 10 : -10), y),
                    new Point(x, y), new Point(x, y + (y < 32 ? 8 : -8)) });
            }
            g.FillEllipse(mint, 24, 24, 16, 16);
            bmp.Save(data, ImageFormat.Png);
            return data.ToArray();
        }
    }
    public static void Main(string[] args)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 96, 128, 256 };
        var images = new List<byte[]>();
        using (var file = new BinaryWriter(new FileStream(args[0], FileMode.CreateNew)))
        {
            file.Write((short)0); file.Write((short)1); file.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            foreach (var size in sizes)
            {
                byte[] png = Make(size);
                images.Add(png);
                file.Write((byte)size); file.Write((byte)size); file.Write((short)0);
                file.Write((short)1); file.Write((short)32); file.Write(png.Length);
                file.Write(offset);
                offset += png.Length;
            }
            foreach (var png in images) file.Write(png);
        }
    }
}
