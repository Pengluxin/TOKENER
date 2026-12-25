using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TOKENER;

// Run build.ps1 -RefreshPetThumbs -TestOnly after replacing the pet drawings.
internal static class PetThumbs
{
    [STAThread]
    static void Main()
    {
        const int n=PetArt.ThumbColumns,w=PetArt.ThumbWidth,h=PetArt.ThumbHeight;
        var actions=(PetAction[])Enum.GetValues(typeof(PetAction));
        int rows=(actions.Length+n-1)/n;
        var drawing=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing,BitmapScalingMode.HighQuality);
        using (var canvas=drawing.RenderOpen())
        {
            foreach (PetAction action in actions)
            {
                int i=(int)action;
                var frame=PetArt.Frame(PetArt.Pose(action,0,false));
                double zoom=Math.Min(w/frame.Width,h/frame.Height);
                double width=zoom*frame.Width,height=zoom*frame.Height;
                canvas.DrawImage(frame,new Rect((i%n)*w+(w-width)*.5,(i/n)*h+(h-height)*.5,width,height));
            }
        }
        var bitmap=new RenderTargetBitmap(w*n,h*rows,96,96,PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var writer=new PngBitmapEncoder();
        writer.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream=File.Create(".dev/PetThumbs.png")) writer.Save(stream);
    }
}
