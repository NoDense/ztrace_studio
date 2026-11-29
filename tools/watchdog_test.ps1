param(
    [string]$Exe = "D:\ztrace_studio\src\ZTraceStudio\bin\Debug\net48\ZTraceStudio.exe",
    [string]$Out = "D:\ztrace_studio\ui_watchdog.png"
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class W32 {
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

$p = Start-Process -FilePath $Exe -ArgumentList "--live" -PassThru
Start-Sleep -Seconds 10
Write-Output ("openocd before kill: " + ((Get-Process openocd -ErrorAction SilentlyContinue) -ne $null))
Get-Process openocd -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output "openocd killed"
Start-Sleep -Seconds 18

$p.Refresh()
if ($p.HasExited) { throw "app exited" }
$h = $p.MainWindowHandle
$r = New-Object W32+RECT
[W32]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left
$hgt = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap $w, $hgt
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[W32]::PrintWindow($h, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()

Write-Output ("openocd after restart: " + ((Get-Process openocd -ErrorAction SilentlyContinue) -ne $null))
Write-Output ("title: " + $p.MainWindowTitle)
