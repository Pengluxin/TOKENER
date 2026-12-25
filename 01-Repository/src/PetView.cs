using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TOKENER
{
    // This surface also renders the offscreen test/preview. Positions are DIPs.
    internal sealed class PetView
    {
        internal readonly Window Window=Visuals.Load<Window>("Pet.xaml");
        internal readonly Image Actor;
        internal readonly Grid Cloud;
        readonly TextBlock speech;
        readonly StackPanel quota;
        readonly Canvas details;
        readonly Path emote,echo;
        readonly TranslateTransform drift=new TranslateTransform();
        PetLine[] shown;
        double appeared=Double.NaN;
        readonly Path guide,tip;
        readonly Ellipse guideLight;
        readonly TranslateTransform trail=new TranslateTransform();
        Point guideStart,guideControl,guideEnd;
        double guideSize;
        readonly TranslateTransform tailShift=new TranslateTransform();
        readonly ScaleTransform facing;
        readonly RotateTransform tilt;
        readonly Ellipse foot;
        int previous=-1;
        internal double Size { get; private set; }
        internal string Message => speech.Text;

        internal PetView()
        {
            Actor=Window.Find<Image>("Actor");
            Cloud=Window.Find<Grid>("Cloud");
            speech=Window.Find<TextBlock>("Speech");
            quota=Window.Find<StackPanel>("QuotaLines");
            details=Window.Find<Canvas>("Details");
            emote=Window.Find<Path>("Emote");
            echo=Window.Find<Path>("Echo");
            Cloud.RenderTransform=drift;
            guide=Window.Find<Path>("Guide");
            tip=Window.Find<Path>("Tip");
            guideLight=Window.Find<Ellipse>("GuideLight");
            guideLight.RenderTransform=trail;
            Window.Find<Path>("Tail").RenderTransform=tailShift;
            facing=Window.Find<ScaleTransform>("Facing");
            tilt=Window.Find<RotateTransform>("Tilt");
            foot=Window.Find<Ellipse>("Foot");
            Localize();
        }

        internal void Localize()
        {
            Window.Title=Ui.T("TOKENER 桌宠","TOKENER desktop pet");
            AutomationProperties.SetName(Actor,Ui.T("桌宠，单击回应，双击比心，长按提起摇晃，右键选择动作",
                "Desktop pet. Click to chat, double-click for hearts, drag to lift and shake, or right-click for actions."));
            AutomationProperties.SetName(Cloud,Ui.T("点按收起对话","Click to dismiss"));
            quota.Width=Ui.En ? 236 : 190;
            Cloud.MaxWidth=Ui.En ? 270 : 254;
        }

        internal void Resize(double size)
        {
            Size=size;
            Window.Width=Math.Max(318,Math.Ceiling(1.94*size));
            // Also leave headroom for the one-line bubble while swinging.
            Window.Height=size+Math.Ceiling(size*.32)+104;
        }

        // Keep the ground in the window until the shadow has faded completely.
        internal double StageTop(double feet,double floor) =>
            feet-Window.Height+4+Math.Max(0,Math.Min(floor-feet,Size*.32));

        TextBlock AddLine(PetLine line)
        {
            if (quota.Children.Count!=0)
            {
                var separator=new Border { Height=1,Margin=new Thickness(0,4,0,4) };
                separator.SetResourceReference(Border.BackgroundProperty,"Hairline");
                quota.Children.Add(separator);
            }
            var row=new DockPanel { Height=22 };
            quota.Children.Add(row);
            var dot=new Ellipse { Width=7,Height=7,Margin=new Thickness(0,0,8,0) };
            dot.SetResourceReference(Shape.FillProperty,line.Tint);
            row.Children.Add(dot);
            var amount=new TextBlock { Text=line.Amount,VerticalAlignment=VerticalAlignment.Center,
                TextAlignment=TextAlignment.Right,FontSize=14,FontWeight=FontWeights.SemiBold };
            amount.SetResourceReference(TextBlock.ForegroundProperty,line.Low ? (line.Inner ? "WeeklyDanger" : "Danger") : "Text");
            var rest=new TextBlock { Text=Ui.T("剩余","left"),VerticalAlignment=VerticalAlignment.Center,
                FontSize=12,Margin=Ui.En ? new Thickness(4,0,0,0) : new Thickness(5,0,6,0) };
            rest.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            var value=new StackPanel { Orientation=Orientation.Horizontal,Margin=Ui.En ? new Thickness(6,0,0,0) : new Thickness() };
            DockPanel.SetDock(value,Dock.Right);
            // English reads “75% left”, Chinese “剩余 75%”.
            if (!Ui.En) value.Children.Add(rest);
            value.Children.Add(amount);
            if (Ui.En) value.Children.Add(rest);
            row.Children.Add(value);
            var label=new TextBlock { Text=line.Label,VerticalAlignment=VerticalAlignment.Center,FontSize=13,
                TextTrimming=TextTrimming.CharacterEllipsis };
            row.Children.Add(label);
            return label;
        }

        internal void Say(string text,PetLine[] lines=null)
        {
            text=text ?? "";
            if (text.Length==0) lines=null;
            if (speech.Text==text && shown==lines) return;
            shown=lines;
            appeared=Double.NaN;
            speech.Text=text;
            quota.Children.Clear();
            bool readings=lines!=null && lines.Length>0;
            quota.ShowPart(readings);
            speech.ShowPart(!readings);
            Cloud.ShowPart(text.Length!=0);
            AutomationProperties.SetName(Cloud,text.Length==0 ? Ui.T("点按收起对话","Click to dismiss") : text+Ui.T("，点按收起",". Click to dismiss"));
            string tint=readings ? (Array.Find(lines,line=>line.Low) ?? lines[0]).Tint : "Short";
            guide.SetResourceReference(Shape.StrokeProperty,tint);
            tip.SetResourceReference(Shape.StrokeProperty,tint);
            guideLight.SetResourceReference(Shape.FillProperty,tint);
            if (text.Length==0) return;
            TextBlock announcement=speech;
            if (readings)
            {
                foreach (var line in lines)
                {
                    var label=AddLine(line);
                    if (announcement==speech) announcement=label;
                }
                AutomationProperties.SetName(announcement,text);
                AutomationProperties.SetLiveSetting(announcement,AutomationLiveSetting.Polite);
            }
            // Measure new content immediately even if the previous bubble was hidden.
            FrameworkElement content=readings ? (FrameworkElement)quota : speech;
            content.Measure(new Size(Cloud.MaxWidth-32,Double.PositiveInfinity));
            Cloud.Width=Math.Min(Cloud.MaxWidth,Math.Ceiling(content.DesiredSize.Width)+34);
            Window.Find<Border>("Balloon").InvalidateMeasure();
            Cloud.InvalidateMeasure();
            Cloud.Measure(new Size(Cloud.MaxWidth,Double.PositiveInfinity));
            Visuals.Announce(announcement);
        }

        static double Ease(double p)
        {
            p=Math.Max(0,Math.Min(1,p));
            return p*p*(3-2*p);
        }

        // A pair of small marks stays clear of the face, even on a mirrored pose.
        void Expression(PetAction action,double t,double x,double head,int sign,bool animate)
        {
            bool heart=action==PetAction.Heart;
            bool sparkle=action==PetAction.Smile || action==PetAction.Cheer ||
                action==PetAction.Magic || action==PetAction.Shake;
            bool show=animate && (heart || action==PetAction.Sleep || (sparkle && t<1.05));
            details.ShowPart(show);
            if (!show) return;
            var geometry=(Geometry)details.Resources[heart ? "HeartShape" : sparkle ? "SparkShape" : "SleepShape"];
            void Float(Path path,double p,double fraction,double side)
            {
                path.ShowPart(p>0 && p<1);
                if (p<=0 || p>=1) return;
                if (path.Data!=geometry)
                {
                    path.Data=geometry;
                    if (sparkle) path.SetResourceReference(Shape.FillProperty,"PetSleep");
                    else path.Fill=heart ? Brushes.PaleVioletRed : null;
                    if (heart || sparkle) path.Stroke=Brushes.WhiteSmoke;
                    else path.SetResourceReference(Shape.StrokeProperty,"PetSleep");
                    path.StrokeThickness=heart || sparkle ? 1 : 1.65;
                }
                double d=Size*fraction*(.72+.28*Ease(p*4));
                path.Width=path.Height=d;
                path.Opacity=Ease(p*5)*Ease((1-p)*3);
                Canvas.SetLeft(path,x+sign*Size*(side+.045*Math.Sin(p*Math.PI/2))-d/2);
                Canvas.SetTop(path,head+Size*(.17-.20*p)-d/2);
            }
            if (sparkle)
            {
                Float(emote,t/.76,.096,.21);
                Float(echo,(t-.16)/.88,.066,-.22);
            }
            else if (heart)
            {
                Float(emote,(t-.5)/1.25,.086,.22);
                Float(echo,(t-.84)/1.18,.054,-.21);
            }
            else
            {
                Float(emote,t%2.8/2.8,.061,.21);
                Float(echo,(t+1.4)%2.8/2.8,.045,.16);
            }
        }

        internal void Draw(PetAction action,double t,double x,double bottom,int sign,
            double angle,double floor,double? target,bool animate,double time,double speechLeft=Double.PositiveInfinity)
        {
            int id=PetArt.Pose(action,t,animate);
            var bitmap=PetArt.Frame(id);
            if (previous!=id)
            {
                Actor.Source=bitmap;
                previous=id;
            }
            double unit=Size/PetArt.Unit(id);
            double width=unit*bitmap.PixelWidth, height=unit*bitmap.PixelHeight;
            double pivot=width*.5+PetArt.CenterOffset(id)*unit;
            double lift=0;
            if (animate)
            {
                switch (action)
                {
                    case PetAction.Walk: lift=Size*.014*(1-Math.Cos(t*9*Math.PI/2)); break;
                    case PetAction.Fly: lift=2.8*Math.Sin(t*3*Math.PI); break;
                    case PetAction.Land: lift=-Size*.009*Math.Sin(Math.PI*Math.Min(1,t/.29)); break;
                    case PetAction.Smile: lift=Size*.046*Math.Sin(Math.PI*Math.Min(1,t/.5)); break;
                    case PetAction.Stretch: lift=Size*.022*Math.Sin(Math.PI*Math.Min(1,t/2.4)); break;
                    case PetAction.Bow: angle+=sign*3*Math.Sin(Math.PI*Math.Min(1,t/1.6)); break;
                    case PetAction.Sleep:
                        lift=(1+Math.Sin(time*2))*.42; break;
                }
            }
            Actor.Width=width;
            Actor.Height=height;
            Actor.RenderTransformOrigin=new Point(pivot/width,action==PetAction.Bow ? .92 : .17);
            facing.ScaleX=sign;
            tilt.Angle=animate ? angle : 0;
            var ink=PetArt.Bounds(id);
            ink.Scale(unit,unit);
            double top=bottom-ink.Bottom-lift-1.5;
            double pivotY=height*Actor.RenderTransformOrigin.Y;
            ink.Offset(-pivot,-pivotY);
            ink=Actor.RenderTransform.TransformBounds(ink);
            ink.Offset(0,pivotY);
            x=Math.Max(2-ink.Left,Math.Min(Window.Width-ink.Right-2,x));
            top=Math.Max(2-ink.Top,Math.Min(Window.Height-ink.Bottom-1,top));
            Canvas.SetLeft(Actor,x-pivot);
            Canvas.SetTop(Actor,top);
            double grounded=1-Ease((floor-bottom+lift)/(Size*.32));
            foot.ShowPart(grounded>0 && floor<=Window.Height);
            if (grounded>0)
            {
                foot.Width=Size*(.36+.23*grounded);
                foot.Opacity=grounded;
                Canvas.SetLeft(foot,x-foot.Width/2);
                Canvas.SetTop(foot,floor-7);
            }
            double head=top+ink.Top;
            Expression(action,t,x,head,sign,animate);
            if (Cloud.Visibility==Visibility.Visible)
            {
                if (Double.IsNaN(appeared) || appeared>time) appeared=time;
                double enter=animate ? Ease((time-appeared)/.16) : 1;
                Cloud.Opacity=animate ? Math.Min(enter,Ease(speechLeft/.22)) : 1;
                drift.Y=(1-enter)*4;
                var d=Cloud.DesiredSize;
                double left=Math.Max(8,Math.Min(Window.Width-d.Width-8,x-d.Width/2));
                Canvas.SetLeft(Cloud,left);
                Canvas.SetTop(Cloud,Math.Max(5,head-d.Height-7));
                tailShift.X=Math.Max(14,Math.Min(d.Width-31,x-left-8));
            }
            bool show=action==PetAction.Point && target.HasValue && id==23;
            guide.ShowPart(show);
            tip.ShowPart(show);
            guideLight.ShowPart(show && animate);
            if (!show) return;
            var start=new Point(x+sign*.325*Size,top+Size*.50);
            var end=new Point(Math.Max(7,Math.Min(Window.Width-7,target.Value)),bottom-6);
            if (guide.Data==null || guideStart!=start || guideEnd!=end || guideSize!=Size)
            {
                guideStart=start;
                guideEnd=end;
                guideSize=Size;
                guideControl=new Point(end.X,start.Y+Size*.17);
                var curve=new StreamGeometry();
                using (var c=curve.Open())
                {
                    c.BeginFigure(start,false,false);
                    c.QuadraticBezierTo(guideControl,end,true,true);
                }
                curve.Freeze();
                guide.Data=curve;
                Canvas.SetLeft(tip,end.X-5);
                Canvas.SetTop(tip,end.Y-1);
            }
            if (animate)
            {
                // Move a single glint along the fixed quadratic. Keep the path frozen.
                double p=t%1.35/1.35;
                var point=start+(guideControl-start)*(2*p*(1-p))+(end-start)*(p*p);
                trail.X=point.X-guideLight.Width/2;
                trail.Y=point.Y-guideLight.Height/2;
                guideLight.Opacity=Ease(p*5)*Ease((1-p)*5);
            }
            tip.Opacity=animate ? .76+.24*Math.Sin(6*t) : 1;
        }
    }
}
