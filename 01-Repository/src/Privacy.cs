using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;

namespace TOKENER
{
    internal static class Privacy
    {
        internal const int Revision = 4;

        internal static Window Create(Preferences prefs)
        {
            bool review = prefs.Consent == Revision;
            bool originalLanguage = Ui.En;
            var dialog = Visuals.Load<Window>("Privacy.xaml");
            dialog.MaxHeight = SystemParameters.WorkArea.Height;
            dialog.MaxWidth = SystemParameters.WorkArea.Width;
            dialog.MinWidth = Math.Min(405,dialog.MaxWidth);
            dialog.MinHeight = Math.Min(360,dialog.MaxHeight);
            void LoadDocument(string name, string file)
            {
                var body = dialog.Find<StackPanel>(name);
                body.Children.Clear();
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(file)))
                {
                    string line;
                    while ((line=reader.ReadLine())!=null)
                    {
                        if (line.Length==0 || line.StartsWith("# ")) continue;
                        bool heading=line.StartsWith("## ");
                        body.Children.Add(new TextBlock {
                            Text=heading ? line.Substring(3) : line,
                            FontSize=heading ? 15 : Ui.En ? 14 : 13,
                            FontWeight=heading ? FontWeights.SemiBold : FontWeights.Normal,
                            TextWrapping=TextWrapping.Wrap, LineHeight=22,
                            Margin=new Thickness(0,heading ? 8 : 0,0,7)
                        });
                    }
                }
            }
            var sessions=dialog.Find<CheckBox>("Sessions");
            sessions.IsChecked=review && prefs.LocalUsage;
            var accept=dialog.Find<Button>("Accept");
            var reject=dialog.Find<Button>("Reject");
            var back=dialog.Find<Button>("BackTerms");
            var scroll=dialog.Find<ScrollViewer>("DocumentScroll");
            var language=dialog.Find<Button>("LanguageSwitch");
            var titleBlock=dialog.Find<TextBlock>("DocumentTitle");
            language.ShowPart(!review);
            bool readingTerms=true;
            void ShowPage(bool terms)
            {
                readingTerms=terms;
                var title=terms ? Ui.T("用户使用服务条款","Terms of Use") : Ui.T("用户隐私协议","Privacy Policy");
                titleBlock.Text=title;
                AutomationProperties.SetName(scroll,title+Ui.T("正文"," document"));
                dialog.Find<StackPanel>("TermsBody").Visibility=terms ? Visibility.Visible : Visibility.Collapsed;
                dialog.Find<StackPanel>("PolicyBody").Visibility=terms ? Visibility.Collapsed : Visibility.Visible;
                dialog.Find<StackPanel>("ConsentOptions").Visibility=terms ? Visibility.Collapsed : Visibility.Visible;
                back.Visibility=terms ? Visibility.Collapsed : Visibility.Visible;
                reject.Visibility=terms ? Visibility.Visible : Visibility.Collapsed;
                reject.Content=review ? Ui.T("撤回同意并退出","Withdraw and exit") : Ui.T("不同意并退出","Decline and exit");
                accept.Content=terms ? (review ? Ui.T("查看隐私协议","Privacy Policy") : Ui.T("下一步","Next")) :
                    (review ? Ui.T("保存并返回","Save and return") : Ui.T("同意两份协议并使用","Agree to both and continue"));
                Motion.Top(scroll);
                if (dialog.IsLoaded)
                {
                    scroll.Focus();
                    Visuals.Announce(titleBlock);
                }
            }
            void Localize()
            {
                dialog.Language=XmlLanguage.GetLanguage(Ui.En ? "en-US" : "zh-CN");
                dialog.Title=Ui.T("TOKENER 服务条款与隐私协议","TOKENER Terms and Privacy");
                language.Content=Ui.T("English","简体中文");
                language.Language=XmlLanguage.GetLanguage(Ui.En ? "zh-CN" : "en-US");
                AutomationProperties.SetName(language,Ui.T("Switch to English","切换到简体中文"));
                sessions.Content=Ui.T("允许读取本地会话文件中的额度记录（可选）","Read quota data from local sessions (optional)");
                var help=Ui.T("关闭后仍可在线查看额度。","Online quota checks work with this off.");
                dialog.Find<TextBlock>("SessionsHelp").Text=help;
                AutomationProperties.SetHelpText(sessions,help);
                back.Content=Ui.T("上一步","Back");
                LoadDocument("TermsBody",Ui.T("TERMS.md","TERMS.en.md"));
                LoadDocument("PolicyBody",Ui.T("PRIVACY.md","PRIVACY.en.md"));
                ShowPage(readingTerms);
            }
            Localize();
            // First-run language is a preview until both agreements are accepted.
            if (!review)
            {
                language.Click+=(s,e)=>{ Ui.En=!Ui.En; Localize(); };
                dialog.Closed+=(s,e)=>{ if (dialog.DialogResult!=true) Ui.En=originalLanguage; };
            }
            back.Click+=(s,e)=>ShowPage(true);
            void Finish(bool agree)
            {
                if (review || agree)
                {
                    int old=prefs.Consent;
                    bool previous=prefs.LocalUsage;
                    bool previousLanguage=prefs.English;
                    prefs.Consent=agree ? Revision : 0;
                    prefs.LocalUsage=agree && sessions.IsChecked==true;
                    if (!review && agree) prefs.English=Ui.En;
                    try { prefs.Save(); }
                    catch (Exception)
                    {
                        prefs.Consent=old;
                        prefs.LocalUsage=previous;
                        prefs.English=previousLanguage;
                        MessageBox.Show(dialog,Ui.T("无法保存隐私选择，请检查本地设置目录的写入权限。",
                            "Couldn’t save your privacy choices. Check write access to your local settings folder."),"TOKENER");
                        return;
                    }
                }
                dialog.DialogResult=agree;
            }
            accept.Click+=(s,e)=>{ if (readingTerms) ShowPage(false); else Finish(true); };
            reject.Click+=(s,e)=>Finish(false);
            Motion.Wire(dialog);
            return dialog;
        }
    }
}
