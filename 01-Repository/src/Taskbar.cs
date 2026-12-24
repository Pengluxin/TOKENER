using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace TOKENER
{
    // Keep the badge independent of Explorer. All coordinates below are physical pixels.
    internal sealed class Taskbar
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Box { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int Size; public Box Bounds, Work; public uint Flags; }
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Box rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        delegate void WinEventProc(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
            WinEventProc callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        const uint Foreground = 3, Reorder = 0x8004, SkipOwnProcess = 2;

        readonly Window badge;
        readonly IntPtr badgeHandle;
        readonly WinEventProc onWindowEvent;
        readonly IntPtr foregroundHook;
        IntPtr reorderHook;
        bool queued, closed;
        IntPtr shell;
        int edge, barTop, barBottom, placedWidth, placedHeight;
        bool above;
        double scale = 1;
        Box bounds;
        DateTime nextMeasure;
        int lastButton, lastRebar;
        bool measuring;

        public Taskbar(Window badge)
        {
            this.badge = badge;
            badgeHandle = Prepare(badge, true);
            onWindowEvent = WindowChanged;
            foregroundHook = SetWinEventHook(Foreground, Foreground, IntPtr.Zero, onWindowEvent, 0, 0, SkipOwnProcess);
            badge.Closed += (s,e) => {
                closed = true;
                if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
                if (reorderHook != IntPtr.Zero) UnhookWinEvent(reorderHook);
            };
        }

        // Explorer can raise the taskbar even when it already has focus. Listen for
        // top-level z-order changes from that process, rebinding after a shell restart.
        void WatchShell(IntPtr hwnd)
        {
            if (hwnd == shell) return;
            if (reorderHook != IntPtr.Zero) UnhookWinEvent(reorderHook);
            reorderHook = IntPtr.Zero;
            shell = hwnd;
            lastButton = 0;
            if (hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out uint process) != 0)
                reorderHook = SetWinEventHook(Reorder, Reorder, IntPtr.Zero, onWindowEvent, process, 0, SkipOwnProcess);
        }

        void WindowChanged(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            // Out-of-context events run on this UI thread. Coalesce bursts and let
            // the native callback return before touching WPF. Polling stays as fallback.
            if (closed || queued || !ShowBadge || shell == IntPtr.Zero || badge.Dispatcher.HasShutdownStarted) return;
            if (kind == Reorder && hwnd != GetDesktopWindow()) return;
            queued = true;
            badge.Dispatcher.BeginInvoke(new Action(() => {
                queued = false;
                if (!closed && ShowBadge) Update();
            }));
        }

        public static IntPtr Prepare(Window window, bool noActivate)
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            // WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE. Neither surface belongs in Alt+Tab.
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x80 | (noActivate ? 0x08000000 : 0));
            return hwnd;
        }

        // Windows 11's ReBarWindow32 sometimes omits pinned buttons. Query only button
        // bounds, off the UI thread, on layout changes and at a low fallback frequency.
        async void MeasureButtons(IntPtr hwnd, int trayLeft, int top, int bottom)
        {
            if (measuring) return;
            measuring = true;
            int right = await Task.Run(() =>
            {
                try
                {
                    var bar = AutomationElement.FromHandle(hwnd);
                    var buttons = bar.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    int end = 0;
                    foreach (AutomationElement button in buttons)
                    {
                        var rect = button.Current.BoundingRectangle;
                        if (!rect.IsEmpty && rect.Left < trayLeft - 2 && rect.Top < bottom && rect.Bottom > top
                            && !button.Current.ClassName.StartsWith("SystemTray.", StringComparison.Ordinal))
                            end = Math.Max(end, (int)Math.Ceiling(rect.Right));
                    }
                    return end;
                }
                catch (Exception) { return -1; } // Explorer may be restarting.
            });
            if (shell == hwnd && edge == trayLeft && right >= 0) lastButton = right;
            measuring = false;
        }

        bool IsCovered()
        {
            var front = GetForegroundWindow();
            Box r;
            return front != IntPtr.Zero && front != shell && front != badgeHandle &&
                front != GetDesktopWindow() && front != GetShellWindow() &&
                GetWindowRect(front, out r) && r.L <= bounds.L && r.T <= bounds.T &&
                r.R >= bounds.R && r.B >= bounds.B && !IsDesktop(front);
        }

        static bool IsDesktop(IntPtr hwnd)
        {
            return FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;
        }

        void Hide()
        {
            if (badge.IsVisible) badge.Hide();
        }

        public bool ShowBadge = true;
        public void Update()
        {
            var hwnd = FindWindow("Shell_TrayWnd", null);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (GetMonitorInfo(MonitorFromWindow(hwnd, 1), ref info)) bounds = info.Bounds;
            Box bar, tray;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out bar))
            {
                WatchShell(IntPtr.Zero);
                edge = bounds.R - 16; barTop = bounds.B; above = true;
                Hide();
                return;
            }
            var dpi = GetDpiForWindow(hwnd);
            scale = dpi > 0 ? dpi/96d : 1;
            above = bar.T > (bounds.T + bounds.B) / 2;
            barTop = bar.T;
            barBottom = bar.B;
            int height = bar.B - bar.T;
            if (height > bar.R - bar.L || !GetWindowRect(FindWindowEx(hwnd, IntPtr.Zero, "TrayNotifyWnd", null), out tray)
                || tray.L <= bar.L || tray.L > bar.R)
            {
                edge = bounds.R - Px(8); barTop = info.Work.B; above = true;
                Hide();
                return;
            }
            bool changed = hwnd != shell || tray.L != edge;
            WatchShell(hwnd);
            edge = tray.L;
            if (!ShowBadge || !IsWindowVisible(hwnd) || bar.T < bounds.T - 1 || bar.B > bounds.B + 1 ||
                height < Px(30) || IsCovered())
            {
                Hide();
                return;
            }

            Box rebar;
            GetWindowRect(FindWindowEx(hwnd, IntPtr.Zero, "ReBarWindow32", null), out rebar);
            if (changed || rebar.R != lastRebar || DateTime.UtcNow >= nextMeasure)
            {
                lastRebar = rebar.R;
                nextMeasure = DateTime.UtcNow.AddSeconds(12);
                MeasureButtons(hwnd, edge, bar.T, bar.B);
            }
            int width = Px(badge.Width);
            int h = Math.Min(Px(badge.Height), height - Px(2));
            int x = edge - Px(3) - width;
            int y = barTop + (height - h) / 2;
            int occupied = lastButton != 0 ? lastButton : rebar.R;
            if (x <= Math.Max(bar.L, occupied) + Px(3))
            {
                Hide();
                return;
            }
            bool visible = badge.IsVisible;
            if (!visible) badge.Show();
            Box old;
            GetWindowRect(badgeHandle, out old);
            if (!visible || old.L != x || old.T != y || old.R - old.L != width || old.B - old.T != h ||
                placedWidth != width || placedHeight != h ||
                GetAncestor(WindowFromPoint(new System.Drawing.Point(x + width / 2, y + h / 2)), 2) == hwnd)
            {
                SetWindowPos(badgeHandle, new IntPtr(-1), x, y, width, h, 0x10);
                placedWidth = width; placedHeight = h;
            }
        }

        public bool Fullscreen => IsCovered();
        public void PlaceAlert(Window popup, Window panel)
        {
            var handle = new WindowInteropHelper(popup).Handle;
            if (!GetWindowRect(handle, out Box rect)) return;
            int width = rect.R - rect.L, height = rect.B - rect.T;
            int x = bounds.R - width - Px(6);
            int y = Math.Min(bounds.B, above ? barTop : bounds.B) - height - Px(5);
            if (panel.IsVisible && GetWindowRect(new WindowInteropHelper(panel).Handle, out Box other))
            {
                if (other.L - width >= bounds.L) x = other.L - width;
                else y = other.T - height;
            }
            SetWindowPos(handle, IntPtr.Zero, Math.Max(x,bounds.L), Math.Max(y,bounds.T), 0, 0, 0x15);
        }

        public void PlacePanel(Window panel)
        {
            var handle = new WindowInteropHelper(panel).Handle;
            Box rect;
            if (!GetWindowRect(handle, out rect)) return;
            int width = rect.R - rect.L;
            int height = rect.B - rect.T;
            // Align its right edge to the indicator, excluding the transparent shadow.
            int x = Math.Max(bounds.L, Math.Min(edge - width + Px(15), bounds.R - width));
            int y = above ? barTop - height + Px(11) : barBottom - Px(7);
            y = Math.Max(bounds.T, Math.Min(y, bounds.B - height));
            // WPF owns the size. Feeding an intermediate DPI-transition size back to
            // SetWindowPos can recursively shrink or grow the window on monitor changes.
            if (rect.L != x || rect.T != y)
                SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x15);
        }

        int Px(double size) { return (int)Math.Round(size * scale); }
    }
}
