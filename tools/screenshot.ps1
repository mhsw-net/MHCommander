# DPI-aware screenshot of a top-level window, PrintWindow based so it works on a locked desktop.
# Usage: screenshot.ps1 -Out file.png [-Title 'MHCommander'] [-ProcId 123] [-Handle 0x1234] [-Screen]
param(
    [string]$Out,
    [string]$Title = '',
    [int]$ProcId = 0,
    [switch]$Screen,   # copy the screen area instead of PrintWindow - picks up popups
    [int64]$Handle = 0 # a known window handle - skips the search
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Native {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
[void][Native]::SetProcessDpiAwarenessContext([IntPtr](-4))   # per monitor v2

$found = [IntPtr]::Zero
$cb = [Native+EnumProc]{
    param($h, $l)
    if (-not [Native]::IsWindowVisible($h)) { return $true }
    $n = [Native]::GetWindowTextLength($h)
    if ($n -eq 0) { return $true }
    $sb = New-Object System.Text.StringBuilder ($n + 1)
    [void][Native]::GetWindowText($h, $sb, $n + 1)
    $text = $sb.ToString()
    $pidOut = 0
    [void][Native]::GetWindowThreadProcessId($h, [ref]$pidOut)
    if ($ProcId -ne 0 -and $pidOut -ne $ProcId) { return $true }
    if ($Title -ne '' -and -not $text.StartsWith($Title)) { return $true }
    $script:found = $h
    return $false
}
if ($Handle -ne 0) { $found = [IntPtr]$Handle } else { [void][Native]::EnumWindows($cb, [IntPtr]::Zero) }
if ($found -eq [IntPtr]::Zero) { throw "window not found" }

if (-not $Screen) { [void][Native]::SetForegroundWindow($found); Start-Sleep -Milliseconds 300 }
$r = New-Object Native+RECT
[void][Native]::GetWindowRect($found, [ref]$r)
$w = $r.R - $r.L; $h = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$ok = $false
if (-not $Screen) {
    $dc = $g.GetHdc()
    $ok = [Native]::PrintWindow($found, $dc, 2)   # PW_RENDERFULLCONTENT
    $g.ReleaseHdc($dc)
}
if (-not $ok) {
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size $w, $h))
}
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"saved $Out ($w x $h)"
