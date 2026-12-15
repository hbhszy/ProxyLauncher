param(
    [switch]$Quiet,
    [switch]$PurgeConfig
)

$ErrorActionPreference = "Stop"

$AppName = "ProxyLauncher"
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$InstallExe = Join-Path $InstallDir "$AppName.exe"
$ShortcutPath = Join-Path ([Environment]::GetFolderPath("Programs")) "$AppName.lnk"
$ConfigDir = Join-Path $env:APPDATA $AppName
$UninstallReg = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
$RunReg = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"

if (Test-Path $InstallExe) {
    $argsList = @("--uninstall")
    if ($Quiet) { $argsList += "--quiet" }
    if ($PurgeConfig) { $argsList += "--purge-config" }
    Write-Host "==> Running built-in ProxyLauncher uninstaller..."
    $proc = Start-Process -FilePath $InstallExe -ArgumentList $argsList -Wait -PassThru
    exit $proc.ExitCode
}

# Fallback cleanup when installed executable was already manually deleted
Write-Host "==> Installed executable not found at $InstallExe; performing fallback cleanup..."

if (-not $Quiet) {
    $ans = Read-Host "Proceed to remove ProxyLauncher shortcuts, registry entries, and autostart task? [y/N]"
    if ($ans -notmatch '^(y|yes)$') {
        Write-Host "Cancelled."
        exit 0
    }
    if (-not $PurgeConfig -and (Test-Path $ConfigDir)) {
        $cfgAns = Read-Host "Also delete user config & logs at $ConfigDir? [y/N]"
        if ($cfgAns -match '^(y|yes)$') {
            $PurgeConfig = $true
        }
    }
}

Get-Process -Name $AppName -ErrorAction SilentlyContinue | ForEach-Object {
    try { $_.Kill() } catch {}
}
Start-Sleep -Milliseconds 300

if (Test-Path $RunReg) {
    Remove-ItemProperty -Path $RunReg -Name $AppName -ErrorAction SilentlyContinue
}

# Remove elevated scheduled task if present
$schCheck = Start-Process -FilePath "schtasks.exe" -ArgumentList "/Query /TN `"$AppName`"" -NoNewWindow -Wait -PassThru
if ($schCheck.ExitCode -eq 0) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )
    if ($isAdmin) {
        Start-Process -FilePath "schtasks.exe" -ArgumentList "/Delete /TN `"$AppName`" /F" -NoNewWindow -Wait | Out-Null
    } else {
        Write-Host "==> Requesting elevation to remove autostart scheduled task..."
        try {
            Start-Process -FilePath "schtasks.exe" -ArgumentList "/Delete /TN `"$AppName`" /F" -Verb RunAs -Wait | Out-Null
        } catch {
            Write-Warning "Could not remove scheduled task '$AppName'. You can run as Administrator: schtasks /Delete /TN ProxyLauncher /F"
        }
    }
}

if (Test-Path $ShortcutPath) {
    Remove-Item -Force $ShortcutPath -ErrorAction SilentlyContinue
}
if (Test-Path $UninstallReg) {
    Remove-Item -Recurse -Force $UninstallReg -ErrorAction SilentlyContinue
}
if (Test-Path $InstallDir) {
    Remove-Item -Recurse -Force $InstallDir -ErrorAction SilentlyContinue
}
if ($PurgeConfig -and (Test-Path $ConfigDir)) {
    Remove-Item -Recurse -Force $ConfigDir -ErrorAction SilentlyContinue
}

Write-Host "ProxyLauncher cleanup complete." -ForegroundColor Green
