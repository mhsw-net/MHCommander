# Helpers for driving MHCommander in a test, with the desktop locked or not.
#
# Dot-source it from a scenario script, then call the helpers:
#
#   . "$PSScriptRoot\..\tools\ui-drive.ps1"
#   Start-App (Join-Path $env:TEMP 'mhc-test')     # working directory = left panel
#   Chars 'd'; Key 'ENTER'                          # quick search, then Enter
#   Key 'S' -Ctrl; Chars '*.cs'; Key 'ENTER'        # Ctrl+S filter
#   Shot 'filter.png'                               # PrintWindow of the main window
#   Key 'F10' -Shift; ShotPopup 'menu.png'          # the context menu
#   Toggle 'Dark mode'                              # BM_CLICK on a checkbox or button
#   Key 'F10'                                       # quit
#
# Why not SendKeys: on a locked desktop (RDP, LogonUI running) SendKeys and
# SetForegroundWindow do nothing. Posting WM_KEYDOWN / WM_CHAR straight to the focused
# control works anywhere; the modifier keys are set in the keyboard state of the
# application's input queue (AttachThreadInput + SetKeyboardState) for the duration of
# the press, which is what WinForms reads through GetKeyState.
#
# PostMessage is declared Unicode on purpose - the ANSI entry point truncates a WM_CHAR
# with an accented letter to one byte. A scenario with Czech text in it must be saved
# as UTF-8 *with* a BOM, or PowerShell 5.1 reads the literals as ANSI.

$script:Exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\MHCommander.exe'
$script:Ini = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\MHCommander.ini'
$script:ShotDir = Join-Path $env:TEMP 'mhc-shots'
$script:Screenshot = Join-Path $PSScriptRoot 'screenshot.ps1'

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class MhcIn {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool GetKeyboardState(byte[] s);
    [DllImport("user32.dll")] public static extern bool SetKeyboardState(byte[] s);
    [DllImport("user32.dll")] public static extern IntPtr GetFocus();
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
}
"@
[void][MhcIn]::SetProcessDpiAwarenessContext([IntPtr](-4))

$script:VK = @{
    ENTER = 0x0D; ESC = 0x1B; SPACE = 0x20; PGUP = 0x21; PGDN = 0x22; END = 0x23; HOME = 0x24
    LEFT = 0x25; UP = 0x26; RIGHT = 0x27; DOWN = 0x28; INS = 0x2D; DEL = 0x2E; TAB = 0x09; BACK = 0x08
    F1 = 0x70; F2 = 0x71; F3 = 0x72; F4 = 0x73; F5 = 0x74; F6 = 0x75; F7 = 0x76; F8 = 0x77; F9 = 0x78; F10 = 0x79
    ADD = 0x6B; SUB = 0x6D; MUL = 0x6A; APPS = 0x5D
}

$script:App = $null

function Start-App([string]$WorkingDirectory = $env:TEMP, [switch]$KeepIni) {
    # a clean start, except that the first-run Start menu question would block every test
    if (-not $KeepIni) { [IO.File]::WriteAllText($script:Ini, "StartMenuOffered=1`r`n") }
    New-Item -ItemType Directory -Force $script:ShotDir | Out-Null
    $script:App = Start-Process $script:Exe -WorkingDirectory $WorkingDirectory -PassThru
    Start-Sleep -Seconds 3
    $script:App.Refresh()
}

function Get-AppThread {
    $pidOut = [uint32]0
    return [MhcIn]::GetWindowThreadProcessId($script:App.MainWindowHandle, [ref]$pidOut)
}

