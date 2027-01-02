$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$WinSrcDir = Join-Path $RootDir "Windows"
$TestSrc = Join-Path $RootDir "tests\WindowsTests.cs"
$OutDir = Join-Path $RootDir "build\tests"
$OutExe = Join-Path $OutDir "WindowsTests.exe"

$FrameworkDir = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$CscExe = Join-Path $FrameworkDir "csc.exe"
$WpfDir = Join-Path $FrameworkDir "WPF"

if (-not (Test-Path $CscExe)) {
    throw "Built-in .NET Framework 4.x compiler (csc.exe) not found at: $CscExe"
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$Sources = @(
    (Join-Path $WinSrcDir "AssemblyInfo.cs"),
    (Join-Path $WinSrcDir "Models.cs"),
    (Join-Path $WinSrcDir "Win32Interop.cs"),
    (Join-Path $WinSrcDir "CompanionDiscovery.cs"),
    (Join-Path $WinSrcDir "Services.cs"),
    (Join-Path $WinSrcDir "ProxyBridgeController.cs"),
    $TestSrc
)

$CscArgs = @(
    "/nologo",
    "/target:exe",
    "/platform:x64",
    "/utf8output",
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
    throw "Windows test compilation failed with exit code $LASTEXITCODE"
}

& $OutExe
$exitCode = $LASTEXITCODE
Remove-Item -Force $OutExe -ErrorAction SilentlyContinue
if ($exitCode -ne 0) {
    exit $exitCode
}
