@echo off
chcp 65001 >nul
setlocal
title VRCFT-PicoSpacePro One-Click Installer
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
set EXIT_CODE=%ERRORLEVEL%
echo.
if %EXIT_CODE% NEQ 0 (
    echo [Installer exited with code %EXIT_CODE%]
)
pause
exit /b %EXIT_CODE%