# One key press. Name is a VK table entry (ENTER, F3, PGDN ...) or a single character.
function Key([string]$Name, [switch]$Ctrl, [switch]$Shift, [switch]$Alt, [int]$Ms = 350) {
    $vk = if ($script:VK.ContainsKey($Name)) { $script:VK[$Name] } else { [int][char]$Name.ToUpperInvariant() }
    $tid = Get-AppThread
    $me = [MhcIn]::GetCurrentThreadId()
    [void][MhcIn]::AttachThreadInput($me, $tid, $true)
    try {
        $h = [MhcIn]::GetFocus()
        if ($h -eq [IntPtr]::Zero) { $h = $script:App.MainWindowHandle }
        $state = New-Object byte[] 256
        [void][MhcIn]::GetKeyboardState($state)
        $saved = $state.Clone()
        if ($Ctrl) { $state[0x11] = 0x80; $state[0xA2] = 0x80 }
        if ($Shift) { $state[0x10] = 0x80; $state[0xA0] = 0x80 }
        if ($Alt) { $state[0x12] = 0x80; $state[0xA4] = 0x80 }
        [void][MhcIn]::SetKeyboardState($state)
        $down = if ($Alt) { 0x0104 } else { 0x0100 }    # WM_SYSKEYDOWN when Alt is held
        $up = if ($Alt) { 0x0105 } else { 0x0101 }
        $lp = if ($Alt) { [IntPtr](1 -bor 0x20000000) } else { [IntPtr]1 }
        [void][MhcIn]::PostMessage($h, $down, [IntPtr]$vk, $lp)
        [void][MhcIn]::PostMessage($h, $up, [IntPtr]$vk, [IntPtr]((1 -bor 0xC0000000) -band 0xFFFFFFFF))
        Start-Sleep -Milliseconds $Ms
        [void][MhcIn]::SetKeyboardState($saved)
    }
    finally { [void][MhcIn]::AttachThreadInput($me, $tid, $false) }
}

# Plain text into whatever has the focus - the list's quick search, a text box.
function Chars([string]$Text, [int]$Ms = 300) {
    $tid = Get-AppThread
    $me = [MhcIn]::GetCurrentThreadId()
    [void][MhcIn]::AttachThreadInput($me, $tid, $true)
    $h = [MhcIn]::GetFocus()
    [void][MhcIn]::AttachThreadInput($me, $tid, $false)
    foreach ($c in $Text.ToCharArray()) { [void][MhcIn]::PostMessage($h, 0x0102, [IntPtr][int]$c, [IntPtr]1) }   # WM_CHAR
    Start-Sleep -Milliseconds $Ms
}

function Shot([string]$Name, [string]$Title = 'MHCommander') {
    & $script:Screenshot -Out (Join-Path $script:ShotDir $Name) -Title $Title | Out-Null
    "shot $Name"
}

# The context menu is a top-level window of the process with no title.
function ShotPopup([string]$Name) {
    $script:Found = [IntPtr]::Zero
    $procId = $script:App.Id
    $cb = [MhcIn+EnumProc]{
        param($h, $l)
        if (-not [MhcIn]::IsWindowVisible($h)) { return $true }
        $p = [uint32]0; [void][MhcIn]::GetWindowThreadProcessId($h, [ref]$p)
        if ($p -ne $procId) { return $true }
        if ([MhcIn]::GetWindowTextLength($h) -ne 0) { return $true }
        $sb = New-Object System.Text.StringBuilder 256
        [void][MhcIn]::GetClassName($h, $sb, 256)
        if ($sb.ToString() -notlike 'WindowsForms*') { return $true }
        $script:Found = $h; return $false
    }
    [void][MhcIn]::EnumWindows($cb, [IntPtr]::Zero)
    if ($script:Found -eq [IntPtr]::Zero) { "popup not found"; return }
    & $script:Screenshot -Out (Join-Path $script:ShotDir $Name) -Handle ([int64]$script:Found) | Out-Null
    "shot $Name"
}

# BM_CLICK on a button or checkbox found by its caption.
function Toggle([string]$Caption) {
    $script:Found = [IntPtr]::Zero
    $cb = [MhcIn+EnumProc]{
        param($h, $l)
        $n = [MhcIn]::GetWindowTextLength($h)
        if ($n -eq 0) { return $true }
        $sb = New-Object System.Text.StringBuilder ($n + 1)
        [void][MhcIn]::GetWindowText($h, $sb, $n + 1)
        if ($sb.ToString() -ne $Caption) { return $true }
        $script:Found = $h; return $false
    }
    [void][MhcIn]::EnumChildWindows($script:App.MainWindowHandle, $cb, [IntPtr]::Zero)
    if ($script:Found -eq [IntPtr]::Zero) { throw "control '$Caption' not found" }
    [void][MhcIn]::SendMessage($script:Found, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)   # BM_CLICK
    Start-Sleep -Milliseconds 800
}
