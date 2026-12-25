using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TOKENER
{
    internal sealed partial class Meter
    {
        enum View { Details, Preferences, AnalysisPage, CardsPage, BudgetPage, InboxPage, SyncPage, ShieldPage }

        readonly Stack<Tuple<View,IInputElement>> navigation=new Stack<Tuple<View,IInputElement>>();
        View page;
        bool dialogOpen;
        bool settings => page==View.Preferences;
        bool analyzing => page==View.AnalysisPage;
        bool viewingCards => page==View.CardsPage;
        bool readingStats => page==View.Details || analyzing || page==View.BudgetPage;

        readonly DispatcherTimer confirmationTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(1900) };

        void SetupConfirmation()
        {
            confirmationTimer.Tick+=(s,e)=>DismissConfirmation();
            panel.IsVisibleChanged+=(s,e)=>{ if (!panel.IsVisible) DismissConfirmation(); };
            panel.PreviewMouseDown+=(s,e)=>DismissConfirmation();
            panel.PreviewMouseWheel+=(s,e)=>DismissConfirmation();
        }

        void ShowTitle(bool show)
        {
            var title=P<TextBlock>(page+"Title");
            if (title!=null) title.Opacity=show ? 1 : 0;
            if (page==View.Details)
            {
                var plan=P<Border>("PlanBox");
                plan.Opacity=show ? 1 : 0;
                plan.IsHitTestVisible=show;
            }
        }

        void Confirm(string message)
        {
            if (prefs.Presenting || !panel.IsVisible || panelMotion.Closing) return;
            var box=P<Border>("Confirmation");
            confirmationTimer.Stop();
            ShowTitle(false);
            box.HorizontalAlignment=page==View.Details ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            box.ShowPart(true);
            var label=P<TextBlock>("ConfirmationText");
            label.Text=message;
            Visuals.Announce(label);
            Motion.Enter(box,0,-3,140);
            confirmationTimer.Start();
        }

        void DismissConfirmation()
        {
            if (!confirmationTimer.IsEnabled) return;
            confirmationTimer.Stop();
            ShowTitle(true);
            P<Border>("Confirmation").ShowPart(false);
            P<TextBlock>("ConfirmationText").Text="";
        }

        void PanelKey(object sender,KeyEventArgs e)
        {
            DismissConfirmation();
            if (dialogOpen) return;
            if (e.Key==Key.Escape)
            {
                if (!TokenChart.Select(e.OriginalSource as Canvas,Key.Escape)) ClosePanel();
            }
            else if (e.Key==Key.F5 && !prefs.Presenting) Refresh();
            else if (e.Key==Key.Back && !(e.OriginalSource is TextBox)) Back();
            else if (e.Key==Key.P && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
            {
                if (!e.IsRepeat) SetPresentation(!prefs.Presenting);
            }
            else if (e.Key==Key.E && Keyboard.Modifiers==ModifierKeys.Control && analyzing)
            {
                if (!e.IsRepeat) ExportReport();
            }
            else return;
            e.Handled=true;
        }

        void ChangePage(bool preferences)
        {
            navigation.Clear();
            Navigate(preferences ? View.Preferences : View.Details,true);
        }

        void EnterPage(View target)
        {
            if (dialogOpen || prefs.Presenting || page==target) return;
            navigation.Push(Tuple.Create(page,Keyboard.FocusedElement));
            Navigate(target,false);
        }

        void Back()
        {
            if (prefs.Presenting) return;
            if (navigation.Count==0) { ChangePage(false); return; }
            var prior=navigation.Pop();
            Navigate(prior.Item1,true,prior.Item2);
        }

        void Navigate(View target,bool back,IInputElement restore=null)
        {
            DismissConfirmation();
            if (prefs.Presenting) target=View.ShieldPage;
            if (target==View.AnalysisPage && !CanShowStats) target=View.Details;
            bool transition=panel.IsVisible && !panelMotion.Closing && target!=page;
            if (page==View.InboxPage && target!=page) inbox.DiscardUndo();
            P<FrameworkElement>(page.ToString()).ShowPart(false);
            page=target;
            var root=P<FrameworkElement>(target.ToString());
            root.ShowPart(true);
            if (!analyzing) report=null;
            if (transition) Motion.Enter(root,back ? -12 : 12,0);
            string focus=null;
            switch (target)
            {
                case View.Preferences:
                    var check=P<CheckBox>("AutoStart");
                    try { check.IsChecked=Preferences.StartOnLogin; check.IsEnabled=true; }
                    catch (Exception) { check.IsEnabled=false; }
                    focus="Back";
                    break;
                case View.CardsPage:
                    Motion.Top(P<ScrollViewer>("CardScroll"));
                    focus="CardsBack";
                    break;
                case View.AnalysisPage:
                    if (!back) Motion.Top(P<ScrollViewer>("DayScroll"));
                    DrawAnalysis();
                    focus="AnalysisBack";
                    break;
                case View.InboxPage:
                    Motion.Top(P<ScrollViewer>("InboxScroll"));
                    inbox.MarkRead();
                    DrawInbox();
                    focus="InboxBack";
                    break;
                case View.BudgetPage:
                    Motion.Top(P<ScrollViewer>("BudgetScroll"));
                    LoadGoals();
                    focus="BudgetBack";
                    break;
                case View.SyncPage:
                    Motion.Top(P<ScrollViewer>("SyncScroll"));
                    P<TextBlock>("SupportFeedback").ShowPart(false);
                    focus="SyncBack";
                    break;
                case View.ShieldPage: focus="ShieldClose"; break;
                default: focus="Settings"; break;
            }
            Render();
            if (panel.IsVisible)
            {
                if (readingStats) FetchWeek();
                panel.UpdateLayout();
                placement.PlacePanel(panel);
                if (analyzing) Motion.Reveal(P<Canvas>("AnalysisPlot"));
                if (transition && panel.IsActive)
                {
                    panel.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                        if (target!=page || !panel.IsActive) return;
                        if (restore is UIElement prior && prior.IsVisible && prior.IsEnabled && prior.Focus()) return;
                        P<Button>(focus).Focus();
                    }));
                }
            }
        }
    }
}
