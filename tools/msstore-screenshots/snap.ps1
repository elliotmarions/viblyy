param([string]$Out, [string]$Title = "Viblyy", [int]$Height = 0, [switch]$Smallest)
# Captures one top-level window, frame included, with PrintWindow(PW_RENDERFULLCONTENT),
# cropped to the frame Windows draws. -Height sets the window's height first, as a person
# would by dragging its edge. -Smallest takes the smallest window with the title, for the
# flyout, which shows beside the window and has the same title (flyout.ps1). Used for the
# Microsoft Store screenshots; see compose.sh.
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class Snap {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public static IntPtr Find(string title, bool smallest) {
    IntPtr found = IntPtr.Zero; long best = long.MaxValue;
    EnumWindows((h, l) => { var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
      if (IsWindowVisible(h) && sb.ToString() == title) {
        if (!smallest) { found = h; return false; }
        RECT r; GetWindowRect(h, out r); long a = (long)(r.R - r.L) * (r.B - r.T);
        if (a > 0 && a < best) { best = a; found = h; } }
      return true; }, IntPtr.Zero);
    return found;
  }
}
"@
[void][Snap]::SetProcessDpiAwarenessContext([IntPtr](-4))
$h = [Snap]::Find($Title, [bool]$Smallest)
if ($h -eq [IntPtr]::Zero) { Write-Error "no window '$Title'"; exit 1 }
$r = New-Object Snap+RECT
[void][Snap]::GetWindowRect($h, [ref]$r)
if ($Height -gt 0) { [void][Snap]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, ($r.R - $r.L), $Height, 0x16); Start-Sleep -Milliseconds 600; [void][Snap]::GetWindowRect($h, [ref]$r) }
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc()
[void][Snap]::PrintWindow($h, $dc, 2)
$g.ReleaseHdc($dc); $g.Dispose()
# Crop the invisible resize border to the frame Windows actually draws.
$f = New-Object Snap+RECT
[void][Snap]::DwmGetWindowAttribute($h, 9, [ref]$f, 16)
$crop = New-Object System.Drawing.Rectangle ($f.L - $r.L), ($f.T - $r.T), ($f.R - $f.L), ($f.B - $f.T)
$bmp = $bmp.Clone($crop, $bmp.PixelFormat)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
"saved $Out $($bmp.Width)x$($bmp.Height)"
