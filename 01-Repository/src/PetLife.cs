using System;
using System.Linq;
using System.Windows;

namespace TOKENER
{
    // The desktop and the deterministic tests run the same elapsed-time simulation.
    internal sealed class PetLife
    {
        readonly Random random;
        // Draw these in place, without replacement. Travel and pointer reactions are separate.
        readonly PetAction[] gestures=new[]{
            PetAction.Wave,PetAction.Bow,PetAction.Stretch,PetAction.Sleep,PetAction.Smile
        }.Concat(PetArt.Clips.Select(c=>c.Action)).ToArray();
        static readonly string[] repliesZh={"我在呢。","嗯，听见啦。","今天也辛苦了。","陪你再写一会儿。"};
        static readonly string[] repliesEn={"I'm here!","I hear you.","Nice work today.","I'll keep you company."};
        int remaining,lastReply=-1;
        internal PetAction Action { get; private set; }
        internal double X,Y,Angle,Size,Time;
        internal int Facing=1;
        internal string Text { get; private set; }
        internal double? Target { get; private set; }
        internal bool Held => grip!=null;
        internal bool Dragging => grip?.Lifted==true;
        internal bool Reporting => report!=null;
        internal bool Performing { get; private set; }
        internal double Floor => area.Bottom-4;
        internal double Phase => Time-began;
        internal double SpeechLeft => Text==null ? 0 : talkUntil-Time;
        // An overdue gesture waits for MouseLeave. Blinks still occur while hovered.
        internal bool MoveDue => Action==PetAction.Stand && Time>=nextMove;
        internal double RestSeconds => (Action==PetAction.Blink ? until :
            MoveDue ? nextBlink : Math.Min(nextMove,nextBlink))-Time;
        internal bool Animate=true,Roam=true;
        internal Rect Area => area;
        Rect area;
        double began,until,talkUntil,nextBlink,nextMove;
        double from,to,home,speed,originY;
        double nextSpeech,releaseAngle;
        bool returning,doubleTap,waking;
        PetAction? afterDrop;
        string report;
        PetGrip grip;
        Vector grab;
        double MinX => area.Left+Size*.45;
        double MaxX => area.Right-Size*.45;
        double Rise => Math.Max(0,Math.Min(Size*.54,area.Height-Size-86));
        double Clamp(double x) => Math.Max(MinX,Math.Min(MaxX,x));

        internal PetLife(Rect work,double size,Random random)
        {
            this.random=random;
            remaining=gestures.Length;
            Fit(work,size,work.Left+work.Width*.60);
        }

        internal static double FitSize(Rect work,double size) =>
            Math.Max(64,Math.Min(size,Math.Min(work.Width*.8,work.Height-112)));

        internal void Fit(Rect work,double size,double x,double pointerScale=1)
        {
            if (pointerScale!=1) grip?.Rebase(pointerScale);
            area=work;
            Size=FitSize(work,size);
            X=Clamp(x);
            Y=Floor;
            home=X;
            if (Held) return;
            report=null;
            Target=null;
            returning=false;
            Text=null;
            Idle();
        }

        void Set(PetAction action,double duration)
        {
            Action=action;
            began=Time;
            until=Time+duration;
            Angle=0;
            afterDrop=null;
        }

        void Speak(string line,double duration)
        {
            Text=line;
            talkUntil=Time+duration;
        }

        void Idle()
        {
            Performing=false;
            Set(PetAction.Stand,Double.PositiveInfinity);
            nextMove=Time+random.Next(8,19);
            nextBlink=Time+random.Next(2,6);
            Y=Floor;
        }

        internal void Greet()
        {
            Set(PetAction.Wave,1.7);
            Speak(Ui.T("你好，点点我试试。","Hi! Give me a click."),3);
        }

