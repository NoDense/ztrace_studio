param(
    [string]$Exe = "D:\ztrace_studio\src\ZTraceStudio\bin\Debug\net48\ZTraceStudio.exe",
    [string]$Arguments = "",
    [string]$Out = "D:\ztrace_studio\ui_live_test2.png",
    [int]$WaitSeconds = 12,
    [switch]$Attach
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Win32 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

if ($Attach) {
    $p = Get-Process ZTraceStudio -ErrorAction Stop | Select-Object -First 1
    Start-Sleep -Seconds $WaitSeconds
} else {
    if ([string]::IsNullOrWhiteSpace($Arguments)) {
        $p = Start-Process -FilePath $Exe -PassThru
    } else {
        $p = Start-Process -FilePath $Exe -ArgumentList $Arguments -PassThru
    }
    Start-Sleep -Seconds $WaitSeconds
}
$p.Refresh()
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { throw "main window not created" }

[Win32]::ShowWindow($h, 9) | Out-Null
[Win32]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 800

$r = New-Object Win32+RECT
[Win32]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left
$hgt = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap $w, $hgt
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[Win32]::PrintWindow($h, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()

"title=" + $p.MainWindowTitle
"running=" + (-not $p.HasExited)
