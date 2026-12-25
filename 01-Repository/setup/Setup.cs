using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("TOKENER Setup")]
[assembly: AssemblyProduct("TOKENER")]
[assembly: AssemblyVersion("3.5.6.0")]
[assembly: AssemblyFileVersion("3.5.6.0")]

internal static class Setup
{
    const string Product = "TOKENER";
    const string Payload = "TOKENER.exe";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TOKENER";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string DefaultFolder = Path.Combine(Local, "Programs", Product);
    const string RuntimeName="runtime-0.180.0-x64";
    static string Folder = DefaultFolder;
    static string App => Path.Combine(Folder, Payload);
    static string Remover => Path.Combine(Folder, "Uninstall.exe");
    static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Product + ".lnk");
    static readonly string Self = Assembly.GetExecutingAssembly().Location;
    static bool english = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="en";
    static string T(string zh,string en) => english ? en : zh;

    // Use the app's saved language for interactive updates and removals. Setup
    // never creates settings or grants consent on the user's behalf.
    static void ReadLanguage()
    {
        try
        {
            var file=new FileInfo(Path.Combine(Local,Product,"settings.json"));
            if (!file.Exists || file.Length>65536 || (file.Attributes & FileAttributes.ReparsePoint)!=0) return;
            var match=System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file.FullName),
                @"(?:\{|,)\s*""English""\s*:\s*(true|false)\s*(?=[,}])");
            if (match.Success) english=match.Groups[1].Value=="true";
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
    }

    static bool Same(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    static string Quote(string path) => "\"" + path + "\"";
    static string TempName(string directory) => Path.Combine(directory, "TOKENER-" + Guid.NewGuid().ToString("N") + ".tmp");

    [STAThread]
    static int Main(string[] args)
    {
        bool silent = Array.Exists(args, arg => Same(arg, "/silent"));
        bool standaloneRemover = Same(Assembly.GetExecutingAssembly().GetName().Name,"Remove");
        bool remove = standaloneRemover || Array.Exists(args, arg => Same(arg, "/uninstall"));
        bool launch = false;
        bool launchEnglish = false;
        try
        {
            Application.EnableVisualStyles();
            if (!silent) ReadLanguage();
            // A running image cannot be moved to a different volume during uninstall.
            if (standaloneRemover && Same(Path.GetFileName(Self),"Uninstall.exe") &&
                !Same(Path.GetPathRoot(Self),Path.GetPathRoot(Local)))
            {
                using (var key=Registry.CurrentUser.OpenSubKey(Key))
                    if (!Same(key?.GetValue("InstallLocation") as string,Path.GetDirectoryName(Self)))
                        throw new IOException(T("请从当前安装目录运行卸载程序。","Run the uninstaller from the current installation folder."));
                string temp=Path.Combine(Local,"Temp");
                Directory.CreateDirectory(temp);
                string copy=TempName(temp)+".exe";
                File.Copy(Self,copy);
                Process.Start(new ProcessStartInfo(copy,"/uninstall /parent="+Process.GetCurrentProcess().Id+(silent?" /silent":""))
                    { WorkingDirectory=temp,UseShellExecute=false });
                return 0;
            }
            string parent=Array.Find(args,a=>a.StartsWith("/parent=",StringComparison.Ordinal));
            if (standaloneRemover && parent!=null && int.TryParse(parent.Substring(8),out int pid))
            {
                try { using (var p=Process.GetProcessById(pid)) p.WaitForExit(5000); }
                catch (ArgumentException) { }
            }
            using (var mutex = new Mutex(true, @"Local\TOKENER.Setup.v1", out bool created))
            {
                if (!created) throw new InvalidOperationException(T("已有安装程序正在运行，请稍后重试。","Setup is already running. Try again later."));
                bool installed;
                using (var key = Registry.CurrentUser.OpenSubKey(Key))
                {
                    installed = key != null;
                    if (installed)
                    {
                        string path=key.GetValue("InstallLocation") as string;
                        Folder=Destination(path);
                        if (!Same(path,Folder) || !Same(key.GetValue("DisplayName") as string,Product) ||
                            !Same(key.GetValue("UninstallString") as string,Quote(Remover)+" /uninstall"))
                            throw new IOException(T("无法核实原安装位置，请检查安装信息。","Unable to verify the existing installation. Check the installation folder."));
                    }
                }
                if (remove && !installed) return 0;
                string previous=installed ? Folder : null;
                if (installed) CheckFolder(Folder,true);
                if (remove)
                {
                    if (standaloneRemover && !Same(Self,Remover) && !Array.Exists(args,a=>Same(a,"/uninstall")))
                        throw new IOException(T("请从当前安装目录运行卸载程序。","Run the uninstaller from the current installation folder."));
                    if (!silent && !ConfirmRemoval()) return 2;
                    Uninstall();
                }
                else
                {
                    string option=Array.Find(args,a=>a.StartsWith("/dir=",StringComparison.OrdinalIgnoreCase));
                    if (option!=null) Folder=Destination(option.Substring(5));
                    if (!silent && !ChooseFolder(previous,out launch)) return 2;
                    launchEnglish=!installed && english;
                    CheckFolder(Folder,Same(Folder,previous));
                    Install(previous);
                }
            }
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(ex.Message, remove ? T("卸载失败","Uninstall failed") : T("安装失败","Installation failed"),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        if (!silent)
        {
            if (!remove && launch)
            {
                try { Process.Start(new ProcessStartInfo(App, launchEnglish ? "/open /english" : "/open") { WorkingDirectory = Folder }); }
                catch (Exception) { MessageBox.Show(T("安装完成。请从开始菜单打开“TOKENER”。","Installation complete. Open TOKENER from the Start menu."), Product); }
            }
            else MessageBox.Show(remove ? T("已卸载 TOKENER。","TOKENER has been uninstalled.") :
                T("安装完成。可以从开始菜单打开“TOKENER”。","Installation complete. You can open TOKENER from the Start menu."), Product);
        }
        return 0;
    }

    static string Destination(string input)
    {
        string path=(input ?? "").Trim().Replace('/','\\');
        if (path.Length<3 || !char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' ||
            path.IndexOfAny(new[]{'*','?','"','<','>','|'})>=0 || path.IndexOf(':',2)>=0)
            throw new IOException(T(@"请选择本地磁盘上的完整路径，例如 D:\Apps\TOKENER。",@"Enter a full path on a local drive, such as D:\Apps\TOKENER."));
        path=Path.GetFullPath(path).TrimEnd('\\');
        if (!Same(Path.GetFileName(path),Product)) path+="\\"+Product;
        if (path.Length>200) throw new IOException(T("安装路径过长，请选择更短的目录。","The path is too long. Choose a shorter folder path."));
        if (!Directory.Exists(Path.GetPathRoot(path)) || File.Exists(path))
            throw new IOException(T("该磁盘不可用或路径已被文件占用。","The drive is unavailable or a file already uses this path."));
        return path;
    }

    static void CheckFolder(string folder,bool owned)
    {
        if (!owned && !Same(folder,DefaultFolder) &&
            (Directory.Exists(Path.Combine(folder,RuntimeName)) || File.Exists(Path.Combine(folder,RuntimeName))))
            throw new IOException(T("该位置已有同名组件，请选择其他位置。","This folder already contains a component with the same name. Choose another folder."));
        if (Directory.Exists(folder) && (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
            throw new IOException(T("安装目录为链接，请选择其他位置。","The selected folder is a link. Choose another folder."));
        foreach (var name in new[]{Payload,"Uninstall.exe"})
        {
            var file=Path.Combine(folder,name);
            if (Directory.Exists(file) || (File.Exists(file) && (!owned || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)))
                throw new IOException(T("目标目录已有同名文件，请选择其他位置。","A file with the same name already exists here. Choose another folder."));
        }
    }

    static void StopApp(string path)
    {
        if (!File.Exists(path)) return;
        if (EventWaitHandle.TryOpenExisting(@"Local\TOKENER.Exit.v1", out EventWaitHandle signal))
            using (signal) signal.Set();
        // Wait until the mapped executable is released. Never terminate another process.
        for (int n = 0; n < 50; n++)
        {
            try { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return; }
            catch (IOException) { Thread.Sleep(100); }
        }
        throw new IOException(T("程序仍在运行。请从任务栏退出“TOKENER”后重试。","TOKENER is still running. Exit it from the taskbar and try again."));
    }

    static dynamic Shortcut(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        return shell.CreateShortcut(path);
    }

    static bool OwnLink() => File.Exists(Link) && Same((string)Shortcut(Link).TargetPath, App);

    // Verify both files before closing the running version or modifying registration.
    static void Stage(string resource,string path)
    {
        string error=T("安装包不完整或文件校验失败，请重新下载安装包。","The installer is incomplete or failed verification. Download it again.");
        var assembly=Assembly.GetExecutingAssembly();
        using (var data=assembly.GetManifestResourceStream(resource))
        using (var digest=assembly.GetManifestResourceStream(resource+".sha256"))
        {
            if (data==null || data.Length==0 || digest==null) throw new InvalidDataException(error);
            using (var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            using (var reader=new StreamReader(digest))
            using (var sha=SHA256.Create())
            {
                data.CopyTo(output);
                output.Flush(true);
                output.Position=0;
                var hash=BitConverter.ToString(sha.ComputeHash(output)).Replace("-","");
                if (!Same(hash,reader.ReadToEnd().Trim())) throw new InvalidDataException(error);
            }
        }
    }

    static void Install(string previous)
    {
        bool installed=previous!=null, moving=installed && !Same(previous,Folder);
        string oldApp=Path.Combine(previous ?? Folder,Payload);
        if (File.Exists(Link) && !Same((string)Shortcut(Link).TargetPath,oldApp))
            throw new IOException(T("开始菜单中已有指向其他程序的同名快捷方式。","A Start menu shortcut named TOKENER already points to another app."));
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Path.GetDirectoryName(Link));

        // Stage complete files before closing a running copy. Roll back incomplete upgrades.
        var targets = new[] { App, Remover, Link };
        var next = new[] { TempName(Folder), TempName(Folder), TempName(Path.GetDirectoryName(Link)) + ".lnk" };
        var old = new string[targets.Length];
        var originals=new[]{oldApp,Path.Combine(previous ?? Folder,"Uninstall.exe")};
        var saved=new string[2];
        var registration=new System.Collections.Generic.Dictionary<string,object>();
        if (installed)
            using (var key=Registry.CurrentUser.OpenSubKey(Key))
                foreach (string name in key.GetValueNames()) registration[name]=key.GetValue(name);
        bool registering=false;
        int replaced = 0;
        try
        {
            Stage(Payload,next[0]);
            Stage("Remove.exe",next[1]);
            if (installed) StopApp(oldApp);
            if (moving)
                for(int i=0;i<2;i++)
                    if(File.Exists(originals[i]))
                    {
                        string backup=TempName(previous);
                        File.Move(originals[i],backup);
                        saved[i]=backup;
                    }
            for (; replaced < targets.Length; replaced++)
            {
                string path = targets[replaced];
                if (path == Link)
                {
                    dynamic shortcut = Shortcut(next[2]);
                    shortcut.TargetPath = App;
                    shortcut.Arguments = "/open";
                    shortcut.WorkingDirectory = Folder;
                    shortcut.Description = T("在任务栏查看 Codex 剩余额度","View your remaining Codex quota on the taskbar");
                    shortcut.Save();
                }
                if (File.Exists(path) && (path==Link || (installed && !moving)))
                {
                    old[replaced] = TempName(Path.GetDirectoryName(path));
                    File.Replace(next[replaced], path, old[replaced]);
                }
                else File.Move(next[replaced], path);
            }

            registering=true;
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("InstallLocation", Folder);
                key.SetValue("DisplayName", Product);
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                key.SetValue("DisplayIcon", Quote(App) + ",0");
                key.SetValue("UninstallString", Quote(Remover) + " /uninstall");
                key.SetValue("QuietUninstallString", Quote(Remover) + " /uninstall /silent");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
                key.SetValue("EstimatedSize", (int)((new FileInfo(App).Length + new FileInfo(Remover).Length + 1023) / 1024));
            }
            if (moving)
                using (var run=Registry.CurrentUser.OpenSubKey(Run,true))
                {
                    var command=run?.GetValue(Product) as string;
                    if (Same(command,Quote(oldApp)) || Same(command,oldApp)) run.SetValue(Product,Quote(App));
                }
        }
        catch
        {
            for (int i = replaced - 1; i >= 0; i--)
            {
                if (old[i] != null) File.Replace(old[i], targets[i], null);
                else File.Delete(targets[i]);
            }
            for(int i=0;i<2;i++) if(saved[i]!=null) File.Move(saved[i],originals[i]);
            if (registering && !installed) Registry.CurrentUser.DeleteSubKey(Key,false);
            if (registering && installed)
                using(var key=Registry.CurrentUser.CreateSubKey(Key))
                    foreach(var item in registration) key.SetValue(item.Key,item.Value);
            throw;
        }
        finally
        {
            foreach (string file in next) TryDelete(file);
        }
        foreach (string backup in old) if (backup != null) TryDelete(backup);
        foreach (string backup in saved) if (backup != null) TryDelete(backup);
        if (moving)
        {
            if (!Same(previous,DefaultFolder)) RemoveRuntime(previous);
            RemoveEmpty(previous);
        }
    }

    static void RemoveEmpty(string directory)
    {
        try { Directory.Delete(directory,false); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static void Uninstall()
    {
        // Explorer may have launched Uninstall.exe with its own directory as current.
        if (Same(Environment.CurrentDirectory.TrimEnd('\\'), Folder))
            Environment.CurrentDirectory = Local;
        StopApp(App);
        using (var run = Registry.CurrentUser.OpenSubKey(Run, true))
        {
            string command = run?.GetValue("TOKENER") as string;
            if (Same(command, Quote(App)) || Same(command, App)) run.DeleteValue("TOKENER", false);
        }
        if (OwnLink()) File.Delete(Link);
        File.Delete(App);
        RemoveRuntime(Same(Folder,DefaultFolder) ? Path.Combine(Local,Product) : Folder);
        if (Same(Self, Remover))
        {
            string temp = Path.Combine(Local, "Temp");
            Directory.CreateDirectory(temp);
            File.Move(Remover, TempName(temp));
        }
        else File.Delete(Remover);
        Registry.CurrentUser.DeleteSubKey(Key, false);
        RemoveEmpty(Folder);
    }

    static void RemoveRuntime(string root)
    {
        string runtime=Path.Combine(root,RuntimeName);
        if (Directory.Exists(runtime) && (File.GetAttributes(runtime) & FileAttributes.ReparsePoint) == 0)
        {
            foreach (string name in new[] { "codex.exe", "LICENSE-Codex.txt", "NOTICE-Codex.txt" })
                TryDelete(Path.Combine(runtime, name));
            try { Directory.Delete(runtime, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static bool ChooseFolder(string previous,out bool launch)
    {
        launch=false;
        using (var zh=new Font("Microsoft YaHei UI",9.5f))
        using (var en=new Font("Segoe UI",10f))
        using (var zhTitle=new Font(zh.FontFamily,15,FontStyle.Bold))
        using (var enTitle=new Font(en.FontFamily,16,FontStyle.Bold))
        using (var form=new Form { AutoScaleMode=AutoScaleMode.Dpi,
            ClientSize=new Size(520,312),
            StartPosition=FormStartPosition.CenterScreen, FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false, BackColor=Color.White, ForeColor=Color.FromArgb(28,28,28),
            Font=english ? en : zh })
        {
            if (!new Uri(Self).IsUnc) form.Icon=Icon.ExtractAssociatedIcon(Self);
            Label Caption(int y,int width=472)
            {
                var label=new Label { Left=24,Top=y,Width=width,Height=24,UseMnemonic=false };
                form.Controls.Add(label);
                return label;
            }
            Button ActionButton(int x,int y,int width,bool primary=false)
            {
                var b=new Button { Left=x,Top=y,Width=width,Height=34,FlatStyle=FlatStyle.Flat,
                    BackColor=primary ? form.ForeColor : Color.FromArgb(241,241,241),
                    ForeColor=primary ? Color.White : form.ForeColor,Cursor=Cursors.Hand };
                b.FlatAppearance.BorderSize=0;
                form.Controls.Add(b);
                return b;
            }
            var title=Caption(19,364);
            title.Height=34;
            var language=ActionButton(400,17,96);
            language.Name="LanguageSwitch";
            language.TabIndex=5;
            var subtitle=Caption(60);
            subtitle.Height=46;
            subtitle.ForeColor=Color.DimGray;
            var location=Caption(113);
            var path=new TextBox { Text=Folder,Left=25,Top=143,Width=363,TabIndex=0,Name="InstallPath" };
            form.Controls.Add(path);
            var browse=ActionButton(400,138,96);
            browse.TabIndex=1;
            var hint=Caption(181);
            var open=new CheckBox { Left=25,Top=254,Width=225,Height=34,Checked=true,TabIndex=2 };
            form.Controls.Add(open);
            var cancel=ActionButton(262,254,88);
            var ok=ActionButton(360,254,136,true);
            cancel.TabIndex=3;
            ok.TabIndex=4;
            cancel.DialogResult=DialogResult.Cancel;
            form.AcceptButton=ok;
            form.CancelButton=cancel;
            string target=null;
            void ValidatePath()
            {
                ok.Text=previous==null ? T("安装","Install") : T("更新","Update");
                try
                {
                    target=Destination(path.Text);
                    CheckFolder(target,Same(target,previous));
                    bool move=previous!=null && !Same(target,previous);
                    if (move) ok.Text=T("迁移安装","Move and update");
                    hint.Text=T("实际位置  ","Destination  ")+target;
                    hint.ForeColor=Color.DimGray;
                    ok.Enabled=true;
                }
                catch (Exception ex)
                {
                    hint.Text=ex.Message;
                    hint.ForeColor=Color.Firebrick;
                    ok.Enabled=false;
                }
            }
            hint.Height=58;
            hint.AutoEllipsis=true;
            void Localize()
            {
                form.SuspendLayout();
                form.Font=english ? en : zh;
                form.Text=T("TOKENER 安装程序","TOKENER Setup");
                title.Font=english ? enTitle : zhTitle;
                title.Text=(previous==null ? T("安装","Install") : T("更新","Update"))+" TOKENER "+
                    Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
                language.Text=T("English","简体中文");
                language.Font=english ? zh : en;
                language.AccessibleName=T("Switch to English","切换到简体中文");
                subtitle.Text=previous==null ?
                    T("仅为当前用户安装。首次使用需确认服务条款与隐私协议。",
                      "Install for your Windows account. You’ll review the terms and privacy policy on first launch.") :
                    T("更改位置会迁移程序并保留个人设置。安装时将退出当前版本。",
                      "TOKENER will close for the update. Changing the folder moves the app and keeps your settings.");
                location.Text=path.AccessibleName=T("安装位置","Installation folder");
                browse.Text=T("浏览…","Browse…");
                cancel.Text=T("取消","Cancel");
                open.Text=T("完成后打开 TOKENER","Launch TOKENER when done");
                ValidatePath();
                form.ResumeLayout();
            }
            language.Click+=(s,e)=>{ english=!english; Localize(); };
            path.TextChanged+=(s,e)=>ValidatePath();
            browse.Click+=(s,e)=>{
                using (var dialog=new FolderBrowserDialog { Description=T("选择安装目录，将自动添加 TOKENER 文件夹",
                    "Choose a folder. Setup will add a TOKENER subfolder automatically."),
                    SelectedPath=Directory.Exists(path.Text) ? path.Text : "",ShowNewFolderButton=true })
                    if (dialog.ShowDialog(form)==DialogResult.OK) path.Text=dialog.SelectedPath;
            };
            ok.Click+=(s,e)=>{
                ValidatePath();
                if(ok.Enabled) form.DialogResult=DialogResult.OK;
            };
            Localize();
            form.AutoScaleDimensions=new SizeF(96,96);
            form.PerformAutoScale();
            if (form.ShowDialog()!=DialogResult.OK) return false;
            Folder=target;
            launch=open.Checked;
            return true;
        }
    }

    // TASKDIALOGCONFIG and TASKDIALOG_BUTTON use byte packing on both x86 and x64.
    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    struct Dialog
    {
        public int Size;
        public IntPtr Parent, Instance;
        public int Flags, CommonButtons;
        public string Title;
        public IntPtr Icon;
        public string Heading, Content;
        public int ButtonCount;
        public IntPtr Buttons;
        public int DefaultButton, RadioCount;
        public IntPtr Radios;
        public int DefaultRadio;
        public string CheckBox;
        public IntPtr Expanded, ExpandLabel, CollapseLabel, FooterIcon, Footer, Callback, CallbackData;
        public int Width;
    }

    [DllImport("comctl32.dll", ExactSpelling = true)]
    static extern int TaskDialogIndirect(ref Dialog config, out int result, IntPtr radio, out bool selected);

    static bool ConfirmRemoval()
    {
        // ExtractAssociatedIcon only accepts local paths. Keep network installs usable.
        using (var mark = new Uri(Self).IsUnc ? null : Icon.ExtractAssociatedIcon(Self))
        {
            IntPtr label = Marshal.StringToHGlobalUni(T("卸载","Uninstall"));
            IntPtr cancel = Marshal.StringToHGlobalUni(T("取消","Cancel"));
            int stride=4+IntPtr.Size;
            IntPtr button = Marshal.AllocHGlobal(2*stride);
            try
            {
                Marshal.WriteInt32(button, 100);
                Marshal.WriteIntPtr(button, 4, label);
                Marshal.WriteInt32(button, stride, 2);
                Marshal.WriteIntPtr(button, stride+4, cancel);
                var dialog = new Dialog
                {
                    Size = Marshal.SizeOf(typeof(Dialog)),
                    Flags = 0x8 | (mark == null ? 0 : 0x2),
                    Icon = mark?.Handle ?? IntPtr.Zero,
                    Title = Product,
                    Heading = T("卸载 TOKENER？","Uninstall TOKENER?"),
                    Content = T("将退出程序并移除应用和开始菜单快捷方式。个人设置会保留。\n\n安装位置\n",
                        "This will close TOKENER and remove the app and its Start menu shortcut. Your settings will be kept.\n\nInstallation folder\n")+Folder,
                    ButtonCount = 2, Buttons = button, DefaultButton = 2
                };
                Marshal.ThrowExceptionForHR(TaskDialogIndirect(ref dialog, out int result, IntPtr.Zero, out _));
                return result == 100;
            }
            finally
            {
                Marshal.FreeHGlobal(button);
                Marshal.FreeHGlobal(cancel);
                Marshal.FreeHGlobal(label);
            }
        }
    }
}
