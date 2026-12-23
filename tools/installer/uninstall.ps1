<#
.SYNOPSIS
    VRCFT-PicoSpacePro v1.5.2 Windows Uninstaller & Rollback Tool
    PICO Space Pro 专版模块卸载与旧 PICO 模块回滚脚本
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$RestoreBackup,
    [switch]$RemoveConfig
)

$ErrorActionPreference = "Stop"

try {
    [Console]::InputEncoding  = New-Object System.Text.UTF8Encoding($false)
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
} catch { }

$ModuleId = "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812"
$AppData = $env:APPDATA
if ([string]::IsNullOrWhiteSpace($AppData)) {
    throw "APPDATA environment variable is not set."
}

$VrcftAppData = Join-Path $AppData "VRCFaceTracking"
$CustomLibsDir = Join-Path $VrcftAppData "CustomLibs"
$TargetModuleDir = Join-Path $CustomLibsDir $ModuleId
$LiveConfigPath = Join-Path $VrcftAppData "PicoSpaceProConfig.json"
$BackupRoot = Join-Path $VrcftAppData "Backup"

function Read-YesNo {
    param([string]$Prompt, [bool]$DefaultYes = $true)
    if ($Force) { return $DefaultYes }
    $hint = if ($DefaultYes) { "[Y/n]" } else { "[y/N]" }
    while ($true) {
        $ans = Read-Host "$Prompt $hint"
        if ([string]::IsNullOrWhiteSpace($ans)) { return $DefaultYes }
        $t = $ans.Trim().ToLowerInvariant()
        if ($t -eq "y" -or $t -eq "yes") { return $true }
        if ($t -eq "n" -or $t -eq "no") { return $false }
        Write-Host "  Please enter Y or N / 请输入 Y 或 N" -ForegroundColor DarkYellow
    }
}

try {
    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host "  VRCFT-PicoSpacePro - Uninstaller & Rollback" -ForegroundColor Cyan
    Write-Host "  PICO Space Pro 模块卸载与旧模块回滚工具" -ForegroundColor Cyan
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host ""

    # 1. Stop VRCFaceTracking if running
    $procNames = @("VRCFaceTracking", "VRCFaceTracking.ModuleProcess")
    $running = @()
    foreach ($name in $procNames) {
        $found = Get-Process -Name $name -ErrorAction SilentlyContinue
        if ($found) { $running += $found }
    }

    if ($running.Count -gt 0) {
        Write-Host "  [!!] 检测到正在运行 VRCFaceTracking / Running VRCFaceTracking detected." -ForegroundColor DarkYellow
        if (-not (Read-YesNo -Prompt "  是否关闭 VRCFaceTracking 以完成卸载？/ Close VRCFaceTracking now?" -DefaultYes $true)) {
            throw "卸载已取消 / Cancelled by user."
        }
        foreach ($p in $running) {
            try { if (-not $p.HasExited) { $null = $p.CloseMainWindow() } } catch { }
        }
        Start-Sleep -Milliseconds 1200
        foreach ($name in $procNames) {
            $still = Get-Process -Name $name -ErrorAction SilentlyContinue
            if ($still) {
                foreach ($p in $still) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
            }
        }
        Start-Sleep -Milliseconds 600
    }

    # 2. Remove VRCFT-PicoSpacePro module folder
    if (Test-Path $TargetModuleDir) {
        Remove-Item -Path $TargetModuleDir -Recurse -Force
        Write-Host "  [OK] 已移除模块目录 / Removed module folder: $TargetModuleDir" -ForegroundColor Green
    } else {
        Write-Host "  [..] 模块目录不存在，无需删除 / Module folder not present." -ForegroundColor Gray
    }

    # 3. Optionally restore the most recent backed-up old PICO module
    $restoredFrom = $null
    if (Test-Path $BackupRoot) {
        $latestBackup = Get-ChildItem -Path $BackupRoot -Directory -Filter "ReplacedPicoModules_*" -ErrorAction SilentlyContinue |
            Sort-Object -Property Name -Descending |
            Select-Object -First 1

        if ($latestBackup) {
            $subDirs = Get-ChildItem -Path $latestBackup.FullName -Directory -ErrorAction SilentlyContinue
            if ($subDirs -and $subDirs.Count -gt 0) {
                Write-Host ""
                Write-Host "  发现最近一次旧 PICO 模块备份 / Found latest backup: $($latestBackup.FullName)" -ForegroundColor Yellow
                $doRestore = $RestoreBackup -or (Read-YesNo -Prompt "  是否将备份的旧 PICO 模块恢复回 CustomLibs？/ Restore backed-up PICO module(s)?" -DefaultYes $true)
                if ($doRestore) {
                    New-Item -ItemType Directory -Path $CustomLibsDir -Force | Out-Null
                    foreach ($sd in $subDirs) {
                        $dest = Join-Path $CustomLibsDir $sd.Name
                        if (Test-Path $dest) {
                            Remove-Item -Path $dest -Recurse -Force
                        }
                        Move-Item -Path $sd.FullName -Destination $dest -Force
                        Write-Host "  [OK] 已恢复 / Restored: $($sd.Name) -> $dest" -ForegroundColor Green
                    }
                    $restoredFrom = $latestBackup.FullName
                }
            }
        }
    }

    # 4. Preserve live user config unless requested
    if (Test-Path $LiveConfigPath) {
        $delCfg = $RemoveConfig
        if (-not $delCfg -and (-not $Force)) {
            $delCfg = Read-YesNo -Prompt "  是否同时删除个人配置文件 PicoSpaceProConfig.json？（默认保留）/ Also delete PicoSpaceProConfig.json?" -DefaultYes $false
        }
        if ($delCfg) {
            Remove-Item -Path $LiveConfigPath -Force
            Write-Host "  [OK] 已删除配置文件 / Deleted config: $LiveConfigPath" -ForegroundColor Green
        } else {
            Write-Host "  [OK] 已保留个人配置文件 / Preserved user config: $LiveConfigPath" -ForegroundColor Green
        }
    }

    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Green
    Write-Host "  卸载与回滚完成 / Uninstall & Rollback Complete" -ForegroundColor Green
    Write-Host "==================================================================" -ForegroundColor Green
    if ($restoredFrom) {
        Write-Host "  已恢复备份来源 / Restored From: $restoredFrom" -ForegroundColor White
    }
    Write-Host ""
} catch {
    Write-Host ""
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
