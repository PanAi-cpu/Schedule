# E2E test helpers: synthesize real mouse/keyboard input via SendInput, take screenshots, inspect windows.
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
if (-not ('TpInput' -as [type])) {
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class TpInput {
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Explicit)] public struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public MOUSEINPUT mi; [FieldOffset(8)] public KEYBDINPUT ki; }
  [DllImport("user32.dll", SetLastError=true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int n);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  public static void EnableDpiAware() { try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch {} }
  public static void ForceFg(IntPtr h) {
    IntPtr fg = GetForegroundWindow();
    uint fgT = 0; if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgT);
    uint cur = GetCurrentThreadId();
    bool att = false;
    if (fgT != 0 && fgT != cur) att = AttachThreadInput(cur, fgT, true);
    BringWindowToTop(h); SetForegroundWindow(h);
    if (att) AttachThreadInput(cur, fgT, false);
  }
  public static void MoveAbs(int x, int y) {
    int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
    var inp = new INPUT[1];
    inp[0].type = 0;
    inp[0].mi.dx = (int)Math.Round(x * 65535.0 / (sw - 1));
    inp[0].mi.dy = (int)Math.Round(y * 65535.0 / (sh - 1));
    inp[0].mi.dwFlags = 0x0001 | 0x8000;
    SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
  }
  public static void Key(ushort vk, bool down) {
    var inp = new INPUT[1]; inp[0].type = 1; inp[0].ki.wVk = vk; inp[0].ki.dwFlags = down ? 0u : 2u;
    SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
  }
  public static void Click(bool down) {
    var inp = new INPUT[1]; inp[0].type = 0; inp[0].mi.dwFlags = down ? 2u : 4u;
    SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
  }
  public static void KeyTap(ushort vk, int ms) { Key(vk, true); System.Threading.Thread.Sleep(ms); Key(vk, false); }
  public static void TypeUnicode(string s) {
    foreach (char ch in s) {
      var a = new INPUT[1]; a[0].type = 1; a[0].ki.wVk = 0; a[0].ki.wScan = ch; a[0].ki.dwFlags = 4; SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
      var b = new INPUT[1]; b[0].type = 1; b[0].ki.wVk = 0; b[0].ki.wScan = ch; b[0].ki.dwFlags = 4 | 2; SendInput(1, b, Marshal.SizeOf(typeof(INPUT)));
      System.Threading.Thread.Sleep(10);
    }
  }
  public static string Cls(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
  public static string Txt(IntPtr h) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); return sb.ToString(); }
}
"@
}
[TpInput]::EnableDpiAware()

function Move-Mouse([int]$x, [int]$y) { [TpInput]::MoveAbs($x, $y) }
function Key-Tap([int]$vk, [int]$ms = 25) { [TpInput]::KeyTap([uint16]$vk, $ms) }
function Type-Text([string]$s) { [TpInput]::TypeUnicode($s) }
function Get-ScreenSize() { return @([TpInput]::GetSystemMetrics(0), [TpInput]::GetSystemMetrics(1)) }
function Get-FgInfo() {
  $h = [TpInput]::GetForegroundWindow()
  return @{ hwnd = $h; cls = [TpInput]::Cls($h); title = [TpInput]::Txt($h) }
}
function Get-ProcWindows([int]$procId) {
  $list = New-Object System.Collections.ArrayList
  $cb = [TpInput+EnumProc]{ param($h, $l) $p = 0; [void][TpInput]::GetWindowThreadProcessId($h, [ref]$p); if ($p -eq $procId) { [void]$list.Add($h) }; return $true }
  [void][TpInput]::EnumWindows($cb, [IntPtr]::Zero)
  return $list
}
function Get-VisibleWindow([int]$procId) {
  foreach ($h in (Get-ProcWindows $procId)) {
    if ([TpInput]::IsWindowVisible($h)) {
      $r = New-Object TpInput+RECT
      [void][TpInput]::GetWindowRect($h, [ref]$r)
      $cls = [TpInput]::Cls($h)
      if ($r.R - $r.L -gt 150 -and $r.B - $r.T -gt 100) { return @{ hwnd = $h; l = $r.L; t = $r.T; r = $r.R; b = $r.B; cls = $cls; title = [TpInput]::Txt($h) } }
    }
  }
  return $null
}
function Screenshot([string]$path, [int]$x, [int]$y, [int]$w, [int]$h) {
  $bmp = New-Object System.Drawing.Bitmap($w, $h)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
  $g.Dispose(); $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
function Click-At([int]$x, [int]$y) {
  Move-Mouse $x $y
  Start-Sleep -Milliseconds 70
  [TpInput]::MoveAbs($x, $y)
  Start-Sleep -Milliseconds 30
  [TpInput]::Click($true)
  Start-Sleep -Milliseconds 45
  [TpInput]::Click($false)
}
# Wait while pumping WinForms messages so the test host window stays responsive (not ghosted by DWM)
function Wait-Pump([int]$ms) {
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  while ($sw.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 8 }
}
