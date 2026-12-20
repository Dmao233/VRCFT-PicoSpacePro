@echo off
chcp 65001 >nul
setlocal
title VRCFT-PicoSpacePro - Calibration Capture Tool

echo ==================================================================
echo   VRCFT-PicoSpacePro - 10-Stage Calibration Capture Tool
echo   PICO Space Pro 10 步标准表情采样工具 (用于个人校准 / 社区贡献)
echo ==================================================================
echo.
echo [注意 / Notice]
echo   1. 请先关闭 VRCFaceTracking 以释放 UDP 29765 端口。
echo      Please close VRCFaceTracking first so UDP 29765 is free.
echo   2. 请确保已连接 PICO Space Pro 并已启动 SteamVR。
echo      Make sure PICO Space Pro is connected and SteamVR is running.
echo   3. 仅记录数值表情权重与脱敏时间戳，绝不含图像、视频、音频或 IP。
echo      Records ONLY numeric blendshape weights and sanitized timing (NO images/audio/IP).
echo.

where python >nul 2>nul
if %ERRORLEVEL% EQU 0 (
    set "PY_CMD=python"
) else (
    where py >nul 2>nul
    if %ERRORLEVEL% EQU 0 (
        set "PY_CMD=py -3"
    ) else (
        echo [ERROR] 未检测到 Python 3，请先从 https://www.python.org/downloads/ 安装 Python 3。
        echo         Python 3 not found. Please install Python 3 first.
        echo.
        pause
        exit /b 1
    )
)

set "PROBE_PY=%~dp0psp_face_probe.py"
if not exist "%PROBE_PY%" (
    set "PROBE_PY=%~dp0..\psp_face_probe.py"
)

if not exist "%PROBE_PY%" (
    echo [ERROR] 找不到 psp_face_probe.py / Could not find psp_face_probe.py.
    pause
    exit /b 1
)

set "OUT_DIR=%~dp0captures"
%PY_CMD% "%PROBE_PY%" sample --out "%OUT_DIR%"
set EXIT_CODE=%ERRORLEVEL%
echo.
if %EXIT_CODE% EQU 0 (
    echo 输出目录 / Output folder: %OUT_DIR%
) else (
    echo [采样未完成，退出码 / Exited with code %EXIT_CODE%]
)
pause
exit /b %EXIT_CODE%
