@echo off
chcp 65001 >nul
setlocal
title VRCFT-PicoSpacePro v1.2.0 - Calibration Collector

set "PS_SCRIPT=%~dp0Sample_For_Calibration.ps1"
if not exist "%PS_SCRIPT%" (
    set "PS_SCRIPT=%~dp0..\calibration\Sample_For_Calibration.ps1"
)

if not exist "%PS_SCRIPT%" (
    echo [ERROR] 找不到 Sample_For_Calibration.ps1 / Could not find Sample_For_Calibration.ps1.
    echo         请先将整个压缩包完整解压后再运行。
    echo         Please extract the entire ZIP archive before running.
    echo.
    pause
    exit /b 1
)

set "OUT_DIR=%~dp0captures"
echo Launching VRCFT-PicoSpacePro Calibration Collector GUI...
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "%PS_SCRIPT%" -OutDir "%OUT_DIR%"
set "EXIT_CODE=%ERRORLEVEL%"

if not "%EXIT_CODE%"=="0" (
    echo.
    echo [ERROR] 校准采样器异常退出，退出码 / Collector exited with code %EXIT_CODE%.
    pause
    exit /b %EXIT_CODE%
)

exit /b 0
