using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace TOKENER
{
    internal static class Privacy
    {
        internal const int Revision = 2;

        internal static Window Create(Preferences prefs)
        {
            bool review = prefs.Consent == Revision;
            var dialog = Visuals.Load<Window>("Privacy.xaml");
            dialog.MaxHeight = SystemParameters.WorkArea.Height;
            dialog.MaxWidth = SystemParameters.WorkArea.Width;
            dialog.MinWidth = Math.Min(405,dialog.MaxWidth);
            dialog.MinHeight = Math.Min(360,dialog.MaxHeight);
            var body = dialog.Find<StackPanel>("PolicyBody");
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("PRIVACY.md")))
            {
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    if (line.Length==0 || line.StartsWith("# ")) continue;
                    bool heading=line.StartsWith("## ");
                    body.Children.Add(new TextBlock {
                        Text=heading ? line.Substring(3) : line,
                        FontSize=heading ? 15 : 13,
                        FontWeight=heading ? FontWeights.SemiBold : FontWeights.Normal,
                        TextWrapping=TextWrapping.Wrap, LineHeight=22,
                        Margin=new Thickness(0,heading ? 8 : 0,0,7)
                    });
                }
            }
            var sessions=dialog.Find<CheckBox>("Sessions");
            sessions.IsChecked=review && prefs.LocalUsage;
            var accept=dialog.Find<Button>("Accept");
            var reject=dialog.Find<Button>("Reject");
            if (review)
            {
                accept.Content="保存并返回";
                reject.Content="撤回同意并退出";
            }
            void Finish(bool agree)
            {
                if (review || agree)
                {
                    int old=prefs.Consent;
                    bool previous=prefs.LocalUsage;
                    prefs.Consent=agree ? Revision : 0;
                    prefs.LocalUsage=agree && sessions.IsChecked==true;
                    try { prefs.Save(); }
                    catch (Exception)
                    {
                        prefs.Consent=old;
                        prefs.LocalUsage=previous;
                        MessageBox.Show(dialog,"无法保存隐私选择，请检查本地设置目录的写入权限。","TOKENER");
                        return;
                    }
                }
                dialog.DialogResult=agree;
            }
            accept.Click+=(s,e)=>Finish(true);
            reject.Click+=(s,e)=>Finish(false);
            Motion.Wire(dialog);
            return dialog;
        }
    }
}
