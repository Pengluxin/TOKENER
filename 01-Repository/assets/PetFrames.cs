using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Crop once at build time. The installed app can then decode any pose independently.
internal static class PetFrames
{
    [STAThread]
    static int Main(string[] args)
    {
        Directory.CreateDirectory(Folder);
        if (args.Length>0) return CopyReleaseArt(args);
        string[] sheets={"PetPoses","PetMotion","PetWalk","PetGreetings","PetMood","PetStudy",
            "PetGarden","PetNight","PetDance","PetRest"};
        using (var bounds=new BinaryWriter(File.Create(Path.Combine(Folder,"PetBounds.bin"))))
        {
            int start=0;
            foreach (var name in sheets)
            {
                WriteSheet(name,start,bounds);
                start+=start==24 ? 8 : 12;
            }
        }
        Console.WriteLine("PetBounds.bin");
        return 0;
    }

    const int FirstClip=32;
    const string Folder=".dev/PetFrames";

    // Public source checkouts have no original artwork. Reuse the exact compiled
    // resources from the pinned release, without launching either executable.
    static int CopyReleaseArt(string[] paths)
    {
        const string digest="080F9F34321DC4236DC24DCCFD97101D41F36838F652C2C31BD97827C3F3D473";
        foreach (string path in paths)
        {
            if (!File.Exists(path)) continue;
            byte[] bytes=File.ReadAllBytes(path);
            using (var sha=SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","")!=digest) continue;
            var setup=Assembly.Load(bytes);
            Assembly app;
            using (var src=setup.GetManifestResourceStream("TOKENER.exe"))
            using (var data=new MemoryStream((int)src.Length))
            {
                src.CopyTo(data);
                app=Assembly.Load(data.GetBuffer());
            }
            void Copy(string name)
            {
                using (var resource=app.GetManifestResourceStream(name))
                using (var output=File.Create(Path.Combine(Folder,name))) resource.CopyTo(output);
            }
            foreach (var name in new[]{"TOKENER.ico","PetThumbs.png","Coffee.jpg"}) Copy(name);
            for (int i=0;i<116;i++)
            {
                string name="PetFrame"+i+".png";
                Copy(name);
                Console.WriteLine(name);
            }
            Copy("PetBounds.bin");
            Console.WriteLine("PetBounds.bin");
            return 0;
        }
        Console.Error.WriteLine("Missing artwork or installer hash mismatch. Put the original TOKENER v3.5.6 installer in .dev/artwork/TOKENERSetup.exe. See docs/RELEASING.md.");
        return 1;
    }

    static void WriteSheet(string name,int start,BinaryWriter bounds)
    {
        using (var stream=File.OpenRead("assets/"+name+".png"))
        {
            var png=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            BitmapSource source=png;
            if (source.Format!=PixelFormats.Bgra32)
                source=new FormatConvertedBitmap(png,PixelFormats.Bgra32,null,0);
            // The sheets have slightly different hand-drawn baselines and gutters.
            int width=png.PixelWidth, height=png.PixelHeight;
            int[] xs=start>=FirstClip ? new[]{0,width/4,width/2,3*width/4,width} :
                start==24 ? new[]{0,384,768,1152,1536} : new[]{0,313,627,953,1254};
            // The parasol and the raised hands start above the nominal row boundary.
            int[] ys=start>=FirstClip ? new[]{0,408,828,height} :
                start==0 ? new[]{0,414,824,1244} :
                start==12 ? new[]{0,411,822,1247} : new[]{0,507,1015};
            // Create copies the pixels. Reuse one scratch buffer across all cells.
            int maxWidth=0,maxHeight=0;
            for (int i=1;i<xs.Length;i++) maxWidth=Math.Max(maxWidth,xs[i]-xs[i-1]);
            for (int i=1;i<ys.Length;i++) maxHeight=Math.Max(maxHeight,ys[i]-ys[i-1]);
            var bytes=new byte[maxWidth*maxHeight*4];
            for(int i=0;i<4*(ys.Length-1);i++)
            {
                int col=i%4,row=i/4,w=xs[col+1]-xs[col];
                int top=ys[row];
                int bottom=start>=FirstClip ? ys[row+1] :
                    start==0 ? (row==0 ? 402 : row==2 ? 1244 : i==5 || i==7 ? 802 : 814) :
                    start==12 ? (row==0 ? 407 : row==1 ? 815 : 1247) : (row==0 ? 477 : 989);
                int h=bottom-top;
                source.CopyPixels(new Int32Rect(xs[col],top,w,h),bytes,w*4,0);
                // Record the solid outline once, while removing stray matte pixels.
                // Ignore sparse rows at the bottom when registering the hem.
                int left=w,right=0,first=h,last=0;
                for (int y=0;y<h;y++)
                {
                    int count=0,min=w,max=0;
                    for (int x=0;x<w;x++)
                    {
                        int j=(y*w+x)*4+3;
                        if (bytes[j]<32) bytes[j]=0;
                        if (bytes[j]<96) continue;
                        count++;
                        if (x<min) min=x;
                        max=x+1;
                    }
                    if (count<4) continue;
                    first=Math.Min(first,y);
                    last=y+1;
                    left=Math.Min(left,min);
                    right=Math.Max(right,max);
                }
                if (left>=right || first>=last)
                    throw new InvalidDataException("Empty pet drawing "+(start+i));
                bounds.Write(left);
                bounds.Write(first);
                bounds.Write(right-left);
                bounds.Write(last-first);
                if (start>=FirstClip) h=last;
                var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,bytes,w*4);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                string file="PetFrame"+(start+i)+".png";
                using (var output=File.Create(Path.Combine(Folder,file))) encoder.Save(output);
                Console.WriteLine(file);
            }
        }
    }
}
