using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        DesktopPet pet;
        readonly PetRings petRings=new PetRings();
        bool petStarted,petSample;
        readonly DispatcherTimer petDemo=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(90) };
        int demoIndex;
        readonly Stopwatch demoClock=new Stopwatch();

        void SetupPet()
        {
            void Bind(string name,bool value,Action<bool> update)
            {
                var check=P<CheckBox>(name);
                check.IsChecked=value;
                check.Click+=(s,e)=>{
                    update(check.IsChecked==true);
                    if (name!="PetRoam") ResetPetReading();
                    PetControls();
                    SaveOptions();
                };
            }
            Bind("EnablePet",prefs.PetEnabled,v=>prefs.PetEnabled=v);
            Bind("PetRoam",prefs.PetRoam,v=>prefs.PetRoam=v);
            Bind("PetOuter",prefs.PetOuter,v=>prefs.PetOuter=v);
            Bind("PetInner",prefs.PetInner,v=>prefs.PetInner=v);
            SetupOptions("PetSize",prefs.PetSize,v=>prefs.PetSize=v);
            PetControls();
            void Browse(int delta)
            {
                int count=PetMoves.Actions.Length;
                demoIndex=(demoIndex+delta+count)%count;
                ShowPetPreview();
                Motion.Enter(P<Grid>("PreviewStage"),delta*5,0,135);
                Visuals.Announce(P<TextBlock>("PetCaption"));
            }
            P<Button>("PreviousPet").Click+=(s,e)=>Browse(-1);
            P<Button>("CyclePet").Click+=(s,e)=>Browse(1);
            P<Button>("PlayPet").Click+=(s,e)=>{
                var action=PetMoves.Actions[demoIndex];
                if (pet?.CanPlay!=true) return;
                ShowPetPreview();
                pet.Play(action);
                if (action==PetAction.Point) ClosePanel();
            };
            foreach (var name in new[]{"PreviousPet","CyclePet","PlayPet"})
                P<Button>(name).PreviewKeyDown+=(s,e)=>{
                    if (Keyboard.Modifiers!=ModifierKeys.None || (e.Key!=Key.Left && e.Key!=Key.Right)) return;
                    Browse(e.Key==Key.Right ? 1 : -1);
                    e.Handled=true;
                };
            P<Button>("TryPet").Click+=(s,e)=>{
                if (!prefs.PetEnabled || prefs.Presenting) return;
                petSample=true;
                ClosePanel();
            };
            petDemo.Tick+=(s,e)=>DrawPetPreview();
            P<StackPanel>("PetOptions").IsVisibleChanged+=(s,e)=>{
                if ((bool)e.NewValue) ShowPetPreview();
                else
                {
                    petDemo.Stop();
                    demoClock.Stop();
                    P<Image>("PetPreview").Source=null;
                    if (pet==null) PetArt.ClearCache();
                }
            };
        }

        void PetControls()
        {
            P<StackPanel>("PetControls").ShowPart(prefs.PetEnabled);
            P<Grid>("PetActions").ShowPart(prefs.PetEnabled);
            UpdatePlayButton();
        }

        void UpdatePlayButton()
        {
            var play=P<Button>("PlayPet");
            string name=PetMoves.Names[demoIndex];
            bool ready=pet?.CanPlay==true;
            play.IsEnabled=ready;
            play.ToolTip=ready ? Ui.T("让桌宠表演「"+name+"」","Play “"+name+"” on your desktop") :
                Ui.T("桌宠暂时无法表演，请稍后再试","Your pet is busy. Try again in a moment.");
            AutomationProperties.SetName(play,Ui.T("桌面表演，","Play on desktop, ")+name);
        }

        void ShowPetPreview()
        {
            UpdatePlayButton();
            P<TextBlock>("PetCaption").Text=PetMoves.Names[demoIndex]+"  ·  "+(demoIndex+1)+" / "+PetMoves.Names.Length;
            if (!P<StackPanel>("PetOptions").IsVisible) return;
            demoClock.Restart();
            DrawPetPreview();
            if (Motion.Active) petDemo.Start();
            else petDemo.Stop();
        }

        void DrawPetPreview()
        {
            PetMoves.Preview(P<Image>("PetPreview"),PetMoves.Actions[demoIndex],
                demoClock.Elapsed.TotalSeconds,Motion.Active);
        }

        void ObservePet(QuotaWindow outer,QuotaWindow inner,bool monthly)
        {
            string Label(QuotaWindow window,int i) => window==null ? "" : "  ·  "+QuotaRow.Duration(window,i,false);
            P<CheckBox>("PetOuter").Content=Ui.T("外环","Outer ring")+Label(outer,1);
            string month=prefs.MonthlyGoal>0 ? Ui.T("本月预算","Monthly budget") : Ui.T("本月估算","Monthly estimate");
            P<CheckBox>("PetInner").Content=Ui.T("内环","Inner ring")+(monthly ? "  ·  "+month : Label(inner,2));
            if (!petStarted) return;
            var now=DateTime.UtcNow;
            petRings.Observe(data,outer,inner,monthly,prefs,now,Muted(now));
            if (data==null || data.NeedsLogin || data.Error!=null) pet?.Cancel();
        }

        void ResetPetReading()
        {
            petRings.Clear();
            petSample=false;
            pet?.Cancel();
        }

        void StopPet()
        {
            petStarted=false;
            petDemo.Stop();
            pet?.Dispose();
            pet=null;
        }

        void SyncPet()
        {
            if (!petStarted) return;
            if (!prefs.PetEnabled || prefs.Presenting)
            {
                pet?.Dispose();
                pet=null;
                return;
            }
            if (pet==null) pet=new DesktopPet(prefs,()=>{
                P<RadioButton>("TabPet").IsChecked=true;
                Open(true);
            });
            var now=DateTime.UtcNow;
            bool muted=Muted(now);
            bool hidden=dialogOpen || placement.Fullscreen && prefs.Alerts.Fullscreen;
            bool occupied=panel.IsVisible || popup.IsVisible;
            Point? target=null;
            if (badge.IsVisible && prefs.Shows("Badge"))
            {
                FrameworkElement ring=B<Viewbox>("RingBox");
                var anchor=ring.IsVisible ? ring : surface;
                target=anchor.PointToScreen(new Point(anchor.ActualWidth/2,anchor.ActualHeight/2));
            }
            if (!petRings.StillCurrent(pet.Report,now)) pet.Cancel();
            pet.AvoidWindows(panel,popup);
            pet.Sync(hidden,muted,target);
            if (P<StackPanel>("PetOptions").IsVisible &&
                P<Button>("PlayPet").IsEnabled!=pet.CanPlay) UpdatePlayButton();
            if (muted) petRings.Take(now);
            if (hidden || occupied || !pet.Available) return;
            if (petSample)
            {
                pet.Remind(target.HasValue
                    ? Ui.T("演示 · 额度下降时，我会指这里。","Demo · I'll point here when your quota drops.")
                    : Ui.T("演示 · 读数隐藏时，我在这里提醒你。","Demo · With the meter hidden, I'll alert you here."),true);
                petSample=false;
            }
            else if (!muted && !pet.Reporting && !pet.Performing)
            {
                var lines=petRings.TakeLines(now);
                if (lines!=null) pet.Remind(PetLine.Format(lines),false,lines);
            }
        }
    }
}
