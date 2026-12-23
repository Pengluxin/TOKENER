using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("TOKENER 安装程序")]
[assembly: AssemblyProduct("TOKENER")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: AssemblyFileVersion("2.1.0.0")]

internal static class Setup
{
    const string Product = "TOKENER";
    const string Payload = "TOKENER.exe";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TOKENER";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Folder = Path.Combine(Local, "Programs", "TOKENER");
    static readonly string App = Path.Combine(Folder, Payload);
    static readonly string Remover = Path.Combine(Folder, "Uninstall.exe");
    static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Product + ".lnk");
    static readonly string Self = Assembly.GetExecutingAssembly().Location;

    static bool Same(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    static string Quote(string path) => "\"" + path + "\"";
    static string TempName(string directory) => Path.Combine(directory, "TOKENER-" + Guid.NewGuid().ToString("N") + ".tmp");

    [STAThread]
    static int Main(string[] args)
    {
        bool silent = Array.Exists(args, arg => Same(arg, "/silent"));
        bool remove = Same(Self, Remover) || Array.Exists(args, arg => Same(arg, "/uninstall"));
        bool launch = false;
        try
        {
            Application.EnableVisualStyles();
            using (var mutex = new Mutex(true, @"Local\TOKENER.Setup.v1", out bool created))
            {
                if (!created) throw new InvalidOperationException("已有安装程序正在运行，请稍后重试。");
                if (!silent && !Confirm(remove, out launch)) return 2;
                bool installed;
                using (var key = Registry.CurrentUser.OpenSubKey(Key))
                {
                    installed = key != null && Same(key.GetValue("InstallLocation") as string, Folder);
                    if (!installed && (key != null || File.Exists(App) || File.Exists(Remover)))
                        throw new IOException("目标位置已有同名文件或注册信息。为保护现有文件，操作已取消。");
                }
                if (remove && !installed) return 0;
                if (Directory.Exists(Folder) && (File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("安装目录为链接，操作已取消。");
                if (remove) Uninstall();
                else Install(installed);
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

    static void StopApp()
    {
        if (!File.Exists(App)) return;
        if (EventWaitHandle.TryOpenExisting(@"Local\TOKENER.Exit.v1", out EventWaitHandle signal))
            using (signal) signal.Set();
        // Wait until the mapped executable is released. Never terminate another process.
        for (int n = 0; n < 50; n++)
        {
            try { using (File.Open(App, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return; }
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

    static void Install(bool installed)
    {
        if (File.Exists(Link) && !OwnLink()) throw new IOException("开始菜单中已有指向其他程序的同名快捷方式。");
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Path.GetDirectoryName(Link));

        // Stage complete files before closing a running copy. Roll back incomplete upgrades.
        var targets = new[] { App, Remover, Link };
        var next = new[] { TempName(Folder), TempName(Folder), TempName(Path.GetDirectoryName(Link)) + ".lnk" };
        var old = new string[targets.Length];
        int replaced = 0;
        try
        {
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream(Payload))
            using (var output = new FileStream(next[0], FileMode.CreateNew, FileAccess.Write))
            {
                if (data == null || data.Length == 0) throw new InvalidDataException("安装包不完整，请重新获取安装包。");
                data.CopyTo(output);
            }
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Remove.exe"))
            using (var output = new FileStream(next[1], FileMode.CreateNew, FileAccess.Write))
                data.CopyTo(output);
            StopApp();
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
                if (File.Exists(path))
                {
                    old[replaced] = TempName(Path.GetDirectoryName(path));
                    File.Replace(next[replaced], path, old[replaced]);
                }
                else File.Move(next[replaced], path);
            }

            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("InstallLocation", Folder);
                key.SetValue("DisplayName", Product);
                key.SetValue("DisplayVersion", "2.1.0");
                key.SetValue("DisplayIcon", Quote(App) + ",0");
                key.SetValue("UninstallString", Quote(Remover) + " /uninstall");
                key.SetValue("QuietUninstallString", Quote(Remover) + " /uninstall /silent");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
                key.SetValue("EstimatedSize", (int)((new FileInfo(App).Length + new FileInfo(Remover).Length + 1023) / 1024));
            }
        }
        catch
        {
            for (int i = replaced - 1; i >= 0; i--)
            {
                if (old[i] != null) File.Replace(old[i], targets[i], null);
                else File.Delete(targets[i]);
            }
            if (!installed && replaced == targets.Length) Registry.CurrentUser.DeleteSubKey(Key, false);
            throw;
        }
        finally
        {
            foreach (string file in next) TryDelete(file);
        }
        foreach (string backup in old) if (backup != null) TryDelete(backup);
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
        StopApp();
        using (var run = Registry.CurrentUser.OpenSubKey(Run, true))
        {
            string command = run?.GetValue("TOKENER") as string;
            if (Same(command, Quote(App)) || Same(command, App)) run.DeleteValue("TOKENER", false);
        }
        if (OwnLink()) File.Delete(Link);
        File.Delete(App);
        string runtime = Path.Combine(Local, "TOKENER", "runtime-0.180.0-x64");
        if (Directory.Exists(runtime) && (File.GetAttributes(runtime) & FileAttributes.ReparsePoint) == 0)
        {
            foreach (string name in new[] { "codex.exe", "LICENSE-Codex.txt", "NOTICE-Codex.txt" })
                TryDelete(Path.Combine(runtime, name));
            try { Directory.Delete(runtime, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        if (Same(Self, Remover))
        {
            // Windows locks a running image against deletion. Move it out of the install
            // directory to a disposable .tmp on the same volume, without invoking a shell.
            string temp = Path.Combine(Local, "Temp");
            Directory.CreateDirectory(temp);
            File.Move(Remover, TempName(temp));
        }
        else File.Delete(Remover);
        Registry.CurrentUser.DeleteSubKey(Key, false);
        try { Directory.Delete(Folder, false); } // Never remove unrelated files or folders.
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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

    static bool Confirm(bool remove, out bool launch)
    {
        {
            IntPtr label = Marshal.StringToHGlobalUni(remove ? "卸载" : "安装");
            IntPtr button = Marshal.AllocHGlobal(4 + IntPtr.Size);
            try
            {
                Marshal.WriteInt32(button, 100);
                Marshal.WriteIntPtr(button, 4, label);
                var dialog = new Dialog
                {
                    Size = Marshal.SizeOf(typeof(Dialog)),
                    Flags = 0x8 | (remove ? 0 : 0x100), // cancel, checked
                    CommonButtons = 8, // Cancel
                    Title = Product,
                    Heading = remove ? "卸载 TOKENER？" : "安装 TOKENER",
                    Content = remove
                        ? "将退出程序并移除应用和开始菜单快捷方式。个人设置会保留。"
                        : "在任务栏查看 Codex 剩余额度。首次运行需阅读并同意用户隐私协议。\n\n仅为当前用户安装到\n" + Folder,
                    ButtonCount = 1, Buttons = button, DefaultButton = remove ? 2 : 100,
                    CheckBox = remove ? null : "安装后立即打开 TOKENER"
                };
                Marshal.ThrowExceptionForHR(TaskDialogIndirect(ref dialog, out int result, IntPtr.Zero, out launch));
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
