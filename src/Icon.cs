using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class Artwork
{
    [STAThread]
    static void Main()
    {
        var sizes = new int[]
        {
            16,
            24,
            32,
            48,
            64,
            128,
            256
        };
        var data = new MemoryStream();
        using (var w = new BinaryWriter(File.Create("Tide.ico")))
        {
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            foreach (int size in sizes)
            {
                var v = new DrawingVisual();
                using (var c = v.RenderOpen())
                {
                    c.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
                    var bounds = new Rect(6, 6, 244, 244);
                    c.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(7, 98, 164), Color.FromRgb(26, 208, 201), 90), null, bounds, 60, 60);
                    c.PushClip(new RectangleGeometry(bounds, 60, 60));
                    c.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 219, 127)), null, new Point(168, 82), 32, 32);
                    c.DrawGeometry(Brushes.White, null, Geometry.Parse("M115,39 L115,150 40,150 Q91,108 115,39 Z M128,81 L184,150 128,150 Z M43,161 L204,161 177,192 75,192 Z"));
                    c.DrawGeometry(new SolidColorBrush(Color.FromRgb(10, 92, 151)), null, Geometry.Parse("M0,180 C50,150 97,215 167,181 Q230,151 260,171 L260,260 0,260 Z"));
                    c.DrawGeometry(new SolidColorBrush(Color.FromRgb(98, 236, 225)), null, Geometry.Parse("M0,202 C89,172 117,264 260,179 L260,199 C134,276 49,185 0,218 Z"));
                }

                var img = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                img.Render(v);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(img));
                int start = (int)data.Length;
                png.Save(data);
                w.Write((byte)size);
                w.Write((byte)size);
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write((int)data.Length - start);
                w.Write(6 + sizes.Length * 16 + start);
            }

            w.Write(data.ToArray());
        }
    }
}