        // Menu requests last for one performance. Real pointer capture always wins.
        internal void Perform(PetAction action)
        {
            if (Held) return;
            CancelReport(false);
            Text=null;
            Y=Floor;
            Performing=true;
            switch (action)
            {
                case PetAction.Stand: Idle(); break;
                case PetAction.Blink: Set(action,Animate ? .38 : 1.2); break;
                case PetAction.Walk:
                case PetAction.Fly:
                    Facing=X<area.Left+area.Width/2 ? 1 : -1;
                    if (action==PetAction.Walk) Walk(16d/9);
                    else Travel(X+Facing*Size*1.5);
                    break;
                case PetAction.Fall:
                    // From the ground a small hop gives the fall room to play out.
                    Fall(-Math.Sqrt(4000*Rise));
                    break;
                case PetAction.Lift:
                case PetAction.Shake:
                    Set(action,1.8);
                    Speak(action==PetAction.Lift ? Ui.T("飞起来啦！","Up I go!") : Ui.T("慢一点，要转晕啦…","Whoa, I'm getting dizzy…"),1.8);
                    break;
                case PetAction.Point:
                case PetAction.Land: Set(action,1.7); break;
                default: Gesture(action); break;
            }
        }

        void Gesture(PetAction action)
        {
            switch (action)
            {
                case PetAction.Wave:
                case PetAction.Smile: Set(action,1.7); break;
                case PetAction.Bow: Set(action,1.6); break;
                case PetAction.Stretch: Set(action,2.4); break;
                case PetAction.Sleep: Set(action,Performing ? 6 : random.Next(7,14)); break;
                default: Set(action,PetArt.Duration(action)); break;
            }
            if (!Performing) return;
            double duration=Math.Min(2.5,until-Time);
            switch (action)
            {
                case PetAction.Smile: Speak(Ui.T("我在呢。","I'm here!"),duration); break;
                case PetAction.Heart: Speak(Ui.T("送你一颗心。","This heart's for you."),duration); break;
                case PetAction.Cheer: Speak(Ui.T("再加把劲！","You've got this!"),duration); break;
                case PetAction.Tea: Speak(Ui.T("一起喝口茶吧。","Tea break?"),duration); break;
                case PetAction.Hug: Speak(Ui.T("分你一个抱抱。","A hug for you."),duration); break;
            }
        }

        void Wander()
        {
            int move=Roam ? random.Next(10) : 9;
            if (move==0)
                Travel(X+(X>area.Left+area.Width/2 ? -1 : 1)*Size*1.2);
            else if (move<4)
            {
                Facing=X<MinX+Size ? 1 : X>MaxX-Size ? -1 : random.Next(2)*2-1;
                Walk(random.Next(2,5)*8d/9);
            }
            else
            {
                // At the start of a new round, slot zero still holds the last gesture.
                int first=remaining==0 ? 1 : 0;
                if (remaining==0) remaining=gestures.Length;
                int pick=random.Next(first,remaining);
                var action=gestures[pick];
                gestures[pick]=gestures[--remaining];
                gestures[remaining]=action;
                Gesture(action);
            }
        }

        void Walk(double duration)
        {
            from=X;
            Set(PetAction.Walk,duration);
        }

        internal void Press(Point p,Vector offset=default(Vector),bool doubleTap=false)
        {
            this.doubleTap=doubleTap;
            waking=Action==PetAction.Sleep;
            // Capture the actual position, including an in-flight reminder.
            double y=Y;
            CancelReport(false);
            Y=y;
            Performing=false;
            grab=p-(new Point(X,Y)+offset);
            grip=new PetGrip(p,Time);
            Text=null;
        }

