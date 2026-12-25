using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TOKENER
{
    // The settings preview and the action picker share names, ordering and artwork.
    internal static class PetMoves
    {
        internal static readonly PetAction[] Actions=new[]{
            PetAction.Wave,PetAction.Smile,PetAction.Blink,PetAction.Bow,PetAction.Stretch,
            PetAction.Walk,PetAction.Fly,PetAction.Stand,PetAction.Sleep,PetAction.Point,
            PetAction.Lift,PetAction.Shake,PetAction.Fall,PetAction.Land
        }.Concat(PetArt.Clips.Select(c=>c.Action)).ToArray();
        static readonly string[] chinese=new[]{
            "挥手","开心","眨眼","鞠躬","伸懒腰",
            "散步","振翅","站立","小憩","指向额度",
            "被提起","摇晃","下落","落地"
        }.Concat(PetArt.Clips.Select(c=>c.Name)).ToArray();
        static readonly string[] english=new[]{
            "Wave","Smile","Blink","Bow","Stretch",
            "Walk","Fly","Stand","Nap","Point",
            "Pick up","Shake","Fall","Land"
        }.Concat(PetArt.Clips.Select(c=>c.English)).ToArray();
        internal static string[] Names => Ui.En ? english : chinese;

        internal static void Preview(Image image,PetAction pose,double time,bool motion)
        {
            double duration=PetArt.Duration(pose);
            double t=time%duration;
            var action=pose;
            double jump=0;
            if (motion && pose==PetAction.Jump)
            {
                double progress=Math.Max(0,(t/duration-.18)/.64);
                if (progress>=1) pose=PetAction.Land;
                else jump=4*progress*(1-progress);
            }
            if (motion && pose==PetAction.Blink && t>.22) pose=PetAction.Stand;
            if (motion && pose==PetAction.Fall && t>.68) pose=PetAction.Land;
            var frame=PetArt.Frame(PetArt.Pose(pose,motion ? t : 0,motion));
            if (image.Source!=frame) image.Source=frame;
            if (!motion) { image.RenderTransform=Transform.Identity; return; }

            // Reserve the full travel up front, so a loop does not pulse in scale
            // or crop the horns at the top of the tile.
            double angle=0,y=0,scale=1;
            switch (action)
            {
                case PetAction.Fall:
                    scale=.74;
                    y=-.12+.24*Math.Pow(Math.Min(1,t/.68),2);
                    break;
                case PetAction.Jump: scale=.86; y=.06-.12*jump; break;
                case PetAction.Fly: scale=.93; y=.03*Math.Sin(6*t); break;
                case PetAction.Stretch:
                case PetAction.Smile: scale=.92; y=.036-.07*Math.Sin(1.43*t); break;
                case PetAction.Shake: scale=.81; angle=13*Math.Sin(10*t); break;
                case PetAction.Lift: scale=.91; angle=5*Math.Sin(5*t); break;
                default: image.RenderTransform=Transform.Identity; return;
            }
            var matrix=Matrix.Identity;
            matrix.Scale(scale,scale);
            matrix.Rotate(angle);
            matrix.Translate(0,y*image.Height);
            if (image.RenderTransform is MatrixTransform transform && !transform.IsFrozen)
                transform.Matrix=matrix;
            else
            {
                image.RenderTransformOrigin=new Point(.5,.5);
                image.RenderTransform=new MatrixTransform(matrix);
            }
        }
    }

    internal sealed class PetMenu
    {
        internal readonly ContextMenu Panel=Visuals.Load<ContextMenu>("PetMenu.xaml");
        readonly DispatcherTimer preview=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(85) };
        readonly Stopwatch elapsed=new Stopwatch();
        readonly Random random=new Random();
        readonly Action<bool> pause;
        readonly Image[] icons=new Image[PetMoves.Actions.Length];
        readonly ImageSource[] stills=PetArt.Thumbnails();
        readonly Brush surface=Visuals.Brush("Surface");
        internal bool CurrentTheme => surface==Visuals.Brush("Surface");
        int active=-1,lastTile;
        const int Columns=6;
        internal bool IsOpen => Panel.IsOpen;

        internal PetMenu(Action<PetAction> perform,Action settings,Action<bool> pause)
        {
            this.pause=pause;
            if (Ui.En) Panel.Width=480;
            Panel.Resources["PetActionsTitle"]=Ui.T("桌宠动作","Pet actions");
            Panel.Resources["PetActionsHint"]=Ui.T("悬停预览，单击表演","Hover to preview. Click to play.");
            Panel.Resources["PetActionsHelp"]=Ui.T("用方向键选择，按回车表演，按 Tab 切换到设置按钮，按 Esc 收起",
                "Use the arrow keys to choose an action, Enter to play, Tab for settings and Esc to close.");
            Panel.Resources["PetSettingsText"]=Ui.T("设置","Settings");
            Panel.Resources["PetSettingsHelp"]=Ui.T("打开桌宠设置","Open pet settings");
            Panel.Resources["PetActionsList"]=Ui.T("可选动作","Available actions");
            Panel.CustomPopupPlacementCallback=Place;
            Panel.Opened+=(s,e)=>{
                pause(true);
                if (Panel.Template.FindName("Hint",Panel) is TextBlock hint)
                    hint.Text=Motion.Active ? (string)Panel.Resources["PetActionsHint"] : Ui.T("单击展示静态姿势","Click to show a still pose.");
                if (Panel.Template.FindName("Moves",Panel) is ScrollViewer moves)
                {
                    Motion.Wire(moves);
                    Motion.Top(moves);
                }
                if (Panel.Template.FindName("Body",Panel) is FrameworkElement body) Motion.Enter(body,0,5,135);
            };
            Panel.Closed+=(s,e)=>{ if (!IsOpen) Resume(); };
            Panel.PreviewKeyDown+=Navigate;
            Panel.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
                if (!(e.OriginalSource is Button b) || b.Name!="Settings") return;
                Close();
                settings();
            }));
            preview.Tick+=(s,e)=>DrawPreview();
            for(int i=0;i<icons.Length;i++)
            {
                int index=i;
                var image=new Image { Width=50, Height=49 };
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                icons[i]=image;
                image.Source=stills[(int)PetMoves.Actions[i]];
                var tile=AddItem(PetMoves.Names[i],image,()=>perform(PetMoves.Actions[index]));
                if (Ui.En && PetMoves.Actions[i]==PetAction.Point)
                {
                    tile.ToolTip="Point to the quota on the taskbar";
                    AutomationProperties.SetHelpText(tile,(string)tile.ToolTip);
                }
                tile.MouseEnter+=(s,e)=>Highlight(index);
                tile.GotKeyboardFocus+=(s,e)=>Highlight(index);
                tile.MouseLeave+=(s,e)=>{ if (active==index) Highlight(-1); };
                tile.LostKeyboardFocus+=(s,e)=>{ if (active==index) Highlight(-1); };
            }
            PetAction? previous=null;
            AddItem(Ui.T("随机动作","Shuffle"),(Viewbox)Panel.Resources["Shuffle"],()=>{
                // Keep a surprise action local. Only a deliberate request should point at usage.
                PetAction move;
                do { move=PetMoves.Actions[random.Next(icons.Length)]; }
                while (move==PetAction.Point || move==PetAction.Stand || move==previous);
                previous=move;
                perform(move);
            });
        }

        MenuItem AddItem(string label,FrameworkElement picture,Action run)
        {
            var content=new StackPanel { ClipToBounds=true };
            content.Children.Add(picture);
            content.Children.Add(new TextBlock { Text=label,TextAlignment=TextAlignment.Center,
                Margin=new Thickness(0,2,0,0),FontSize=12 });
            var tile=new MenuItem { Header=content,StaysOpenOnClick=true };
            AutomationProperties.SetName(tile,label);
            tile.Click+=(s,e)=>{ Close(); run(); };
            Panel.Items.Add(tile);
            return tile;
        }

        void Navigate(object sender,KeyEventArgs e)
        {
            if (e.Key==Key.Escape) { e.Handled=true; Close(); return; }
            int n=Panel.Items.Count;
            int pos=Panel.Items.IndexOf(Keyboard.FocusedElement);
            int next;
            switch (e.Key)
            {
                case Key.Down: next=pos<0 ? 0 : pos+Columns; break;
                case Key.Up: next=pos<0 ? n-1 : pos+n-Columns; break;
                case Key.Right: next=pos<0 ? 0 : pos+1; break;
                case Key.Left: next=pos<0 ? n-1 : pos+n-1; break;
                case Key.Home: next=0; break;
                case Key.End: next=n-1; break;
                case Key.Tab:
                    if (pos<0) { next=lastTile; break; }
                    lastTile=pos;
                    e.Handled=true;
                    ((Button)Panel.Template.FindName("Settings",Panel)).Focus();
                    return;
                default: return;
            }
            e.Handled=true;
            var tile=(MenuItem)Panel.Items[next%n];
            tile.Focus();
            tile.BringIntoView();
        }

        void Highlight(int index)
        {
            if (index==active) return;
            preview.Stop();
            elapsed.Reset();
            if (active>=0)
            {
                icons[active].Source=stills[(int)PetMoves.Actions[active]];
                icons[active].RenderTransform=Transform.Identity;
            }
            active=index;
            if (active<0 || !Motion.Active) return;
            // Skip decoding animations when the pointer only crosses a tile.
            preview.Start();
        }

        void DrawPreview()
        {
            if (active<0 || !Motion.Active) { Highlight(-1); return; }
            if (!elapsed.IsRunning) elapsed.Start();
            PetMoves.Preview(icons[active],PetMoves.Actions[active],elapsed.Elapsed.TotalSeconds,true);
        }

        // WPF evaluates both sides on the monitor containing the pet.
        internal static CustomPopupPlacement[] Place(Size box,Size target,Point offset) =>
            new[]{
                new CustomPopupPlacement(new Point(target.Width,target.Height-box.Height),PopupPrimaryAxis.Vertical),
                new CustomPopupPlacement(new Point(-box.Width,target.Height-box.Height),PopupPrimaryAxis.Vertical),
                new CustomPopupPlacement(new Point((target.Width-box.Width)/2,-box.Height),PopupPrimaryAxis.Horizontal)
            };

        internal void Open(Image actor)
        {
            // Use the pet's monitor rather than the primary display at mixed DPIs.
            if (PresentationSource.FromVisual(actor) is System.Windows.Interop.HwndSource source)
            {
                var area=System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
                var dpi=source.CompositionTarget.TransformToDevice;
                Panel.MaxHeight=area.Height/dpi.M22;
                Panel.MaxWidth=area.Width/dpi.M11;
            }
            lastTile=0;
            Panel.PlacementTarget=actor;
            Panel.IsOpen=true;
        }

        void Resume()
        {
            Highlight(-1);
            pause(false);
        }

        internal void Close()
        {
            Panel.IsOpen=false;
            // WPF delays Closed until the native popup has finished fading.
            // A selected action needs its clock back on the very next frame.
            Resume();
        }
    }
}
