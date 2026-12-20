@echo off
chcp 65001 >nul
setlocal
title VRCFT-PicoSpacePro Uninstaller & Rollback
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
set EXIT_CODE=%ERRORLEVEL%
echo.
if %EXIT_CODE% NEQ 0 (
    echo [Uninstaller exited with code %EXIT_CODE%]
)
pause
exit /b %EXIT_CODE%