        internal void Drag(Point p)
        {
            if (!Held) return;
            grip.Move(p,Time);
            if (!grip.Lifted) return;
            bool shake=grip.ShakenUntil>Time;
            var next=shake ? PetAction.Shake : PetAction.Lift;
            if (Action!=next)
            {
                Set(next,Double.PositiveInfinity);
                if (shake || Time>=nextSpeech)
                {
                    Speak(shake ? Ui.T("慢一点，要转晕啦…","Whoa, I'm getting dizzy…") : Ui.T("咦，要带我去哪里？","Where are we going?"),1.8);
                    nextSpeech=Time+3;
                }
            }
            X=Clamp(p.X-grab.X);
            // At full swing the raised wing and horns can extend above the neutral pose.
            double ceiling=area.Top+Size*1.16+62;
            Y=Math.Min(Floor,Math.Max(ceiling,Math.Min(Floor-Math.Min(10,Size*.05),p.Y-grab.Y-10)));
            double sway=shake ? 4*Math.Sin(Phase*14) : 2*Math.Sin(Phase*4.2);
            Angle=Animate ? grip.Tilt+sway*Math.Min(1,Phase*6) : 0;
            // Damp only the outward swing. Pushing the whole sprite inward would
            // move the grabbed point away from the pointer on each reversal.
            double room=Angle>0 ? X-MinX : MaxX-X;
            double freedom=Math.Max(0,Math.Min(1,room/(.38*Size)));
            Angle*=freedom*freedom*(3-2*freedom);
        }

        internal void Release(bool interrupted=false)
        {
            if (!Held) return;
            bool tap=!grip.Lifted && !interrupted;
            grip=null;
            Text=null;
            if (!tap) { Fall(); return; }
            var response=doubleTap ? PetAction.Heart : PetAction.Smile;
            if (Animate && Y<Floor-1)
            {
                Fall();
                afterDrop=response;
            }
            else Respond(response);
        }

        void Respond(PetAction response)
        {
            Y=Floor;
            if (response==PetAction.Heart) { Perform(response); return; }
            Set(PetAction.Smile,1.7);
            if (waking) { Speak(Ui.T("嗯？我醒啦。","Hmm? I'm awake!"),2.3); return; }
            var replies=Ui.En ? repliesEn : repliesZh;
            int pick=random.Next(replies.Length-(lastReply<0 ? 0 : 1));
            if (lastReply>=0 && pick>=lastReply) pick++;
            lastReply=pick;
            Speak(replies[pick],2.3);
        }

        void Fall(double velocity=0)
        {
            originY=Y;
            speed=velocity;
            releaseAngle=Animate ? Angle : 0;
            Set(PetAction.Fall,1.2);
            Angle=releaseAngle;
        }

        internal void Dismiss()
        {
            Text=null;
            if (Reporting) ReturnHome();
        }

        void ReturnHome()
        {
            report=Text=null;
            Target=null;
            if (Animate && Math.Abs(home-X)>Size*.12)
            {
                returning=true;
                Travel(home);
            }
            else { X=Clamp(home); Idle(); }
        }

        internal void CancelReport(bool restore)
        {
            if (!Reporting && !returning) return;
            report=null;
            Text=null;
            Target=null;
            if (restore) X=Clamp(home);
            returning=false;
            Idle();
        }

        // Target is the measured X coordinate of the live badge, in desktop DIPs.
        internal void Remind(string line,double? target)
        {
            if (Held || String.IsNullOrEmpty(line)) return;
            Performing=false;
            if (!Reporting && !returning) home=X;
            returning=false;
            report=line;
            Text=null;
            Target=target;
            double dest=X;
            if (target.HasValue)
            {
                Facing=target.Value-MinX>=.64*Size ? 1 : -1;
                dest=Clamp(target.Value-Facing*Size*.64);
            }
            if (Animate && Math.Abs(dest-X)>Size*.12)
                Travel(dest);
            else { X=dest; PointAtBadge(); }
        }

        void PointAtBadge()
        {
            Y=Floor;
            if (Target.HasValue) Facing=Target.Value>=X ? 1 : -1;
            Set(Target.HasValue ? PetAction.Point : PetAction.Wave,5.6);
            Speak(report,5.6);
        }

