@echo off
setlocal
cd /d "%~dp0"

echo ============================================
echo   ProxyLauncher - Windows Uninstaller
echo ============================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
set "EXIT_CODE=%ERRORLEVEL%"

echo.
rem Pause only when launched via double-click from Explorer (no CLI args & full path in cmdcmdline)
if "%~1"=="" (
    echo %cmdcmdline% | find /i "%~f0" >nul
    if not errorlevel 1 pause
)

exit /b %EXIT_CODE%
