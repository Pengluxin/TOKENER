using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Pixel=System.Drawing.Point;

namespace TOKENER
{
    // Monitor coordinates are physical pixels. Motion and sprite registration use DIPs.
    internal sealed class DesktopPet : IDisposable
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pixel point,int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int mode,out uint x,out uint y);

        readonly PetView view=new PetView();
        readonly IntPtr handle;
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Input);
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly Preferences prefs;
        readonly PetLife life;
        PetMenu actions;
        IntPtr priorWindow;
        bool rightDown;
        double scale;
        int lastX=int.MinValue,lastY=int.MinValue;
        bool closed;
        Point? liveTarget;
        System.Drawing.Rectangle screenBounds;
        Point cursor;
        Rect details=Rect.Empty,banner=Rect.Empty;
        Vector offset;
        double Height => prefs.PetSize==0 ? 148 : prefs.PetSize==2 ? 258 : 196;
        internal bool Available => !closed && !life.Held && !rightDown && actions?.IsOpen!=true;
        internal bool Performing => life.Performing;
        internal bool Reporting => life.Reporting;
        internal bool Sample { get; private set; }
        internal string Report => Reporting && !Sample ? pending : null;

        static Rect Space(Forms.Screen screen,out double dpi)
        {
            var r=screen.WorkingArea;
            var monitor=MonitorFromPoint(new Pixel(r.Left+4,r.Top+4),2);
            dpi=GetDpiForMonitor(monitor,0,out var x,out _) == 0 && x>0 ? x/96d : 1;
            return new Rect(r.Left/dpi,r.Top/dpi,r.Width/dpi,r.Height/dpi);
        }

        internal DesktopPet(Preferences prefs,Action settings)
        {
            this.prefs=prefs;
            var primary=Forms.Screen.PrimaryScreen;
            screenBounds=primary.Bounds;
            life=new PetLife(Space(primary,out scale),Height,new Random());
            view.Resize(life.Size);
            handle=Taskbar.Prepare(view.Window,true);
            view.Actor.MouseLeftButtonDown+=(s,e)=>{
                if (!Available || !view.Actor.CaptureMouse()) return;
                var pixel=Forms.Cursor.Position;
                cursor=new Point(pixel.X/scale,pixel.Y/scale);
                life.Step(clock.Elapsed.TotalSeconds,null,true);
                life.Press(cursor,offset,e.ClickCount==2);
                view.Actor.Cursor=Cursors.SizeAll;
                Schedule();
                e.Handled=true;
            };
            view.Actor.MouseLeave+=(s,e)=>{
                if (life.Animate && life.MoveDue && Available && timer.IsEnabled)
                    timer.Interval=TimeSpan.FromMilliseconds(80);
            };
            view.Actor.MouseLeftButtonUp+=(s,e)=>{
                if (!life.Held) return;
                UpdateCursor();
                life.Step(clock.Elapsed.TotalSeconds,cursor,false);
                EndDrag(false);
                e.Handled=true;
            };
            view.Actor.MouseRightButtonDown+=(s,e)=>{
                // Hold a moving sprite under the pointer until the context click completes.
                if (!Available || !view.Actor.CaptureMouse()) return;
                rightDown=true;
                clock.Stop();
                e.Handled=true;
            };
            view.Actor.LostMouseCapture+=(s,e)=>{ ReleaseRight(); EndDrag(true); };
            view.Actor.MouseRightButtonUp+=(s,e)=>{
                ReleaseRight();
                if (Available)
                {
                    // A closed ContextMenu is detached and can keep the last theme's brushes.
                    if (actions==null || !actions.CurrentTheme) actions=new PetMenu(Perform,settings,PauseForMenu);
                    // A WS_EX_NOACTIVATE owner otherwise leaves Escape and arrows with the editor.
                    var window=Taskbar.GetForegroundWindow();
                    if (window!=handle) priorWindow=window;
                    Taskbar.SetForegroundWindow(handle);
                    actions.Open(view.Actor);
                }
                e.Handled=true;
            };
            view.Cloud.MouseLeftButtonDown+=(s,e)=>{ life.Dismiss(); Paint(); e.Handled=true; };
            timer.Tick+=(s,e)=>Advance();
            life.Greet();
        }

        void ReleaseRight()
        {
            if (!rightDown) return;
            rightDown=false;
            if (view.Actor.IsMouseCaptured) view.Actor.ReleaseMouseCapture();
            clock.Start();
        }

        void PauseForMenu(bool pause)
        {
            if (pause) { clock.Stop(); timer.Stop(); return; }
            if (!closed) clock.Start();
            if (!closed && view.Window.IsVisible) Advance();
            var previous=priorWindow;
            priorWindow=IntPtr.Zero;
            if (previous!=IntPtr.Zero && Taskbar.GetForegroundWindow()==handle)
                Taskbar.SetForegroundWindow(previous);
        }

        internal bool CanPlay => Available && view.Window.IsVisible && (!life.Reporting || Sample);

        internal void Play(PetAction action)
        {
            if (CanPlay) Perform(action);
        }

        void Perform(PetAction action)
        {
            if (closed || life.Held || !view.Window.IsVisible) return;
            life.Step(clock.Elapsed.TotalSeconds,null,true);
            if (action==PetAction.Point && liveTarget.HasValue)
            {
                Remind(Ui.T("剩余额度在这里。","Here's your remaining quota."),true);
                return;
            }
            pending=null;
            Sample=false;
            life.Perform(action);
            Paint();
            Schedule();
        }

        void EndDrag(bool interrupted)
        {
            if (!life.Held) return;
            life.Release(interrupted);
            if (!closed) Paint();
            view.Actor.Cursor=Cursors.Hand;
            if (view.Actor.IsMouseCaptured) view.Actor.ReleaseMouseCapture();
        }

        bool ChangeScreen(Forms.Screen screen)
        {
            var rect=Space(screen,out double next);
            if (rect==life.Area && scale==next && life.Size==PetLife.FitSize(rect,Height)) return false;
            actions?.Close();
            screenBounds=screen.Bounds;
            double pointerScale=scale/next;
            scale=next;
            life.Fit(rect,Height,rect.Contains(new Point(life.X,life.Y)) ? life.X : rect.Left+rect.Width*.6,pointerScale);
            view.Resize(life.Size);
            lastX=int.MinValue;
            return true;
        }

        void UpdateCursor()
        {
            // Pointer position is requested only during our own mouse capture.
            var pixel=Forms.Cursor.Position;
            if (!screenBounds.Contains(pixel)) ChangeScreen(Forms.Screen.FromPoint(pixel));
            cursor=new Point(pixel.X/scale,pixel.Y/scale);
        }

        static Rect Bounds(Window window)
        {
            if (!window.IsVisible) return Rect.Empty;
            return new Rect(window.PointToScreen(new Point()),
                window.PointToScreen(new Point(window.ActualWidth,window.ActualHeight)));
        }

        internal void AvoidWindows(Window panel,Window popup)
        {
            if (closed) return;
            var a=Bounds(panel);
            var b=Bounds(popup);
            if (a==details && b==banner) return;
            details=a;
            banner=b;
            if (view.Window.IsVisible) Paint();
        }

        // Keep the simulation in place. Only the rendered feet move around flyouts.
        internal static Vector Offset(Rect area,Point feet,double size,Size bubble,Rect panel,Rect popup,double dpi)
        {
            Rect InDips(Rect rect)
            {
                if (rect.IsEmpty) return rect;
                rect.Scale(1/dpi,1/dpi);
                return Rect.Intersect(area,rect);
            }
            var a=InDips(panel);
            var b=InDips(popup);
            if (a.IsEmpty && b.IsEmpty) return new Vector();
            double half=Math.Max(size*.46,bubble.Width/2+8);
            double height=size+bubble.Height+10;
            Rect Body(Point p) => new Rect(p.X-half,p.Y-height,2*half,height+4);
            var body=Body(feet);
            if (!body.IntersectsWith(a) && !body.IntersectsWith(b)) return new Vector();

            const double gap=8;
            Vector best=new Vector();
            double covered=double.MaxValue;
            double Overlap(Rect r,Rect other)
            {
                var part=Rect.Intersect(r,other);
                return part.IsEmpty ? 0 : part.Width*part.Height;
            }
            void TryRow(double bottom)
            {
                if (bottom-height<area.Top || bottom>area.Bottom-4) return;
                void TryX(double x)
                {
                    var p=new Point(Math.Max(area.Left+half,Math.Min(x,area.Right-half)),bottom);
                    var r=Body(p);
                    double overlap=Overlap(r,a)+Overlap(r,b);
                    if (overlap<covered || (overlap==covered && (p-feet).LengthSquared<best.LengthSquared))
                    {
                        covered=overlap;
                        best=p-feet;
                    }
                }
                TryX(feet.X);
                if (!a.IsEmpty) { TryX(a.Left-half-gap); TryX(a.Right+half+gap); }
                if (!b.IsEmpty) { TryX(b.Left-half-gap); TryX(b.Right+half+gap); }
            }
            // Prefer the floor. On narrow desktops also try above a banner or panel.
            TryRow(feet.Y);
            if (covered>0)
            {
                if (!a.IsEmpty) { TryRow(a.Top-gap-4); TryRow(a.Bottom+height+gap); }
                if (!b.IsEmpty) { TryRow(b.Top-gap-4); TryRow(b.Bottom+height+gap); }
            }
            return best;
        }

        internal void Sync(bool hide,bool muted,Point? target)
        {
            bool changed=life.Animate!=Motion.Active;
            life.Animate=Motion.Active;
            if (muted && life.Reporting && !Sample) Cancel();
            if (!life.Held)
            {
                changed|=ChangeScreen(Forms.Screen.FromPoint(new Pixel((int)(life.X*scale),(int)((life.Y-8)*scale))));
                if (life.Reporting && target!=liveTarget)
                {
                    // A DPI change, taskbar overflow or Explorer restart can move the target.
                    if (target.HasValue && screenBounds.Contains((int)target.Value.X,(int)target.Value.Y))
                        life.Remind(life.Text ?? pending,target.Value.X/scale);
                    else life.Remind(life.Text ?? pending,null);
                }
            }
            liveTarget=target;
            if (hide)
            {
                actions?.Close();
                ReleaseRight();
                EndDrag(true);
                timer.Stop();
                if (view.Window.IsVisible) view.Window.Hide();
                return;
            }
            if (!view.Window.IsVisible)
            {
                Advance();
                view.Window.Show();
                lastX=int.MinValue;
                Paint();
                Schedule();
            }
            else if (changed) Advance();
        }

        string pending;
        PetLine[] readings;
        internal void Remind(string text,bool sample=false,PetLine[] lines=null)
        {
            if (!Available) return;
            Sample=sample;
            pending=text;
            readings=lines;
            if (liveTarget.HasValue)
                ChangeScreen(Forms.Screen.FromPoint(new Pixel((int)liveTarget.Value.X,(int)liveTarget.Value.Y)));
            // A stationary pet may not have ticked for several seconds.
            life.Step(clock.Elapsed.TotalSeconds,null,true);
            life.Remind(text,liveTarget?.X/scale);
            Paint();
            Schedule();
        }

        internal void ChangeLanguage()
        {
            actions?.Close();
            actions=null;
            life.Dismiss();
            view.Localize();
            if (view.Window.IsVisible) Paint();
        }

        internal void Cancel()
        {
            pending=null;
            Sample=false;
            readings=null;
            life.CancelReport(true);
            if (view.Window.IsVisible && !closed) Paint();
        }

        void Advance()
        {
            if (rightDown)
            {
                if (Mouse.RightButton==MouseButtonState.Pressed) return;
                ReleaseRight();
            }
            if (actions?.IsOpen==true) return;
            if (life.Held)
            {
                if (Mouse.LeftButton!=MouseButtonState.Pressed || !view.Actor.IsMouseCaptured) EndDrag(true);
                else UpdateCursor();
            }
            life.Roam=prefs.PetRoam && offset==new Vector();
            life.Step(clock.Elapsed.TotalSeconds,life.Held ? (Point?)cursor : null,view.Actor.IsMouseOver);
            if (!life.Reporting) { pending=null; readings=null; Sample=false; }
            Paint();
            Schedule();
        }

        void Schedule()
        {
            if (closed || !view.Window.IsVisible) return;
            if (!life.Animate && !life.Held && life.Action==PetAction.Stand && life.Text==null)
            {
                timer.Stop();
                return;
            }
            int ms=FrameDelay(life);
            if (timer.Interval.TotalMilliseconds!=ms) timer.Interval=TimeSpan.FromMilliseconds(ms);
            if (!timer.IsEnabled) timer.Start();
        }

        internal static int FrameDelay(PetLife state)
        {
            if (state.Held) return 16;
            if (!state.Animate) return 250;
            if (state.Text!=null && (state.Phase<.18 || state.SpeechLeft<.42)) return 32;
            switch (state.Action)
            {
                case PetAction.Walk:
                case PetAction.Fly:
                case PetAction.Jump:
                case PetAction.Fall: return 16;
                case PetAction.Stand:
                case PetAction.Blink:
                    if (state.Text!=null) return 100;
                    return Math.Max(16,(int)Math.Ceiling(state.RestSeconds*1000));
                case PetAction.Sleep: return 100;
                case PetAction.Heart: return 32;
                case PetAction.Magic:
                case PetAction.Cheer: if (state.Phase<1.05) return 32; break;
                case PetAction.Point: return state.Target.HasValue ? 32 : 66;
            }
            return state.Action>=PetAction.Heart ? PetArt.ClipDelay(state.Action,state.Phase) : 32;
        }

        void Paint()
        {
            var win=view.Window;
            var area=life.Area;
            view.Say(life.Text,life.Reporting ? readings : null);
            var feet=new Point(life.X,life.Y);
            if (!life.Held)
                offset=Offset(area,feet,life.Size,life.Text==null ? new Size() : view.Cloud.DesiredSize,details,banner,scale);
            else if (life.Dragging) offset=new Vector();
            feet+=offset;
            double left=Math.Max(area.Left,Math.Min(feet.X-win.Width/2,area.Right-win.Width));
            double top=view.StageTop(feet.Y,life.Floor);
            int px=(int)Math.Round(left*scale),py=(int)Math.Round(top*scale);
            if (px!=lastX || py!=lastY)
            {
                SetWindowPos(handle,IntPtr.Zero,px,py,0,0,0x15);
                lastX=px; lastY=py;
            }
            view.Draw(life.Action,life.Phase,feet.X-left,feet.Y-top,life.Facing,
                life.Angle,life.Floor-top,offset==new Vector() ? life.Target-left : null,life.Animate,life.Time,life.SpeechLeft);
        }

        public void Dispose()
        {
            if (closed) return;
            closed=true;
            actions?.Close();
            ReleaseRight();
            timer.Stop();
            EndDrag(true);
            view.Window.Close();
            PetArt.ClearCache();
        }
    }
}
