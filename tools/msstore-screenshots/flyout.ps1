param([string]$Out, [string]$Exe = (Join-Path $env:USERPROFILE 'Viblyy\viblyy.exe'))
# Opens the flyout of the running app and captures it (snap.ps1 -Smallest). `viblyy flyout`
# alone is not enough: Windows keeps the focus where it was, the flyout loses it at once and
# hides. An Alt key press first lets it take the focus; and since the flyout is a toggle,
# this asks again until a window of the flyout's width shows.
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class Fly {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public static int Narrowest() {
    int w = int.MaxValue;
    EnumWindows((h, l) => { var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
      if (IsWindowVisible(h) && sb.ToString() == "Viblyy") { RECT r; GetWindowRect(h, out r); w = Math.Min(w, r.R - r.L); }
      return true; }, IntPtr.Zero);
    return w;
  }
}
"@
# The flyout is 368 wide at 100 %; the window is 1120 and more.
foreach ($try in 1..4) {
  if ([Fly]::Narrowest() -lt 700) { break }
  [Fly]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [Fly]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
  & $Exe flyout
  Start-Sleep -Milliseconds 1200
}
& (Join-Path $PSScriptRoot 'snap.ps1') -Out $Out -Smallest
