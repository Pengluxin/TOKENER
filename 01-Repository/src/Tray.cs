using System;
using System.Drawing;
using System.Reflection;
using Forms=System.Windows.Forms;

namespace TOKENER
{
    internal sealed class Tray : IDisposable
    {
        readonly Forms.NotifyIcon icon;
        readonly Icon mark;
        internal readonly Forms.ContextMenuStrip Menu;
        readonly Forms.ToolStripItem toggle, shield, pause, preferences, overview, refreshItem, exitItem;
        bool badgeVisible=true, showingPresentation, muted, english;
        sealed class Renderer : Forms.ToolStripProfessionalRenderer
        {
            public Renderer() { RoundedEdges=false; }
            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
            {
                if (e.Item.Selected)
                    using(var brush=new SolidBrush(e.ToolStrip.ForeColor))
                        e.Graphics.FillRectangle(brush,3,1,e.Item.Width-6,e.Item.Height-2);
            }
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor=e.Item.Selected ? e.ToolStrip.BackColor : e.ToolStrip.ForeColor;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
            {
                e.Graphics.DrawRectangle(Pens.Gray,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            }
        }

        public Tray(Action details, Action refresh, Action settings, Action changeBadge, Action present, Action mute, Action exit)
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("TOKENER.ico"))
                mark=new Icon(stream,Forms.SystemInformation.SmallIconSize);
            Menu=new Forms.ContextMenuStrip {
                ShowImageMargin=false, ShowCheckMargin=false, Renderer=new Renderer(),
                Padding=new Forms.Padding(1,5,1,5)
            };
            Forms.ToolStripItem Item(Action action)
            {
                var item=Menu.Items.Add(string.Empty);
                item.Padding=new Forms.Padding(12,6,12,6);
                item.Click+=(s,e)=>action();
                return item;
            }
            overview=Item(details);
            refreshItem=Item(refresh);
            preferences=Item(settings);
            toggle=Item(changeBadge);
            shield=Item(present);
            pause=Item(mute);
            exitItem=Item(exit);
            icon=new Forms.NotifyIcon { Icon=mark, Text="TOKENER", ContextMenuStrip=Menu };
            RefreshLabels();
            icon.MouseClick+=(s,e)=>{ if(e.Button==Forms.MouseButtons.Left) details(); };
        }

        public void Show() { icon.Visible=true; }

        public void Update(bool visible,string hint)
        {
            if (badgeVisible!=visible || english!=Ui.En)
            {
                badgeVisible=visible;
                RefreshLabels();
            }
            string tip=hint==null ? "TOKENER" : "TOKENER · "+hint;
            if(tip.Length>63) tip=tip.Substring(0,62)+"…";
            if(icon.Text!=tip) icon.Text=tip;
            var surface=Visuals.Brush("Surface").Color;
            var text=Visuals.Brush("Text").Color;
            Menu.BackColor=Color.FromArgb(surface.R,surface.G,surface.B);
            Menu.ForeColor=Color.FromArgb(text.R,text.G,text.B);
        }

        internal void SetModes(bool presenting,bool paused)
        {
            if (showingPresentation==presenting && muted==paused && english==Ui.En) return;
            showingPresentation=presenting;
            muted=paused;
            RefreshLabels();
        }

        void RefreshLabels()
        {
            // A language change can arrive through either Update or SetModes.
            if (english!=Ui.En) icon.Text="TOKENER";
            english=Ui.En;
            overview.Text=showingPresentation ? Ui.T("TOKENER · 演示模式","TOKENER · Presentation mode") : Ui.T("打开 TOKENER","Open TOKENER");
            refreshItem.Text=Ui.T("刷新额度","Refresh quota");
            preferences.Text=Ui.T("设置","Settings");
            toggle.Text=badgeVisible ? Ui.T("隐藏任务栏读数","Hide taskbar meter") : Ui.T("显示任务栏读数","Show taskbar meter");
            shield.Text=showingPresentation ? Ui.T("退出演示模式","Exit presentation mode") : Ui.T("开启演示模式","Start presentation mode");
            pause.Text=muted ? Ui.T("取消临时静音","Resume notifications") : Ui.T("静音 1 小时","Mute for 1 hour");
            exitItem.Text=Ui.T("退出 TOKENER","Exit TOKENER");
            toggle.Enabled=preferences.Enabled=pause.Enabled=!showingPresentation;
        }

        public void Dispose()
        {
            icon.Visible=false;
            icon.Dispose();
            Menu.Dispose();
            mark.Dispose();
        }
    }
}
