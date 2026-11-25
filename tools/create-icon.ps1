param([string]$OutputPath="assets\F1ower.ico")
$ErrorActionPreference="Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition 'using System;using System.Runtime.InteropServices;public static class IconNative{[DllImport("user32.dll")]public static extern bool DestroyIcon(IntPtr handle);}'
New-Item -ItemType Directory -Force (Split-Path $OutputPath) | Out-Null
$bitmap=New-Object System.Drawing.Bitmap 256,256
$g=[System.Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.ColorTranslator]::FromHtml("#102125"))
$petal=New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#A4E6C4"))
$center=New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#F2D48E"))
$g.FillEllipse($petal,89,35,78,120);$g.FillEllipse($petal,35,89,120,78);$g.FillEllipse($petal,89,101,78,120);$g.FillEllipse($petal,101,89,120,78);$g.FillEllipse($center,100,100,56,56)
$handle=$bitmap.GetHicon()
$icon=[System.Drawing.Icon]::FromHandle($handle)
$stream=[System.IO.File]::Create((Join-Path (Get-Location) $OutputPath))
try{$icon.Save($stream)}finally{$stream.Dispose();$icon.Dispose();[IconNative]::DestroyIcon($handle)|Out-Null;$g.Dispose();$bitmap.Dispose();$petal.Dispose();$center.Dispose()}
