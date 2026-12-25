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
        readonly Forms.ToolStripItem toggle, shield, pause, preferences, overview;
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
            Forms.ToolStripItem Item(string title,Action action)
            {
                var item=Menu.Items.Add(title);
                item.Padding=new Forms.Padding(12,6,12,6);
                item.Click+=(s,e)=>action();
                return item;
            }
            overview=Item("打开 TOKENER",details);
            Item("刷新额度",refresh);
            preferences=Item("设置",settings);
            toggle=Item("隐藏任务栏读数",changeBadge);
            shield=Item("开启演示模式",present);
            pause=Item("静音 1 小时",mute);
            Item("退出 TOKENER",exit);
            icon=new Forms.NotifyIcon { Icon=mark, Text="TOKENER", ContextMenuStrip=Menu };
            icon.MouseClick+=(s,e)=>{ if(e.Button==Forms.MouseButtons.Left) details(); };
        }

        public void Show() { icon.Visible=true; }

        public void Update(bool visible,string hint)
        {
            string title=visible ? "隐藏任务栏读数" : "显示任务栏读数";
            if(toggle.Text!=title) toggle.Text=title;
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
            shield.Text=presenting ? "退出演示模式" : "开启演示模式";
            pause.Text=paused ? "取消临时静音" : "静音 1 小时";
            toggle.Enabled=preferences.Enabled=pause.Enabled=!presenting;
            overview.Text=presenting ? "TOKENER · 演示模式" : "打开 TOKENER";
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
