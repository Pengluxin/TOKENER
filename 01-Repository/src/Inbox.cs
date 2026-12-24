using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TOKENER
{
    internal sealed class AlertInbox
    {
        internal sealed class Entry
        {
            internal DateTime Utc;
            internal string Message;
            internal bool Silent;
        }

        internal readonly List<Entry> Items = new List<Entry>();
        internal int Unread { get; private set; }
        internal DateTime Until { get; private set; }
        internal bool Paused(DateTime now) => Until>now;
        internal void Pause(DateTime now,int minutes) => Until=minutes>0 ? now.AddMinutes(minutes) : DateTime.MinValue;
        internal void Add(string message,DateTime now,bool silent)
        {
            Items.Insert(0,new Entry{ Utc=now, Message=message, Silent=silent });
            if (Items.Count>30) Items.RemoveAt(30);
            Unread=Math.Min(Items.Count,Unread+1);
        }
        internal void MarkRead() => Unread=0;
        Entry[] cleared;
        DateTime undoUntil;
        internal bool PendingUndo => cleared!=null;

        internal void Clear()
        {
            Items.Clear();
            MarkRead();
            DiscardUndo();
        }

        internal void ClearForUndo(DateTime now)
        {
            if (Items.Count==0) return;
            cleared=Items.ToArray();
            undoUntil=now.AddSeconds(8);
            Items.Clear();
            MarkRead();
        }

        internal void DiscardUndo() => cleared=null;

        internal bool ExpireUndo(DateTime now)
        {
            if (!PendingUndo || now<undoUntil) return false;
            DiscardUndo();
            return true;
        }

        internal void Undo(DateTime now)
        {
            if (ExpireUndo(now) || !PendingUndo) return;
            // Newer alerts stay at the front and always take priority within the limit.
            int count=Math.Min(30-Items.Count,cleared.Length);
            for (int i=0;i<count;i++) Items.Add(cleared[i]);
            DiscardUndo();
        }
    }

    internal sealed partial class Meter
    {
        readonly AlertInbox inbox=new AlertInbox();
        DateTime nextInboxTick;
        bool wasPaused;

        void SetupInbox()
        {
            P<Button>("OpenInbox").Click+=(s,e)=>EnterPage(View.InboxPage);
            P<Button>("InboxFromSettings").Click+=(s,e)=>EnterPage(View.InboxPage);
            P<Button>("InboxBack").Click+=(s,e)=>Back();
            P<Button>("ClearInbox").Click+=(s,e)=>{
                if (inbox.PendingUndo) inbox.Undo(DateTime.UtcNow);
                else inbox.ClearForUndo(DateTime.UtcNow);
                Motion.Top(P<ScrollViewer>("InboxScroll"));
                DrawInbox();
                if (inbox.Items.Count>0) Motion.Enter(P<StackPanel>("InboxItems"),0,4);
            };
            panel.IsVisibleChanged+=(s,e)=>{ if (!panel.IsVisible) inbox.DiscardUndo(); };
            foreach (int minutes in new[]{30,60,240})
                P<Button>("Mute"+minutes).Click+=(s,e)=>PauseAlerts(minutes);
            P<Button>("Unmute").Click+=(s,e)=>PauseAlerts(0);
            P<Button>("Present").Click+=(s,e)=>SetPresentation(true);
            P<Button>("Reveal").Click+=(s,e)=>SetPresentation(false);
            P<Button>("ShieldClose").Click+=(s,e)=>ClosePanel();
        }

        void PauseAlerts(int minutes)
        {
            inbox.Pause(DateTime.UtcNow,minutes);
            if (minutes>0) alertMotion.Hide(popup);
            UpdateMuteState(DateTime.UtcNow);
        }

        void UpdateMuteState(DateTime utc)
        {
            bool paused=inbox.Paused(utc);
            if (paused!=wasPaused)
            {
                wasPaused=paused;
                tray?.SetModes(prefs.Presenting,paused);
                UpdateInboxButton();
            }
            if (page!=View.InboxPage) return;
            var local=utc.ToLocalTime();
            bool quiet=prefs.Alerts.Muted(local,placement.Fullscreen);
            var until=inbox.Until.ToLocalTime();
            P<TextBlock>("MuteTitle").Text=paused ? "静音至 "+until.ToString(until.Date==local.Date ? "HH:mm" : "明天 HH:mm") :
                quiet ? "勿扰时段内" : "临时静音";
            P<TextBlock>("MuteHint").Text=paused ? "还剩 "+Math.Ceiling((inbox.Until-utc).TotalMinutes)+" 分钟，提醒会保留在这里。" :
                quiet ? "当前勿扰规则仍生效，提醒会保留在这里。" : "选择时长暂停横幅，不影响额度同步。";
            P<Button>("Unmute").IsEnabled=paused;
        }

        void UpdateInboxButton()
        {
            bool paused=inbox.Paused(DateTime.UtcNow);
            P<System.Windows.Shapes.Path>("BellMute").ShowPart(paused);
            var count=P<TextBlock>("Unread");
            count.Text=inbox.Unread>9 ? "9+" : inbox.Unread.ToString();
            P<Border>("UnreadBadge").ShowPart(inbox.Unread>0);
            var button=P<Button>("OpenInbox");
            button.ShowPart(prefs.Shows("Inbox"));
            string title="提醒中心"+(inbox.Unread>0 ? "，"+inbox.Unread+" 条未读" : "")+(paused ? "，已静音" : "");
            AutomationProperties.SetName(button,title);
            button.ToolTip=title;
        }

        void DrawInbox()
        {
            if (page==View.InboxPage && panel.IsVisible && !panelMotion.Closing) inbox.MarkRead();
            UpdateInboxButton();
            if (page!=View.InboxPage) return;
            UpdateMuteState(DateTime.UtcNow);
            var action=P<Button>("ClearInbox");
            action.IsEnabled=inbox.PendingUndo || inbox.Items.Count>0;
            action.Content=inbox.PendingUndo ? "撤销清空" : "清空";
            action.ToolTip=inbox.PendingUndo ? "恢复刚清空的提醒" : "清空当前提醒，8 秒内可以撤销";
            var empty=P<TextBlock>("InboxEmpty");
            empty.ShowPart(inbox.Items.Count==0);
            empty.Text=inbox.PendingUndo ? "提醒已清空，8 秒内可撤销。" : "暂无提醒。额度、预算和重置卡提醒会显示在这里。";
            var items=P<StackPanel>("InboxItems");
            items.Children.Clear();
            foreach (var message in inbox.Items)
            {
                var time=message.Utc.ToLocalTime();
                var row=new StackPanel{Margin=new Thickness(0,9,0,10)};
                row.Children.Add(new TextBlock { FontSize=12, Foreground=Visuals.Brush("Muted"),
                    Text=time.ToString(time.Date==DateTime.Today ? "今天 HH:mm" : "M 月 d 日 HH:mm")+
                        (message.Silent ? "   ·   已静音" : "") });
                row.Children.Add(new TextBlock { Text=message.Message,FontSize=13,TextWrapping=TextWrapping.Wrap,
                    LineHeight=20, Margin=new Thickness(0,4,0,0) });
                items.Children.Add(new Border { Child=row,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Visuals.Brush("Hairline") });
            }
        }

        bool Muted(DateTime utc) => prefs.Presenting || inbox.Paused(utc) ||
            prefs.Alerts.Muted(utc.ToLocalTime(),placement.Fullscreen);

        void Notify(List<string> lines)
        {
            if (lines.Count==0) return;
            DateTime now=DateTime.UtcNow;
            bool silent=Muted(now);
            foreach (var message in lines) inbox.Add(message,now,silent);
            if (!prefs.Presenting) DrawInbox();
            if (!silent) ShowAlert(string.Join(Environment.NewLine,lines),false);
        }

        void SetPresentation(bool enabled)
        {
            if (dialogOpen || enabled==prefs.Presenting) return;
            prefs.Presenting=enabled;
            if (enabled)
            {
                // Do not fade a sensitive window out while a screen is being shared.
                popup.Hide();
                popup.Find<TextBlock>("AlertMessage").Text="";
                badge.Hide();
                surface.ToolTip=null;
                AutomationProperties.SetName(surface,"TOKENER 演示模式");
                P<StackPanel>("InboxItems").Children.Clear();
            }
            ChangePage(false);
            if (!enabled) { DrawWeek(); DrawInbox(); }
            placement.Update();
            try { prefs.Save(); }
            catch (Exception) { MessageBox.Show("无法保存演示模式设置，更改仅本次有效。","TOKENER"); }
        }

        void UpdateTray(string summary=null)
        {
            placement.ShowBadge=!prefs.Presenting && prefs.Shows("Badge");
            tray?.Update(prefs.Shows("Badge"),prefs.Presenting ? null : summary);
            tray?.SetModes(prefs.Presenting,inbox.Paused(DateTime.UtcNow));
        }
    }
}
