param([int]$ProcessId, [string]$Out)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Shot {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
}
'@
[void][Shot]::SetProcessDPIAware()
$h = (Get-Process -Id $ProcessId).MainWindowHandle
$r = New-Object Shot+RECT; [void][Shot]::GetWindowRect($h, [ref]$r)
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
[void][Shot]::PrintWindow($h, $hdc, 2); $g.ReleaseHdc($hdc)
# Sağdan sola (Arapça) pencerelerde PrintWindow görüntüyü aynalar; düzelt.
if (([Shot]::GetWindowLong($h, -20) -band 0x400000) -ne 0) { $bmp.RotateFlip('RotateNoneFlipX') }
$bmp.Save($Out)
"saved $($bmp.Width)x$($bmp.Height)"
