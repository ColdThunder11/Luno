# Captures the window whose title is given to a PNG, from the window's own
# content: whatever covers it on screen, and without bringing it to the front.
param([string]$Out = "shot.png", [string]$Title = "Luno spike")
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Shot {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
[void][Shot]::SetProcessDPIAware()
# PowerShell turns $null into an empty string for a string parameter: pass a real null.
$hwnd = [Shot]::FindWindowW([NullString]::Value, $Title)
if ($hwnd -eq [IntPtr]::Zero) { Write-Output "no window titled '$Title'"; exit 1 }
$r = New-Object Shot+RECT
[void][Shot]::GetWindowRect($hwnd, [ref]$r)
$w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
if ($w -le 0 -or $h -le 0) { Write-Output "empty rectangle"; exit 1 }
$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
# PW_RENDERFULLCONTENT (2): the whole content, as DWM composes it.
$ok = [Shot]::PrintWindow($hwnd, $hdc, 2)
$g.ReleaseHdc($hdc)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
Write-Output "PrintWindow ${w}x${h} ok=$ok -> $Out"
