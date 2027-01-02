param(
    [switch]$NoInstall,
    [switch]$NoLaunch,
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppName = "ProxyLauncher"
$BuildDir = Join-Path $RootDir "build"
$WinSrcDir = Join-Path $RootDir "Windows"
$OutExe = Join-Path $BuildDir "$AppName.exe"
$IconPath = Join-Path $BuildDir "AppIcon.ico"
$ManifestPath = Join-Path $WinSrcDir "app.manifest"
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$InstallExe = Join-Path $InstallDir "$AppName.exe"

Write-Host "==> Checking Windows build environment..."
$FrameworkDir = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$CscExe = Join-Path $FrameworkDir "csc.exe"
$WpfDir = Join-Path $FrameworkDir "WPF"

if (-not (Test-Path $CscExe)) {
    throw "Built-in .NET Framework 4.x compiler (csc.exe) not found at: $CscExe"
}

Write-Host "==> Cleaning build directory..."
if (Test-Path $BuildDir) {
    Remove-Item -Recurse -Force $BuildDir
}
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

Write-Host "==> Generating application icon (AppIcon.ico)..."
Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([System.Drawing.RectangleF]$rect, [float]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = [float]($size * 0.08)
    $card = New-Object System.Drawing.RectangleF($inset, $inset, [float]($size - $inset * 2), [float]($size - $inset * 2))
    $radius = [float]($size * 0.22)
    $cardPath = New-RoundedRectPath $card $radius

    $cStart = [System.Drawing.Color]::FromArgb(255, 26, 133, 245)
    $cEnd = [System.Drawing.Color]::FromArgb(255, 41, 69, 199)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($card, $cStart, $cEnd, 55.0)
    $g.FillPath($grad, $cardPath)

    $strokeWidth = [Math]::Max(1.0, $size * 0.018)
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(56, 255, 255, 255), [float]$strokeWidth)
    $g.DrawPath($borderPen, $cardPath)

    # Centered network globe glyph
    $globeDiam = [float]($size * 0.50)
    $gx = [float](($size - $globeDiam) / 2.0)
    $gy = [float](($size - $globeDiam) / 2.0)
    $gw = [Math]::Max(1.2, $size * 0.052)
    $whitePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [float]$gw)
    $g.DrawEllipse($whitePen, $gx, $gy, $globeDiam, $globeDiam)
    $meridianW = [float]($globeDiam * 0.48)
    $g.DrawEllipse($whitePen, [float](($size - $meridianW) / 2.0), $gy, $meridianW, $globeDiam)
    $midY = [float]($size / 2.0)
    $g.DrawLine($whitePen, $gx, $midY, [float]($gx + $globeDiam), $midY)
    $latOffset = [float]($globeDiam * 0.24)
    $latChord = [float]($globeDiam * 0.87)
    $latX = [float](($size - $latChord) / 2.0)
    $g.DrawLine($whitePen, $latX, [float]($midY - $latOffset), [float]($latX + $latChord), [float]($midY - $latOffset))
    $g.DrawLine($whitePen, $latX, [float]($midY + $latOffset), [float]($latX + $latChord), [float]($midY + $latOffset))

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $ms.Dispose()
    $whitePen.Dispose()
    $borderPen.Dispose()
    $grad.Dispose()
    $cardPath.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    return ,$bytes
}

$iconSizes = @(16, 32, 48, 64, 128, 256)
$pngList = @()
foreach ($sz in $iconSizes) {
    $pngList += ,(Render-IconPngBytes $sz)
}

