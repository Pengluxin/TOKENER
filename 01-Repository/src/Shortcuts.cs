using System;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace TOKENER
{
    // Register only these two combinations after opt-in. No keyboard hooks or key polling.
    internal sealed class ShortcutPair : IDisposable
    {
        [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll", SetLastError=true)] static extern bool UnregisterHotKey(IntPtr window,int id);
        internal const int ToggleId=0x5311, PresentId=0x5312;
        const uint CtrlAltNoRepeat=0x4003;
        readonly Func<int,uint,bool> register;
        readonly Action<int> release;
        readonly HwndSource source;
        readonly Action toggle, hide;
        internal bool Active { get; private set; }

        internal ShortcutPair(IntPtr window,Action toggle,Action hide)
            :this((id,key)=>RegisterHotKey(window,id,CtrlAltNoRepeat,key),id=>UnregisterHotKey(window,id))
        {
            this.toggle=toggle;
            this.hide=hide;
            source=HwndSource.FromHwnd(window);
            source.AddHook(Messages);
        }

        internal ShortcutPair(Func<int,uint,bool> register,Action<int> release)
        {
            this.register=register;
            this.release=release;
        }

        internal bool Enable()
        {
            if (Active) return true;
            if (!register(ToggleId,'T')) return false;
            if (!register(PresentId,'P')) { release(ToggleId); return false; }
            Active=true;
            return true;
        }

        IntPtr Messages(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam,ref bool handled)
        {
            if (Active && msg==0x0312 && (wparam==(IntPtr)ToggleId || wparam==(IntPtr)PresentId))
            {
                handled=true;
                source.Dispatcher.BeginInvoke(wparam==(IntPtr)ToggleId ? toggle : hide);
            }
            return IntPtr.Zero;
        }

        internal void Disable()
        {
            if (!Active) return;
            Active=false;
            release(PresentId);
            release(ToggleId);
        }

        public void Dispose()
        {
            Disable();
            if (source!=null && !source.IsDisposed) source.RemoveHook(Messages);
        }
    }

    internal sealed partial class Meter
    {
        ShortcutPair shortcuts;

        void SetupShortcuts()
        {
            shortcuts=new ShortcutPair(new WindowInteropHelper(panel).Handle,()=>{
                if (dialogOpen) return;
                if (panel.IsVisible && !panelMotion.Closing) ClosePanel();
                else Open(false);
            },()=>SetPresentation(true));

            var option=P<CheckBox>("UseHotkeys");
            var feedback=P<TextBlock>("ShortcutError");
            void Apply(bool enable)
            {
                if (!enable) shortcuts.Disable();
                bool failed=enable && !shortcuts.Enable();
                feedback.ShowPart(failed);
                option.IsChecked=shortcuts.Active;
                prefs.Hotkeys=shortcuts.Active;
            }
            Apply(prefs.Hotkeys);
            option.Click+=(s,e)=>{
                Apply(option.IsChecked==true);
                SaveOptions();
            };
        }
    }
}
