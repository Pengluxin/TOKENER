using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TOKENER
{
    internal enum PetAction
    {
        Stand, Blink, Walk, Wave, Bow, Stretch, Sleep, Fly, Land, Lift, Shake, Smile, Point, Fall,
        Heart, Clap, Cheer,
        Salute, Think, Shy,
        Read, Tea, Write,
        Flower, Umbrella, Butterfly,
        Magic, Lantern, Stars,
        Dance, Jump, Balance,
        Hug, Fan, Yawn
    }

    // All animation time is elapsed time, independent of render frequency.
    internal static partial class PetArt
    {
        // Each row of a new sheet is four drawings, ordered left to right.
        // Repeated exposure numbers hold a drawing longer, e.g. during a sip.
        internal sealed class Clip
        {
            internal readonly PetAction Action;
            internal readonly string Name,English;
            internal readonly double Duration;
            readonly int icon;
            readonly string exposures;

            internal Clip(PetAction action,string chinese,string english,double duration,int icon,string exposures)
            {
                Action=action;
                Name=chinese;
                English=english;
                Duration=duration;
                this.icon=icon;
                this.exposures=exposures;
            }

            internal int Drawing(double seconds,bool animate)
            {
                if (!animate) return icon;
                return exposures[Exposure(seconds)]-'0';
            }

            int Exposure(double seconds) =>
                Math.Min(exposures.Length-1,(int)(exposures.Length*Math.Max(0,Math.Min(1,seconds/Duration))));

            // Hold a drawing until the next distinct exposure, including the last frame.
            internal int Delay(double seconds)
            {
                int current=Exposure(seconds),next=current+1;
                while (next<exposures.Length && exposures[next]==exposures[current]) next++;
                double left=Duration*next/exposures.Length-seconds;
                return Math.Max(16,Math.Min(200,(int)Math.Ceiling(1000*left)));
            }
        }

        internal static readonly Clip[] Clips={
            new Clip(PetAction.Heart,"比心","Hearts",2.2,2,"001122233332210"),
            new Clip(PetAction.Clap,"鼓掌","Clap",1.9,2,"01232123212321230"),
            new Clip(PetAction.Cheer,"加油","Cheer",2,2,"011222332223310"),
            new Clip(PetAction.Salute,"敬礼","Salute",1.8,2,"0112222333210"),
            new Clip(PetAction.Think,"思考","Think",3.8,3,"00112222333332210"),
            new Clip(PetAction.Shy,"害羞","Blush",2.7,3,"0112222333223310"),
            new Clip(PetAction.Read,"看书","Read",4.8,2,"00112222322223222210"),
            new Clip(PetAction.Tea,"喝茶","Sip tea",3.4,2,"0011122222233330"),
            new Clip(PetAction.Write,"写笔记","Jot notes",4,3,"0011123232322310"),
            new Clip(PetAction.Flower,"闻花","Flowers",3.2,2,"0011122222333310"),
            new Clip(PetAction.Umbrella,"撑伞","Parasol",3.6,3,"0012233333333210"),
            new Clip(PetAction.Butterfly,"逗蝶","Butterfly",3.8,2,"00111222233332210"),
            new Clip(PetAction.Magic,"施法","Cast spell",2.5,3,"0011223332333210"),
            new Clip(PetAction.Lantern,"提灯","Lantern",3.6,3,"00111222333332210"),
            new Clip(PetAction.Stars,"观星","Stargaze",4.2,3,"0011222333333223310"),
            new Clip(PetAction.Dance,"旋舞","Twirl",1.85,1,"000123012300"),
            new Clip(PetAction.Jump,"雀跃","Jump",1.6,2,"0000111222222233333333"),
            new Clip(PetAction.Balance,"单脚站","Balance",2.6,2,"00112233223233210"),
            new Clip(PetAction.Hug,"抱抱熊","Bear hug",3.4,3,"00112223333332210"),
            new Clip(PetAction.Fan,"扇风","Fan",2.9,2,"001122332233223310"),
            new Clip(PetAction.Yawn,"打哈欠","Yawn",3.6,2,"0011122222333310")
        };

        const int FirstClip=32;
        static int Index(PetAction action) => (int)action-(int)PetAction.Heart;
        internal static double Duration(PetAction action) => action>=PetAction.Heart ? Clips[Index(action)].Duration : 2.2;
        internal static int ClipDelay(PetAction action,double phase) => Clips[Index(action)].Delay(phase);
        static readonly BitmapSource[] frames=new BitmapSource[FirstClip+4*Clips.Length];
        static readonly Rect[] ink=new Rect[frames.Length];
        // Keep standby and blink, plus the two active clips for the desktop and preview.
        // Walking uses eight drawings, the other animation groups use four.
        static int latest=-1, prior=-1;

        static void TouchClip(int id)
        {
            if (id<4) return;
            int first=id>=24 && id<FirstClip ? 24 : id-id%4;
            if (first==latest) return;
            if (prior>=0 && prior!=first) Array.Clear(frames,prior,prior==24 ? 8 : 4);
            prior=latest;
            latest=first;
        }

        internal static void ClearCache()
        {
            Array.Clear(frames,0,frames.Length);
            latest=prior=-1;
        }
        internal static Rect Bounds(int id)
        {
            if (frames[id]==null) Frame(id);
            return ink[id];
        }

        // Each menu tile is rendered at 3x. Its cell follows PetAction, independent of menu order.
        // Opening the menu should not decode all 116 full-sized drawings.
        internal const int ThumbColumns=6,ThumbWidth=150,ThumbHeight=147;

        internal static BitmapSource[] Thumbnails()
        {
            var images=new BitmapSource[Enum.GetValues(typeof(PetAction)).Length];
            using (var stream=typeof(PetArt).Assembly.GetManifestResourceStream("PetThumbs.png"))
            {
                var sheet=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                for (int i=0;i<images.Length;i++)
                {
                    var cell=new Int32Rect(i%ThumbColumns*ThumbWidth,i/ThumbColumns*ThumbHeight,ThumbWidth,ThumbHeight);
                    images[i]=new CroppedBitmap(sheet,cell);
                    images[i].Freeze();
                }
            }
            return images;
        }

        internal static BitmapSource Frame(int id)
        {
            TouchClip(id);
            if (frames[id]!=null) return frames[id];

            var assembly=typeof(PetArt).Assembly;
            if (ink[id].Width==0)
            {
                using (var bounds=new BinaryReader(assembly.GetManifestResourceStream("PetBounds.bin")))
                {
                    for (int i=0;i<ink.Length;i++)
                        ink[i]=new Rect(bounds.ReadInt32(),bounds.ReadInt32(),bounds.ReadInt32(),bounds.ReadInt32());
                }
            }
            using (var stream=assembly.GetManifestResourceStream("PetFrame"+id+".png"))
            {
                var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                frame.Freeze();
                return frames[id]=frame;
            }
        }

        static readonly int[] wave={12,13,14,15,14,13,14,15,14,13,12};
        static readonly int[] flight={16,17,18,19,18,17};
        static readonly int[] strideOffset={34,30,31,30,35,29,24,27};

        internal static int Pose(PetAction action,double seconds,bool animate)
        {
            if (action>=PetAction.Heart)
            {
                int index=Index(action);
                return FirstClip+4*index+Clips[index].Drawing(seconds,animate);
            }
            int Last(int[] a,double fps) => a[Math.Min(a.Length-1,(int)(seconds*fps))];
            switch (action)
            {
                case PetAction.Blink: return 1;
                case PetAction.Wave: return animate ? Last(wave,6.5) : 2;
                case PetAction.Bow: return 3;
                case PetAction.Stretch: return 4;
                case PetAction.Sleep: return 5;
                case PetAction.Fly: return animate ? flight[(int)(seconds*9)%6] : 6;
                case PetAction.Land: return 7;
                case PetAction.Lift: return 8;
                case PetAction.Shake: return 9;
                case PetAction.Smile: return 10;
                case PetAction.Point: return animate ? 20+Math.Min(3,(int)(seconds*8)) : 23;
                case PetAction.Fall: return 16;
                case PetAction.Walk: return animate ? 24+(int)(seconds*9)%8 : 24;
                default: return 0;
            }
        }

        // Registration is at the character's spine, not the center of the flowing gown.
        internal static double CenterOffset(int frame)
        {
            if (frame>=FirstClip) return 0;
            if (frame>=24) return strideOffset[frame-24];
            if (frame==9) return 35;
            if (frame==22 || frame==23 || frame==11) return -8;
            return 0;
        }

        internal static double Unit(int frame) => frame>=FirstClip ? 400 : frame>=24 ? 464 : frame>=20 ? 414 : 400;
    }

    // A single long drag must never count as shaking. Require two quick reversals
    // with real travel, filtering out jitter and duplicate move events.
    internal sealed class PetGrip
    {
        Point start,mark,previous;
        Vector direction;
        double lastTurn,lastSample,angularSpeed;
        int turns;
        internal double Tilt { get; private set; }
        internal double ShakenUntil { get; private set; }
        internal bool Lifted { get; private set; }
        readonly double down;

        internal PetGrip(Point cursor,double time)
        {
            start=mark=previous=cursor;
            down=lastTurn=lastSample=time;
        }

        // Translate the entire sampled path into the incoming monitor's DIPs.
        // A change in coordinate scale is not motion or a direction reversal.
        internal void Rebase(double ratio)
        {
            Point Scale(Point p) => new Point(p.X*ratio,p.Y*ratio);
            start=Scale(start);
            mark=Scale(mark);
            previous=Scale(previous);
        }

        internal void Move(Point cursor,double time)
        {
            Lifted|=(cursor-start).Length>=5 || time-down>=.18;
            // Integrate a damped pendulum independently of the shake detector.
            // A pause or a slow drag should let the body gently settle upright.
            double dt=time-lastSample;
            if (dt>0)
            {
                double target=Lifted ? Math.Max(-18,Math.Min(18,(cursor.X-previous.X)*.022/dt)) : 0;
                double a=Tilt-target,b=(angularSpeed+8*a)/12;
                double decay=Math.Exp(-8*dt),c=Math.Cos(12*dt),s=Math.Sin(12*dt);
                Tilt=Math.Max(-22,Math.Min(22,target+decay*(a*c+b*s)));
                angularSpeed=decay*(angularSpeed*c-(8*b+12*a)*s);
                previous=cursor;
                lastSample=time;
            }
            var delta=cursor-mark;
            if (delta.Length<19) return;
            if (time-lastTurn>.42) { turns=0; direction=new Vector(); }
            delta.Normalize();
            if (Vector.Multiply(delta,direction)<-.48 && ++turns>=2)
            {
                ShakenUntil=time+1.05;
                turns=0;
            }
            direction=delta;
            mark=cursor;
            lastTurn=time;
        }
    }
}
