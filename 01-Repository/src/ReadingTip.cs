using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace TOKENER
{
    // The badge keeps its text summary for UI Automation and the tray.
    // Only the open tooltip needs a ticking clock.
    internal sealed class ReadingTip
    {
        internal readonly ToolTip Popup=Visuals.Load<ToolTip>("ReadingTip.xaml");
        internal sealed class Period : INotifyPropertyChanged
        {
            readonly DateTime? reset;
            readonly bool showTime,showCountdown;
            public string Label { get; }
            public string Value { get; }
            public string Warning { get; }
            public Brush Secondary => Visuals.Brush("Muted");
            public Brush Ink { get; }
            public Brush Color { get; }
            public string Detail { get; private set; }
            public string Countdown { get; private set; }
            public Visibility DetailVisible => string.IsNullOrEmpty(Detail) && string.IsNullOrEmpty(Countdown)
                ? Visibility.Collapsed : Visibility.Visible;
            public event PropertyChangedEventHandler PropertyChanged;

            internal Period(QuotaWindow window,int index,Preferences prefs,bool inner,bool month=false)
            {
                Warning=QuotaRow.Warning(window);
                bool low=Warning.Length>0;
                Label=month ? (prefs.MonthlyGoal>0 ? Ui.T("本月预算","Monthly budget") : Ui.T("本月估算","Monthly estimate")) : QuotaRow.Duration(window,index,false);
                Value=QuotaRow.Percent(window,false);
                Color=Visuals.Brush(window==null ? "Muted" : (inner ? "Long" : "Short")+(low ? "Low" : ""));
                Ink=Visuals.Brush(low ? (inner ? "WeeklyDanger" : "Danger") : "Text");
                if (month)
                {
                    Detail=window==null ? Ui.T("等待用量数据","Waiting for usage data") : (prefs.MonthlyGoal>0 ? Ui.T("个人设定","Personal budget") : Ui.T("按近期用量估算","Based on recent usage"))+Ui.T(" · 非官方额度"," · unofficial");
                    return;
                }
                reset=window.ResetUtc;
                showTime=prefs.Shows("Time");
                showCountdown=prefs.Shows("Countdown");
                if (QuotaRow.Expired(window)) Detail=Ui.T("恢复时间已到，正在核对","Checking new quota…");
                else if (showTime) Detail=reset.HasValue ? QuotaRow.ResetText(reset.Value,!showCountdown) : Ui.T("未提供恢复时间","Reset time unavailable");
                Tick();
            }

            internal void Tick()
            {
                if (!showCountdown || !reset.HasValue) return;
                string text=QuotaRow.Relative(reset.Value-DateTime.UtcNow);
                if (Countdown==text) return;
                Countdown=text;
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Countdown)));
            }
        }

        public List<Period> Rows { get; private set; } = new List<Period>(2);
        // A closed popup isn't in the visual tree when the application's theme changes.
        public Brush Surface => Visuals.Brush("Surface");
        public Brush TextInk => Visuals.Brush("Text");
        public Brush Edge => Visuals.Brush("Stroke");
        public Brush Divider => Visuals.Brush("Hairline");
        public Brush Secondary => Visuals.Brush("Muted");
        public string Plan { get; private set; }
        public string Note { get; private set; }
        public Visibility NoteVisible => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;

        internal ReadingTip()
        {
            Popup.Opened+=(s,e)=>{
                Tick();
                if (Popup.Template.FindName("Body",Popup) is FrameworkElement body) Motion.Enter(body,0,3,110);
            };
        }

        internal void Tick()
        {
            if (Popup.IsOpen) foreach (var row in Rows) row.Tick();
        }

        internal void Clear()
        {
            Popup.IsOpen=false;
            Popup.DataContext=null;
            Popup.Content=null;
            AutomationProperties.SetName(Popup,"");
            Rows.Clear();
            Plan=Note=null;
        }

        internal void Update(Preferences prefs,string plan,string summary,string note,
            QuotaWindow first,QuotaWindow second,bool monthly,QuotaWindow estimate)
        {
            Popup.DataContext=null;
            Rows=new List<Period>(2);
            bool pair=first!=null && second!=null;
            if (first!=null) Rows.Add(new Period(first,1,prefs,QuotaRow.UsesInner(first,1,pair,monthly)));
            if (second!=null) Rows.Add(new Period(second,2,prefs,QuotaRow.UsesInner(second,2,pair,monthly)));
            if (monthly) Rows.Add(new Period(estimate,2,prefs,true,true));
            Plan=prefs.Shows("Plan") ? plan : "";
            Note=note.Trim();
            Popup.Content=summary;
            AutomationProperties.SetName(Popup,summary);
            Popup.DataContext=this;
        }
    }
}
