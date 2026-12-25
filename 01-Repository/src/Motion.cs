using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace TOKENER
{
    internal static class Motion
    {
        internal static bool Enabled;
        internal static bool Active => Enabled && SystemParameters.ClientAreaAnimation;

        static DoubleAnimation Tween(double from,double to,int ms)
        {
            return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)) {
                EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut },
                FillBehavior=FillBehavior.Stop
            };
        }

        static readonly DependencyPropertyDescriptor Pressed =
            DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty,typeof(ButtonBase));

        internal static void Wire(FrameworkElement root)
        {
            if (root is ScrollViewer scroller) Scrolls.GetValue(scroller,v=>new WheelMotion(v));
            if (root is UniformGrid bar && bar.Parent is Border && bar.Rows==1 &&
                bar.Children.Count>0 && bar.Children[0] is RadioButton)
                new SegmentBar(bar);
            if (root is ButtonBase b)
            {
                b.Loaded+=Attach;
                if (b is CheckBox toggle)
                {
                    toggle.Checked+=SlideSwitch;
                    toggle.Unchecked+=SlideSwitch;
                    toggle.IsVisibleChanged+=(s,e)=>{
                        if (!toggle.IsVisible) return;
                        toggle.ApplyTemplate();
                        PositionSwitch(toggle,false);
                    };
                }
                if (b.Name=="Refresh" || b.Name=="AnalysisRefresh" || b.Name=="CardsRefresh" || b.Name=="PlannerRefresh" || b.Name=="SyncNow")
                {
                    b.IsEnabledChanged+=Spin;
                    b.IsVisibleChanged+=Spin;
                }
                if (b is RadioButton radio && radio.GroupName=="Palette") radio.Checked+=Select;
                return;
            }
            foreach(var item in LogicalTreeHelper.GetChildren(root))
                if(item is FrameworkElement child) Wire(child);
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer,WheelMotion> Scrolls =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer,WheelMotion>();

        internal static void Top(ScrollViewer view)
        {
            if (Scrolls.TryGetValue(view,out var scroll)) scroll.Stop();
            view.ScrollToTop();
        }

        sealed class WheelMotion
        {
            readonly ScrollViewer view;
            readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
            double start, target, duration;
            int direction;

            internal WheelMotion(ScrollViewer viewer)
            {
                view=viewer;
                view.PreviewMouseWheel+=Wheel;
                view.PreviewMouseDown+=(s,e)=>Stop();
                view.PreviewTouchDown+=(s,e)=>Stop();
                view.PreviewKeyDown+=(s,e)=>Stop();
                view.IsVisibleChanged+=(s,e)=>{ if(!view.IsVisible) Stop(); else Edges(); };
                view.Loaded+=(s,e)=>Edges();
                view.ScrollChanged+=(s,e)=>Edges();
                view.Unloaded+=(s,e)=>Stop();
            }

            void Edges()
            {
                if (!view.IsVisible) return;
                void Fade(string name,double remaining)
                {
                    if (view.Template?.FindName(name,view) is Border edge)
                        edge.Opacity=SystemParameters.HighContrast ? 0 : Math.Max(0,Math.Min(1,remaining/12));
                }
                Fade("TopFade",view.VerticalOffset);
                Fade("BottomFade",view.ScrollableHeight-view.VerticalOffset);
            }

            internal void Stop()
            {
                if (!elapsed.IsRunning) return;
                CompositionTarget.Rendering-=Frame;
                elapsed.Reset();
            }

            void Wheel(object sender,System.Windows.Input.MouseWheelEventArgs e)
            {
                if (!Active || view.ScrollableHeight<=0 || e.Delta==0 ||
                    System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.None)
                {
                    Stop();
                    return;
                }
                int lines=SystemParameters.WheelScrollLines;
                if (lines==0) { Stop(); e.Handled=true; return; }
                double step=lines<0 ? view.ViewportHeight : Math.Min(view.ViewportHeight,lines*17.0);
                int sign=Math.Sign(e.Delta);
                start=view.VerticalOffset;
                // Retain pending distance for a burst, discard it on reversal.
                double origin=elapsed.IsRunning && direction==sign ? target : start;
                direction=sign;
                target=Math.Max(0,Math.Min(view.ScrollableHeight,origin-step*e.Delta/120.0));
                e.Handled=true;
                if (target==start) { Stop(); return; }
                duration=Math.Abs((double)e.Delta)<120 ? 78 : 158;
                if (!elapsed.IsRunning) CompositionTarget.Rendering+=Frame;
                elapsed.Restart();
            }

            void Frame(object sender,EventArgs e)
            {
                if (!view.IsVisible) { Stop(); return; }
                double t=Active ? Math.Min(1,elapsed.Elapsed.TotalMilliseconds/duration) : 1;
                double offset=target+(start-target)*Math.Pow(1-t,3);
                view.ScrollToVerticalOffset(Math.Min(view.ScrollableHeight,offset));
                if (t>=1 || view.ScrollableHeight<=0) Stop();
            }
        }

        // Each cell clips the same moving capsule in its own local coordinates.
        // This keeps the labels stationary and inverts only the covered text.
        sealed class SegmentBar
        {
            readonly UniformGrid bar;
            readonly System.Diagnostics.Stopwatch clock=new System.Diagnostics.Stopwatch();
            readonly Border[] layers;
            RadioButton selected;
            Rect start, target, current;
            double duration;
            Point? down;
            bool showing, dragging;

            internal SegmentBar(UniformGrid grid)
            {
                bar=grid;
                layers=new Border[bar.Children.Count];
                foreach (RadioButton item in bar.Children)
                    if (item.IsChecked==true) selected=item;
                bar.AddHandler(ToggleButton.CheckedEvent,new RoutedEventHandler(Checked));
                bar.SizeChanged+=(s,e)=>Reset();
                bar.IsVisibleChanged+=(s,e)=>{ if (!bar.IsVisible) Reset(); };
                bar.Unloaded+=(s,e)=>Reset();
                bar.PreviewMouseLeftButtonDown+=(s,e)=>{
                    var point=e.GetPosition(bar);
                    down=selected!=null && At(point.X).IsEnabled ? (Point?)point : null;
                };
                bar.PreviewMouseMove+=MovePointer;
                bar.PreviewMouseLeftButtonUp+=Release;
                bar.LostMouseCapture+=(s,e)=>{
                    if (dragging && !bar.IsMouseCaptured) Reset();
                };
            }

            RadioButton At(double x)
            {
                int index=(int)(x*layers.Length/Math.Max(1,bar.ActualWidth));
                return (RadioButton)bar.Children[Math.Max(0,Math.Min(layers.Length-1,index))];
            }

            static Rect Bounds(FrameworkElement cell)
            {
                var offset=VisualTreeHelper.GetOffset(cell);
                return new Rect(offset.X+3,3,Math.Max(0,cell.ActualWidth-6),Math.Max(0,cell.ActualHeight-6));
            }

            bool Prepare(RadioButton from)
            {
                if (showing) return true;
                if (from==null || !from.IsVisible || from.ActualWidth<=6 || bar.ActualHeight<=6) return false;
                for (int i=0;i<layers.Length;i++)
                {
                    var item=(RadioButton)bar.Children[i];
                    layers[i]=item.Template?.FindName("Choice",item) as Border;
                    if (layers[i]==null) return false;
                }
                foreach (var layer in layers)
                {
                    layer.Margin=new Thickness(0);
                    layer.CornerRadius=new CornerRadius(0);
                    layer.Clip=new RectangleGeometry {RadiusX=15,RadiusY=15};
                    layer.Visibility=Visibility.Visible;
                }
                showing=true;
                Paint(Bounds(from));
                return true;
            }

            void Paint(Rect frame)
            {
                current=frame;
                for (int i=0;i<layers.Length;i++)
                {
                    var local=frame;
                    local.Offset(-VisualTreeHelper.GetOffset(bar.Children[i]).X,0);
                    ((RectangleGeometry)layers[i].Clip).Rect=local;
                }
            }

            void Stop()
            {
                if (!clock.IsRunning) return;
                CompositionTarget.Rendering-=Frame;
                clock.Reset();
            }

            void Reset()
            {
                down=null;
                dragging=false;
                if (bar.IsMouseCaptured) bar.ReleaseMouseCapture();
                Finish();
            }

            void Finish()
            {
                Stop();
                if (!showing) return;
                showing=false;
                foreach (var layer in layers)
                {
                    layer.ClearValue(FrameworkElement.MarginProperty);
                    layer.ClearValue(Border.CornerRadiusProperty);
                    layer.ClearValue(UIElement.ClipProperty);
                    layer.ClearValue(UIElement.VisibilityProperty);
                }
            }

            void Checked(object sender,RoutedEventArgs e)
            {
                var previous=selected;
                if (!(e.OriginalSource is RadioButton radio) || radio.Parent!=bar) return;
                selected=radio;
                if (!Active || !bar.IsVisible || dragging || !Prepare(previous)) { Reset(); return; }
                Slide();
            }

            void Slide()
            {
                // A second click starts at the last rendered position, even mid-flight.
                start=current;
                target=Bounds(selected);
                double distance=Math.Abs(target.X-start.X);
                if (!Active || distance<.5) { Reset(); return; }
                duration=Math.Min(268,142+61*distance/Math.Max(1,selected.ActualWidth));
                if (!clock.IsRunning) CompositionTarget.Rendering+=Frame;
                clock.Restart();
            }

            void Frame(object sender,EventArgs e)
            {
                double t=clock.Elapsed.TotalMilliseconds/duration;
                if (!Active || !bar.IsVisible || t>=1) { Finish(); return; }
                double u=1-Math.Pow(1-t,3);
                Paint(new Rect(start.X+(target.X-start.X)*u,target.Y,
                    start.Width+(target.Width-start.Width)*u,target.Height));
            }

            void MovePointer(object sender,System.Windows.Input.MouseEventArgs e)
            {
                if (down==null) return;
                if (e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed)
                {
                    down=null;
                    if (dragging) Reset();
                    return;
                }
                var point=e.GetPosition(bar);
                if (!dragging)
                {
                    var delta=point-down.Value;
                    if (Math.Abs(delta.Y)>SystemParameters.MinimumVerticalDragDistance && Math.Abs(delta.Y)>Math.Abs(delta.X))
                    { down=null; return; }
                    if (Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance) return;
                    if (!Prepare(selected)) { Reset(); return; }
                    dragging=true;
                    Stop();
                    if (!bar.CaptureMouse()) { Reset(); return; }
                }
                var box=Bounds(selected);
                box.X=Math.Max(3,Math.Min(bar.ActualWidth-box.Width-3,point.X-box.Width/2));
                Paint(box);
                e.Handled=true;
            }

            void Release(object sender,System.Windows.Input.MouseButtonEventArgs e)
            {
                down=null;
                if (!dragging) return;
                e.Handled=true;
                var point=e.GetPosition(bar);
                dragging=false;
                bar.ReleaseMouseCapture();
                if (point.Y>=0 && point.Y<=bar.ActualHeight && point.X>=0 && point.X<=bar.ActualWidth)
                {
                    var item=At(point.X);
                    if (item.IsEnabled && item!=selected)
                    {
                        // QuickView also maps Click to the corresponding saved preference.
                        item.Focus();
                        item.IsChecked=true;
                        item.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        return;
                    }
                }
                Slide();
            }
        }

        static void SlideSwitch(object sender,RoutedEventArgs e)
        {
            var box=(CheckBox)sender;
            PositionSwitch(box,Active && box.IsVisible);
        }

        static void PositionSwitch(CheckBox box,bool animate)
        {
            if (!(box.Template?.FindName("Handle",box) is FrameworkElement handle)) return;
            var shift=handle.RenderTransform as TranslateTransform;
            if (shift==null || shift.IsFrozen) handle.RenderTransform=shift=new TranslateTransform();
            // Keep layout fixed. Begin the next slide at the displayed position
            // before updating the base value that takes over after the animation.
            double to=box.IsChecked==true ? 15 : 0;
            double from=shift.X;
            shift.BeginAnimation(TranslateTransform.XProperty,
                animate && from!=to ? Tween(from,to,165) : null);
            shift.X=to;
        }

        static void Spin(object sender,DependencyPropertyChangedEventArgs e)
        {
            var b=(ButtonBase)sender;
            var rotation=b.RenderTransform as RotateTransform;
            if (rotation==null || rotation.IsFrozen) b.RenderTransform=rotation=new RotateTransform();
            bool active=b.IsVisible && !b.IsEnabled && Active;
            if (active==rotation.HasAnimatedProperties) return;
            rotation.BeginAnimation(RotateTransform.AngleProperty,active ?
                new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(930)) { RepeatBehavior=RepeatBehavior.Forever } : null);
        }

        static void Attach(object sender,RoutedEventArgs e)
        {
            var b=(ButtonBase)sender;
            if (b is CheckBox box && box.IsVisible) PositionSwitch(box,false);
            b.MouseEnter+=RefreshButton;
            b.MouseLeave+=RefreshButton;
            b.IsEnabledChanged+=EnabledChanged;
            Pressed.AddValueChanged(b,RefreshButton);
            b.Unloaded+=Detach;
            RefreshButton(b,EventArgs.Empty);
        }

        static void Select(object sender,RoutedEventArgs e)
        {
            var b=(RadioButton)sender;
            if (!Active || !b.IsVisible) return;
            var mark=b.Template?.FindName("Rim",b) as Border;
            if (mark==null) return;
            mark.RenderTransformOrigin=new Point(.5,.5);
            var scale=new ScaleTransform();
            mark.RenderTransform=scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,Tween(.84,1,185));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,Tween(.91,1,185));
        }

        static void Detach(object sender,RoutedEventArgs e)
        {
            var b=(ButtonBase)sender;
            b.MouseEnter-=RefreshButton;
            b.MouseLeave-=RefreshButton;
            b.IsEnabledChanged-=EnabledChanged;
            Pressed.RemoveValueChanged(b,RefreshButton);
            b.Unloaded-=Detach;
        }

        static void EnabledChanged(object sender,DependencyPropertyChangedEventArgs e) => RefreshButton(sender,EventArgs.Empty);
        static void RefreshButton(object sender,EventArgs e)
        {
            var b=(ButtonBase)sender;
            Feedback(b,b.IsEnabled && b.IsMouseOver,b.IsEnabled && b.IsPressed);
        }

        static void Move(Animatable target,DependencyProperty key,double value,int ms)
        {
            double from=(double)target.GetValue(key);
            target.SetValue(key,value);
            target.BeginAnimation(key,Active && from!=value ? Tween(from,value,ms) : null);
        }

        // Include arrows supplied by a content template as well as inline paths.
        static Path NavigationArrow(DependencyObject root)
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                if (child is Path icon && icon.Tag is string tag &&
                    (tag=="Next" || tag=="Previous" || tag=="External")) return icon;
                var arrow=NavigationArrow(child);
                if (arrow!=null) return arrow;
            }
            return null;
        }

        internal static void Feedback(ButtonBase b,bool hover,bool down)
        {
            var face=b.Template?.FindName("Face",b) as FrameworkElement;
            var wash=b.Template?.FindName("Wash",b) as Border;
            if (face==null || wash==null) return;
            int ms=down ? 75 : 165;
            double from=wash.Opacity;
            bool strong=b.Background==Visuals.Brush("Accent") || (b is RadioButton rb && rb.IsChecked==true);
            double opacity=down ? (strong ? .23 : .135) : hover ? (strong ? .13 : .065) : 0;
            wash.Opacity=opacity;
            wash.BeginAnimation(UIElement.OpacityProperty,Active && from!=opacity ? Tween(from,opacity,ms) : null);
            var scale=face.RenderTransform as ScaleTransform;
            if (scale==null || scale.IsFrozen) face.RenderTransform=scale=new ScaleTransform();
            double size=down && Active ? 1-Math.Min(.085,3.6/Math.Max(1,face.ActualWidth)) : 1;
            Move(scale,ScaleTransform.ScaleXProperty,size,ms);
            Move(scale,ScaleTransform.ScaleYProperty,size,ms);
            if (!(b is Button) || b.Content is string && b.ContentTemplate==null) return;
            var arrow=NavigationArrow(face);
            if (arrow==null) return;
            bool external=(string)arrow.Tag=="External";
            var shift=arrow.RenderTransform as TranslateTransform;
            if (shift==null || shift.IsFrozen) arrow.RenderTransform=shift=new TranslateTransform();
            double distance=external ? 1.5 : (string)arrow.Tag=="Previous" ? -1.8 : 1.8;
            double offset=Active && hover && !down ? distance : 0;
            Move(shift,TranslateTransform.XProperty,offset,ms);
            Move(shift,TranslateTransform.YProperty,external ? -offset : 0,ms);
        }

        internal static void Enter(FrameworkElement item, double x=0, double y=6, int ms=165)
        {
            item.BeginAnimation(UIElement.OpacityProperty,null);
            var shift = new TranslateTransform();
            item.RenderTransform=shift;
            if (!Active) return;
            item.BeginAnimation(UIElement.OpacityProperty,Tween(.15,1,ms));
            if (x!=0) shift.BeginAnimation(TranslateTransform.XProperty,Tween(x,0,ms));
            if (y!=0) shift.BeginAnimation(TranslateTransform.YProperty,Tween(y,0,ms));
        }

        internal static void Reveal(Canvas chart)
        {
            if (!Active || !chart.IsVisible) return;
            var clip=new RectangleGeometry(new Rect(-3,-3,Meter.ContentWidth+10,chart.Height+6));
            var scale=new ScaleTransform(1,1);
            clip.Transform=scale;
            chart.Clip=clip;
            var wipe=Tween(0,1,370);
            wipe.Completed+=(s,e)=>{ if (chart.Clip==clip) chart.Clip=null; };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,wipe);
        }

        internal static void Fill(Border bar,double width)
        {
            if (width.Equals(bar.GetAnimationBaseValue(FrameworkElement.WidthProperty))) return;
            double previous=bar.ActualWidth;
            bar.Width=width;
            bar.BeginAnimation(FrameworkElement.WidthProperty,Active && bar.IsVisible ?
                Tween(previous,width,310) : null);
        }

        static readonly DependencyProperty ArcValue=DependencyProperty.RegisterAttached(
            "ArcValue",typeof(double),typeof(Motion),new PropertyMetadata(0d,(sender,e)=>{
                var path=(Path)sender;
                Meter.PaintArc(path,(double)e.NewValue);
            }));

        internal static void Ring(Path path,double radius,double fraction,bool available,bool reverse)
        {
            var shape=path.Tag as Tuple<double,bool>;
            bool resized=shape==null || shape.Item1!=radius || shape.Item2!=reverse;
            if (!resized && available && fraction.Equals(path.GetAnimationBaseValue(ArcValue))) return;
            double old=(double)path.GetValue(ArcValue);
            if (resized) path.Tag=Tuple.Create(radius,reverse);
            path.SetValue(ArcValue,fraction);
            path.BeginAnimation(ArcValue,Active && available && path.IsVisible && old!=fraction ?
                Tween(old,fraction,340) : null);
            Meter.PaintArc(path,(double)path.GetValue(ArcValue));
        }

        internal sealed class Flyout
        {
            internal bool Closing { get; private set; }
            int generation;

            internal void Show(Window window)
            {
                generation++;
                Closing=false;
                var root=(FrameworkElement)window.Content;
                root.IsHitTestVisible=true;
                Enter(root,0,10,190);
                if (!window.IsVisible) window.Show();
            }

            internal void Hide(Window window,Action done=null)
            {
                if (Closing || !window.IsVisible) return;
                int id=++generation;
                var root=(FrameworkElement)window.Content;
                void Finish()
                {
                    if (id!=generation) return;
                    window.Hide();
                    Closing=false;
                    root.IsHitTestVisible=true;
                    root.BeginAnimation(UIElement.OpacityProperty,null);
                    done?.Invoke();
                }
                Closing=true;
                if (!Active) { Finish(); return; }
                root.IsHitTestVisible=false;
                var exit=Tween(root.Opacity,0,115);
                exit.FillBehavior=FillBehavior.HoldEnd;
                exit.Completed+=(s,e)=>Finish();
                var move=new TranslateTransform();
                root.RenderTransform=move;
                move.BeginAnimation(TranslateTransform.YProperty,Tween(0,7,115));
                root.BeginAnimation(UIElement.OpacityProperty,exit);
            }
        }
    }
}

