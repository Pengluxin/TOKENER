// Generate the black hexagonal token and its small-size variant for Windows.
using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class IconGenerator
{
    static DrawingGroup Token(bool small)
    {
        // The small drawing leaves room for a heavier white edge on dark taskbars.
        var outline = Geometry.Parse(small
            ? "M58,8 Q64,4.5 70,8 L112,32 Q116,34.3 116,40 L116,88 Q116,93.7 112,96 L70,120 Q64,123.5 58,120 L16,96 Q12,93.7 12,88 L12,40 Q12,34.3 16,32 Z"
            : "M58.5,4.7 Q64,1.6 69.5,4.7 L112.5,29.3 Q117.8,32.4 117.8,38.4 V89.6 Q117.8,95.6 112.5,98.7 L69.5,123.3 Q64,126.4 58.5,123.3 L15.5,98.7 Q10.2,95.6 10.2,89.6 V38.4 Q10.2,32.4 15.5,29.3 Z");
        var junction = Geometry.Parse(small
            ? "M24,40 L33,34 L64,52 L95,34 L104,40 V51 L74,69 V104 L64,110 L54,104 V69 L24,51 Z"
            : "M24,40 L33.4,34.6 L64,52.3 L94.6,34.6 L104,40 V50.2 L72.9,68.3 V104.4 L64,109.5 L55.1,104.4 V68.3 L24,50.2 Z");
        var rim = new Pen(Brushes.White, small ? 11.2 : 3.9) {
            StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round };
        var mark = new DrawingGroup();
        mark.Children.Add(new GeometryDrawing(null, rim, outline));
        mark.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(8,8,9)), null, outline));
        mark.Children.Add(new GeometryDrawing(Brushes.White, null, junction));
        mark.Freeze();
        return mark;
    }

    static byte[] Render(int n)
    {
        int side = 4*n;
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(side/128.0, side/128.0));
            d.DrawDrawing(Token(n<=24));
            d.Pop();
        }
        var target = new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        var pixels = new TransformedBitmap(target,new ScaleTransform(.25,.25));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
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
                if (n == 16) File.WriteAllBytes("assets/tray.png",data);
                if (n == 96) File.WriteAllBytes("assets/logo.png", data);
            }
            file.Write(body.ToArray());
        }
    }
}
