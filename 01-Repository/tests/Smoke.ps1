# Run in an interactive Windows session with a visible taskbar and Codex signed in.
using namespace System.Windows.Automation
param([string] $Exe = "$PSScriptRoot\..\.dev\stage\TOKENER.exe")
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
if (Get-Process -Name TOKENER -ErrorAction SilentlyContinue) {
    throw 'Close the running TOKENER before testing.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
if (-not ('MeterProbe' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class MeterProbe {
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    public static Rect Bounds(IntPtr window) {
        Rect rect;
        if (!GetWindowRect(window, out rect)) throw new Exception("Missing taskbar or app window.");
        return rect;
    }
    public static IntPtr? Visible(int id, string title) {
        IntPtr w = IntPtr.Zero;
        while ((w = FindWindowEx(IntPtr.Zero, w, null, title)) != IntPtr.Zero) {
            int pid;
            GetWindowThreadProcessId(w, out pid);
            if (pid == id && IsWindowVisible(w)) return w;
        }
        return null;
    }
}
"@
}
function Wait-Meter([string] $Description, [scriptblock] $Probe, [int] $Seconds = 8) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($app.HasExited) { throw "Meter exited while waiting for $Description." }
        $result = & $Probe
        if ($result) { return $result }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt $Seconds)
    throw "Timed out waiting for $Description."
}
function Get-MeterControl([string] $Id) {
    $match = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    $element = $panel.FindFirst([TreeScope]::Descendants, $match)
    if ($element -and !$element.Current.IsOffscreen -and $element.Current.IsEnabled) { $element }
}
function Get-MeterPercentageCount([AutomationElement] $Window) {
    $elements = $Window.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition)
    @($elements | Where-Object {
        !$_.Current.IsOffscreen -and $_.Current.Name -match '^<?(100|\d{1,2}([.,]\d)?)%$'
    }).Count
}

$previous = [MeterProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
$app = $null
try {
    $app = Start-Process -FilePath $Exe -ArgumentList /open -PassThru
    $indicator = Wait-Meter 'badge' { [MeterProbe]::Visible($app.Id, 'TOKENER') }
    $popup = Wait-Meter 'details' { [MeterProbe]::Visible($app.Id, 'TOKENER 详情') }
    $badge = [AutomationElement]::FromHandle($indicator)
    $panel = [AutomationElement]::FromHandle($popup)
    $null = Wait-Meter 'a live response from Codex' {
        (Get-MeterControl Refresh) -and ((Get-MeterControl Status).Current.Name -match '\d+:\d+.*已更新')
    } 20
    $button = $badge.FindFirst([TreeScope]::Descendants, [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, 'Surface'))
    $lines = [regex]::Matches($button.Current.Name, '\d+(?:[.,]\d)?%').Count
    $rows = Get-MeterPercentageCount $panel
    if (!$lines -or !$rows) { throw 'Missing remaining quota percentages.' }
    $bar = [MeterProbe]::FindWindowEx(0, 0, 'Shell_TrayWnd', $null)
    $tray = [MeterProbe]::Bounds([MeterProbe]::FindWindowEx($bar, 0, 'TrayNotifyWnd', $null))
    $box = [MeterProbe]::Bounds($indicator)
    $gap = $tray.Left - $box.Right
    if ($gap -lt 0 -or $gap -gt 15 * [MeterProbe]::GetDpiForWindow($bar) / 96 -or
        $box.Top -lt $tray.Top -or $box.Bottom -gt $tray.Bottom) { throw "Badge misaligned ($gap px)." }
    "PASS taskbar gap $gap px, badge percentages $lines, live detail percentages $rows."

    foreach ($name in 'Settings', 'Back') {
        $button = Wait-Meter $name { Get-MeterControl $name }
        $button.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
    $null = Wait-Meter 'restored details' { Get-MeterControl Settings }
    'PASS settings and back.'
    $toggle = $button.GetCurrentPattern([InvokePattern]::Pattern)
    $toggle.Invoke()
    $null = Wait-Meter 'hidden details' { ![MeterProbe]::Visible($app.Id, 'TOKENER 详情') }
    $toggle.Invoke()
    $null = Wait-Meter 'reopened details' { [MeterProbe]::Visible($app.Id, 'TOKENER 详情') }
    'PASS taskbar button closes and reopens details.'
} finally {
    [void][MeterProbe]::SetThreadDpiAwarenessContext($previous)
    if ($app -and !$app.HasExited) {
        Start-Process -FilePath $Exe -ArgumentList /exit -WindowStyle Hidden -Wait
        if (!$app.WaitForExit(5000)) { throw 'Meter did not exit.' }
        'PASS clean exit.'
    }
}
