// Generates the application icon and the two in-app sizes from the same vector.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class IconGenerator
{
    static Point P(double x, double y) { return new Point(x, y); }
    static byte[] Render(int n)
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(n/32.0, n/32.0));
            var tile = new LinearGradientBrush { StartPoint=P(.18,0), EndPoint=P(.88,1) };
            tile.GradientStops.Add(new GradientStop(Color.FromRgb(31,166,255), 0));
            tile.GradientStops.Add(new GradientStop(Color.FromRgb(1,104,217), .52));
            tile.GradientStops.Add(new GradientStop(Color.FromRgb(56,62,186), 1));
            d.DrawRoundedRectangle(tile, null, new Rect(1,1,30,30), 7.6,7.6);
            var high = new LinearGradientBrush(Color.FromArgb(60,255,255,255), Colors.Transparent, 80);
            d.DrawGeometry(high, null, Geometry.Parse("M 1,16 L 1,9 Q 1,1 9,1 L 23,1 Q 30,1 31,8 Q 24,19 1,23 Z"));
            var pen = new Pen(Brushes.White, 3.1) {StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round};
            d.DrawGeometry(null, pen, Geometry.Parse("M 7.6,10.4 L 13.3,16 7.6,21.6"));
            d.DrawLine(pen,P(16.7,21.6), P(24.2,21.6));
            d.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(137,239,255)),3.1){StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round},P(18.7,15.7), P(24.2,15.7));
            d.Pop();
        }
        var target = new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using (var buffer = new MemoryStream()) { encoder.Save(buffer); return buffer.ToArray(); }
    }

    [STAThread]
    static void Main()
    {
        int[] sizes = { 16,20,24,32,40,48,64,96,128,256 };
        using (var file = new BinaryWriter(File.Create("assets/TOKENER.ico")))
        using (var body = new MemoryStream())
        {
            file.Write((short)0); file.Write((short)1); file.Write((short)sizes.Length);
            foreach (int n in sizes)
            {
                byte[] data = Render(n);
                file.Write((byte)n); file.Write((byte)n); file.Write((short)0);
                file.Write((short)1); file.Write((short)32); file.Write(data.Length);
                file.Write(6 + 16 * sizes.Length + (int)body.Position);
                body.Write(data, 0, data.Length);
                if (n == 96) File.WriteAllBytes("assets/logo.png", data);
            }
            file.Write(body.ToArray());
        }
    }
}
