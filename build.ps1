$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$DistDir = Join-Path $Root "dist"
$OutExe = Join-Path $DistDir "LumiZero.exe"
$IconPath = Join-Path $DistDir "LumiZero.ico"
$ManifestPath = Join-Path $Root "app.manifest"

if (!(Test-Path $DistDir)) { New-Item -ItemType Directory -Path $DistDir | Out-Null }

# Generate crisp app icon (.ico) using System.Drawing
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Dark rounded-circle badge
$bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 19, 23, 31))
$g.FillEllipse($bgBrush, 2, 2, 60, 60)

# Outer cyan-to-violet brightness arc
$ringPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 56, 189, 248), 5.0)
$ringPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$ringPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($ringPen, 9, 9, 46, 46, -90, 260)

$dimPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 129, 140, 248), 5.0)
$dimPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$dimPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($dimPen, 9, 9, 46, 46, 175, 85)

# Inner luminous sun core
$coreBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 56, 189, 248))
$g.FillEllipse($coreBrush, 22, 22, 20, 20)

# Write valid PNG-embedded .ico file
$pngStream = New-Object System.IO.MemoryStream
$bmp.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $pngStream.ToArray()
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0)   # Reserved
$bw.Write([UInt16]1)   # Type = Icon
$bw.Write([UInt16]1)   # Image count
$bw.Write([Byte]64)    # Width
$bw.Write([Byte]64)    # Height
$bw.Write([Byte]0)     # Color palette
$bw.Write([Byte]0)     # Reserved
$bw.Write([UInt16]1)   # Planes
$bw.Write([UInt16]32)  # BPP
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)  # Offset
$bw.Write($pngBytes)
[System.IO.File]::WriteAllBytes($IconPath, $ms.ToArray())
$bw.Dispose(); $ms.Dispose(); $pngStream.Dispose(); $g.Dispose(); $bmp.Dispose()

# Per-Monitor DPI-Aware v2 manifest so WPF & OSD stay razor-sharp on 125%/150%/200% laptop displays
$manifestXml = @"
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="LumiZero.app"/>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>
    </application>
  </compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    </windowsSettings>
  </application>
</assembly>
"@
[System.IO.File]::WriteAllText($ManifestPath, $manifestXml)

$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fx "csc.exe"
$wpf = Join-Path $fx "WPF"

$sources = Get-ChildItem -Path (Join-Path $Root "src") -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/out:$OutExe",
    "/win32icon:$IconPath",
    "/win32manifest:$ManifestPath",
    "/r:$fx\System.dll",
    "/r:$fx\System.Core.dll",
    "/r:$fx\System.Drawing.dll",
    "/r:$fx\System.Management.dll",
    "/r:$fx\System.Web.Extensions.dll",
    "/r:$fx\System.Windows.Forms.dll",
    "/r:$fx\System.Xaml.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\PresentationFramework.dll"
) + $sources

Write-Host "Compiling LumiZero.exe ($($sources.Count) source files)..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $OutExe
Write-Host "Build succeeded: $($fi.FullName) ($([Math]::Round($fi.Length / 1KB, 1)) KB)"