        void Travel(double dest)
        {
            from=X;
            to=Clamp(dest);
            if (to!=from) Facing=to>from ? 1 : -1;
            originY=Y;
            Set(PetAction.Fly,Math.Min(1.55,.72+Math.Abs(to-X)/1450));
        }

        internal void Step(double now,Point? cursor,bool hover)
        {
            Time=now;
            if (Time>=talkUntil) Text=null;
            if (Held)
            {
                if (cursor.HasValue) Drag(cursor.Value);
                return;
            }
            if (Performing && !Animate)
            {
                Y=Floor;
                if (Time>=until) Idle();
                return;
            }
            if (Performing && (Action==PetAction.Lift || Action==PetAction.Shake))
            {
                double p=Math.Min(1,Phase/.38);
                Y=Floor-Rise*p*p*(3-2*p);
                if (Action==PetAction.Shake) Angle=15*Math.Sin(Phase*10)*Math.Sin(Math.PI*Phase/(until-began));
                if (Time>=until) Fall();
                return;
            }
            if (Action==PetAction.Jump)
            {
                if (!Animate || Time>=until) { Idle(); return; }
                // The first and last 18% are grounded anticipation and landing.
                double flight=(Phase/(until-began)-.18)/.64;
                if (flight>=1)
                {
                    Y=Floor;
                    Set(PetAction.Land,until-Time);
                }
                else if (flight>0) Y=Floor-4*Rise*flight*(1-flight);
                return;
            }
            if (Action==PetAction.Fall)
            {
                Angle=Animate ? releaseAngle*Math.Exp(-8*Phase)*Math.Cos(10*Phase) : 0;
                Y=originY+speed*Phase+1000*Phase*Phase;
                if ((Y>=Floor && Phase>0) || !Animate)
                {
                    Y=Floor;
                    if (afterDrop.HasValue) Respond(afterDrop.Value);
                    else
                    {
                        releaseAngle=Angle;
                        Set(PetAction.Land,.42);
                        Angle=releaseAngle;
                    }
                }
                return;
            }
            if (Action==PetAction.Fly)
            {
                double p=Animate ? Math.Min(1,Phase/(until-began)) : 1;
                double f=p*p*(3-2*p);
                X=from+(to-from)*f;
                double arc=Math.Max(0,Math.Min(Rise,originY-area.Top-Size-62));
                Y=originY+(Floor-originY)*f-Math.Sin(p*Math.PI)*arc;
                if (p>=1)
                {
                    X=to;
                    Y=Floor;
                    returning=false;
                    if (Reporting) PointAtBadge();
                    else Set(PetAction.Land,.45);
                }
                return;
            }
            if (Reporting)
            {
                if (Time>=until) ReturnHome();
                return;
            }
            if (Action==PetAction.Land && Angle!=0)
                Angle=Animate ? releaseAngle*Math.Exp(-15*Phase)*Math.Cos(12*Phase) : 0;
            if (Action==PetAction.Walk)
            {
                if (!Performing && (hover || !Roam || !Animate)) { Idle(); return; }
                // Integrate a short ease-in and ease-out. Dropped frames do not shorten a walk.
                const double ramp=.16;
                double length=until-began,t=Math.Min(length,Phase);
                double Slow(double u) => u*u/(2*ramp);
                double step=t<ramp ? Slow(t) : length-t<ramp ? length-ramp-Slow(length-t) : t-ramp/2;
                X=Clamp(from+Facing*step*Size*.77);
                if (X==MinX || X==MaxX || Time>=until) Idle();
                return;
            }
            if (!Performing && Action==PetAction.Blink && Time>=until)
            {
                Set(PetAction.Stand,Double.PositiveInfinity);
                nextBlink=Time+random.Next(3,7);
            }
            if (Time>=until) Idle();
            if (Action!=PetAction.Stand || !Animate) return;
            if (Time>=nextMove && !hover) Wander();
            else if (Time>=nextBlink) Set(PetAction.Blink,.14);
        }
    }
}