# Write multi-resolution PNG-encoded ICO file
$icoStream = New-Object System.IO.FileStream($IconPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($icoStream)
$bw.Write([UInt16]0)                   # Reserved
$bw.Write([UInt16]1)                   # Type: Icon
$bw.Write([UInt16]$iconSizes.Count)    # Count

$offset = 6 + (16 * $iconSizes.Count)
for ($i = 0; $i -lt $iconSizes.Count; $i++) {
    $sz = $iconSizes[$i]
    $data = $pngList[$i]
    $dimByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($dimByte)                # Width
    $bw.Write($dimByte)                # Height
    $bw.Write([byte]0)                 # Color palette
    $bw.Write([byte]0)                 # Reserved
    $bw.Write([UInt16]1)               # Planes
    $bw.Write([UInt16]32)              # BPP
    $bw.Write([UInt32]$data.Length)    # Data size
    $bw.Write([UInt32]$offset)         # Data offset
    $offset += $data.Length
}
for ($i = 0; $i -lt $pngList.Count; $i++) {
    $bw.Write($pngList[$i])
}
$bw.Flush()
$bw.Dispose()
$icoStream.Dispose()

$AssemblyInfoFile = Join-Path $WinSrcDir "AssemblyInfo.cs"
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $cleanVer = $Version.Trim().TrimStart('v', 'V')
    if ($cleanVer -match '^\d+\.\d+\.\d+(\.\d+)?$') {
        $fourPart = if ($cleanVer.Split('.').Count -eq 3) { "$cleanVer.0" } else { $cleanVer }
        $genAsm = Join-Path $BuildDir "AssemblyInfo.generated.cs"
        $asmContent = (Get-Content -Raw -Path $AssemblyInfoFile) `
            -replace 'AssemblyVersion\("[^"]+"\)', "AssemblyVersion(`"$fourPart`")" `
            -replace 'AssemblyFileVersion\("[^"]+"\)', "AssemblyFileVersion(`"$fourPart`")"
        [System.IO.File]::WriteAllText($genAsm, $asmContent, (New-Object System.Text.UTF8Encoding($false)))
        $AssemblyInfoFile = $genAsm
    } else {
        Write-Warning "Ignoring invalid -Version format '$Version' (expected e.g. 1.2.1)"
    }
}

Write-Host "==> Compiling Windows C# WPF binary..."
$Sources = @(
    $AssemblyInfoFile,
    (Join-Path $WinSrcDir "Models.cs"),
    (Join-Path $WinSrcDir "Win32Interop.cs"),
    (Join-Path $WinSrcDir "CompanionDiscovery.cs"),
    (Join-Path $WinSrcDir "Services.cs"),
    (Join-Path $WinSrcDir "ProxyBridgeController.cs"),
    (Join-Path $WinSrcDir "AppViewModel.cs"),
    (Join-Path $WinSrcDir "Views.cs"),
    (Join-Path $WinSrcDir "Program.cs")
)

$CscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/utf8output",
    "/win32icon:$IconPath",
    "/win32manifest:$ManifestPath",
    "/out:$OutExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Web.Extensions.dll",
    "/r:System.Xaml.dll",
    "/r:System.Xml.dll",
    "/r:$(Join-Path $WpfDir 'WindowsBase.dll')",
    "/r:$(Join-Path $WpfDir 'PresentationCore.dll')",
    "/r:$(Join-Path $WpfDir 'PresentationFramework.dll')"
) + $Sources

& $CscExe @CscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$sizeKb = [Math]::Round((Get-Item $OutExe).Length / 1KB, 1)
Write-Host "==> Built $OutExe ($sizeKb KB)"

if (-not $NoInstall) {
    Write-Host "==> Stopping any running instance and installing to $InstallExe..."
    $installArgs = @("--install", "--quiet", "--no-launch")
    $instProc = Start-Process -FilePath $OutExe -ArgumentList $installArgs -Wait -PassThru
    if ($instProc.ExitCode -ne 0) {
        Write-Host ""
        Write-Host "[ERROR] Failed to overwrite $InstallExe." -ForegroundColor Red
        Write-Host "If an older elevated ProxyLauncher is currently running, please right-click its tray icon and choose 'Quit', then re-run this script." -ForegroundColor Yellow
        exit $instProc.ExitCode
    }

    $ShortcutPath = Join-Path ([Environment]::GetFolderPath("Programs")) "$AppName.lnk"
    Write-Host "Installed successfully:" -ForegroundColor Green
    Write-Host "  Binary    : $InstallExe"
    Write-Host "  Shortcut  : $ShortcutPath"
    Write-Host "  Uninstall : Settings -> Apps -> ProxyLauncher (or run uninstall.cmd / uninstall.ps1)"

    if (-not $NoLaunch) {
        Write-Host "==> Launching ProxyLauncher..."
        Start-Process -FilePath $InstallExe -WorkingDirectory $InstallDir
    }
} else {
    Write-Host "Built successfully (no-install): $OutExe"
}
