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

[assembly: AssemblyTitle("TOKENER 安装程序")]
[assembly: AssemblyProduct("TOKENER")]
[assembly: AssemblyVersion("3.0.5.0")]
[assembly: AssemblyFileVersion("3.0.5.0")]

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
        try
        {
            Application.EnableVisualStyles();
            // A running image cannot be moved to a different volume during uninstall.
            if (standaloneRemover && Same(Path.GetFileName(Self),"Uninstall.exe") &&
                !Same(Path.GetPathRoot(Self),Path.GetPathRoot(Local)))
            {
                using (var key=Registry.CurrentUser.OpenSubKey(Key))
                    if (!Same(key?.GetValue("InstallLocation") as string,Path.GetDirectoryName(Self)))
                        throw new IOException("请从当前安装目录运行卸载程序。");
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
                if (!created) throw new InvalidOperationException("已有安装程序正在运行，请稍后重试。");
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
                            throw new IOException("无法核实原安装位置，请检查安装信息。");
                    }
                }
                if (remove && !installed) return 0;
                string previous=installed ? Folder : null;
                if (installed) CheckFolder(Folder,true);
                if (remove)
                {
                    if (standaloneRemover && !Same(Self,Remover) && !Array.Exists(args,a=>Same(a,"/uninstall")))
                        throw new IOException("请从当前安装目录运行卸载程序。");
                    if (!silent && !ConfirmRemoval()) return 2;
                    Uninstall();
                }
                else
                {
                    string option=Array.Find(args,a=>a.StartsWith("/dir=",StringComparison.OrdinalIgnoreCase));
                    if (option!=null) Folder=Destination(option.Substring(5));
                    if (!silent && !ChooseFolder(previous,out launch)) return 2;
                    CheckFolder(Folder,Same(Folder,previous));
                    Install(previous);
                }
            }
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(ex.Message, remove ? "卸载失败" : "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        if (!silent)
        {
            if (!remove && launch)
            {
                try { Process.Start(new ProcessStartInfo(App, "/open") { WorkingDirectory = Folder }); }
                catch (Exception) { MessageBox.Show("安装完成。请从开始菜单打开“TOKENER”。", Product); }
            }
            else MessageBox.Show(remove ? "已卸载 TOKENER。" : "安装完成。可以从开始菜单打开“TOKENER”。", Product);
        }
        return 0;
    }

    static string Destination(string input)
    {
        string path=(input ?? "").Trim().Replace('/','\\');
        if (path.Length<3 || !char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' ||
            path.IndexOfAny(new[]{'*','?','"','<','>','|'})>=0 || path.IndexOf(':',2)>=0)
            throw new IOException(@"请选择本地磁盘上的完整路径，例如 D:\Apps\TOKENER。");
        path=Path.GetFullPath(path).TrimEnd('\\');
        if (!Same(Path.GetFileName(path),Product)) path+="\\"+Product;
        if (path.Length>200) throw new IOException("安装路径过长，请选择更短的目录。");
        if (!Directory.Exists(Path.GetPathRoot(path)) || File.Exists(path))
            throw new IOException("该磁盘不可用或路径已被文件占用。");
        return path;
    }

    static void CheckFolder(string folder,bool owned)
    {
        if (!owned && !Same(folder,DefaultFolder) &&
            (Directory.Exists(Path.Combine(folder,RuntimeName)) || File.Exists(Path.Combine(folder,RuntimeName))))
            throw new IOException("该位置已有同名组件，请选择其他位置。");
        if (Directory.Exists(folder) && (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("安装目录为链接，请选择其他位置。");
        foreach (var name in new[]{Payload,"Uninstall.exe"})
        {
            var file=Path.Combine(folder,name);
            if (Directory.Exists(file) || (File.Exists(file) && (!owned || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)))
                throw new IOException("目标目录已有同名文件，请选择其他位置。");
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
        throw new IOException("程序仍在运行。请从任务栏退出“TOKENER”后重试。");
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
        const string error="安装包不完整或文件校验失败，请重新下载安装包。";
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
            throw new IOException("开始菜单中已有指向其他程序的同名快捷方式。");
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
                    shortcut.Description = "在任务栏查看 Codex 剩余额度";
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
        using (var form=new Form { Text="TOKENER 安装程序", AutoScaleMode=AutoScaleMode.Dpi,
            ClientSize=new Size(496,290),
            StartPosition=FormStartPosition.CenterScreen, FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false, BackColor=Color.White, ForeColor=Color.FromArgb(28,28,28),
            Font=new Font("Microsoft YaHei UI",9.5f) })
        {
            if (!new Uri(Self).IsUnc) form.Icon=Icon.ExtractAssociatedIcon(Self);
            Label Caption(string text,int y,int width=448)
            {
                var label=new Label { Text=text,Left=24,Top=y,Width=width,Height=24,UseMnemonic=false };
                form.Controls.Add(label);
                return label;
            }
            Button ActionButton(string text,int x,int y,bool primary=false)
            {
                var b=new Button { Text=text,Left=x,Top=y,Width=88,Height=34,FlatStyle=FlatStyle.Flat,
                    BackColor=primary ? form.ForeColor : Color.FromArgb(241,241,241),
                    ForeColor=primary ? Color.White : form.ForeColor,Cursor=Cursors.Hand };
                b.FlatAppearance.BorderSize=0;
                form.Controls.Add(b);
                return b;
            }
            var title=Caption((previous==null ? "安装" : "更新")+" TOKENER "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3),19);
            title.Font=new Font(form.Font.FontFamily,15,FontStyle.Bold);
            title.Height=34;
            Caption(previous==null ? "仅为当前用户安装。首次使用时需确认隐私协议。" :
                "更改位置会迁移程序并保留个人设置。安装时将退出当前版本。",59).ForeColor=Color.DimGray;
            Caption("安装位置",98);
            var path=new TextBox { Text=Folder,Left=25,Top=127,Width=348,TabIndex=0,Name="InstallPath",AccessibleName="安装位置" };
            form.Controls.Add(path);
            var browse=ActionButton("浏览…",384,122);
            browse.TabIndex=1;
            var hint=Caption("",164);
            var open=new CheckBox { Text="完成后打开 TOKENER",Left=25,Top=233,Width=250,Height=34,Checked=true,TabIndex=2 };
            form.Controls.Add(open);
            var cancel=ActionButton("取消",286,233);
            var ok=ActionButton("安装",384,233,true);
            cancel.DialogResult=DialogResult.Cancel;
            form.AcceptButton=ok;
            form.CancelButton=cancel;
            string target=null;
            void ValidatePath()
            {
                try
                {
                    target=Destination(path.Text);
                    CheckFolder(target,Same(target,previous));
                    bool move=previous!=null && !Same(target,previous);
                    ok.Text=move ? "迁移安装" : previous==null ? "安装" : "更新";
                    hint.Text="实际位置  "+target;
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
            path.TextChanged+=(s,e)=>ValidatePath();
            browse.Click+=(s,e)=>{
                using (var dialog=new FolderBrowserDialog { Description="选择安装目录，将自动添加 TOKENER 文件夹",
                    SelectedPath=Directory.Exists(path.Text) ? path.Text : "",ShowNewFolderButton=true })
                    if (dialog.ShowDialog(form)==DialogResult.OK) path.Text=dialog.SelectedPath;
            };
            ok.Click+=(s,e)=>{
                ValidatePath();
                if(ok.Enabled) form.DialogResult=DialogResult.OK;
            };
            ValidatePath();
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
            IntPtr label = Marshal.StringToHGlobalUni("卸载");
            IntPtr button = Marshal.AllocHGlobal(4 + IntPtr.Size);
            try
            {
                Marshal.WriteInt32(button, 100);
                Marshal.WriteIntPtr(button, 4, label);
                var dialog = new Dialog
                {
                    Size = Marshal.SizeOf(typeof(Dialog)),
                    Flags = 0x8 | (mark == null ? 0 : 0x2),
                    Icon = mark?.Handle ?? IntPtr.Zero,
                    CommonButtons = 8, // Cancel
                    Title = Product,
                    Heading = "卸载 TOKENER？",
                    Content = "将退出程序并移除应用和开始菜单快捷方式。个人设置会保留。\n\n安装位置\n"+Folder,
                    ButtonCount = 1, Buttons = button, DefaultButton = 2
                };
                Marshal.ThrowExceptionForHR(TaskDialogIndirect(ref dialog, out int result, IntPtr.Zero, out _));
                return result == 100;
            }
            finally
            {
                Marshal.FreeHGlobal(button);
                Marshal.FreeHGlobal(label);
            }
        }
    }
}
