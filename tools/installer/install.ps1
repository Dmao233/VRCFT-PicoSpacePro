<#
.SYNOPSIS
    VRCFT-PicoSpacePro v1.1.0 Windows One-Click Installer & Replacement Tool
    PICO Space Pro 专版 VRCFaceTracking 一键安装 / 安全替换脚本 (零外部依赖)
#>
[CmdletBinding()]
param(
    [ValidateSet("auto", "net10.0", "net7.0")]
    [string]$Target = "auto",
    [switch]$Force,
    [switch]$SkipPicoConfig,
    [switch]$OverwriteConfig
)

$ErrorActionPreference = "Stop"

# Ensure UTF-8 console output on Windows PowerShell 5.1+
try {
    [Console]::InputEncoding  = New-Object System.Text.UTF8Encoding($false)
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
} catch { }

$ModuleId = "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812"
$ModuleVersion = "1.1.0"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppData = $env:APPDATA
if ([string]::IsNullOrWhiteSpace($AppData)) {
    throw "APPDATA environment variable is not set."
}

$VrcftAppData = Join-Path $AppData "VRCFaceTracking"
$CustomLibsDir = Join-Path $VrcftAppData "CustomLibs"
$TargetModuleDir = Join-Path $CustomLibsDir $ModuleId
$LiveConfigPath = Join-Path $VrcftAppData "PicoSpaceProConfig.json"
$BackupRoot = Join-Path $VrcftAppData "Backup"
$Timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$ReplacedBackupDir = Join-Path $BackupRoot ("ReplacedPicoModules_" + $Timestamp)

$KnownConflictIds = @(
    "4d885bd8-e97f-4e0d-be40-55c8503e0620", # Pico4SAFT
    "8322e16d-c38b-42f0-8d35-68f27227b442"  # UnifiedPicoModule
)
$KnownConflictDlls = @(
    "Pico4SAFTExtTrackingModule.dll",
    "UnifiedPicoModule.dll"
)

function Write-Banner {
    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host "  VRCFT-PicoSpacePro v$ModuleVersion - Windows One-Click Installer" -ForegroundColor Cyan
    Write-Host "  PICO Space Pro 眼动与面捕模块 · 一键安装与旧模块安全替换" -ForegroundColor Cyan
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host ""
}

function Write-Step {
    param([string]$Index, [string]$Title)
    Write-Host "[$Index] $Title" -ForegroundColor Yellow
}

function Write-Ok {
    param([string]$Msg)
    Write-Host "  [OK] $Msg" -ForegroundColor Green
}

function Write-Info {
    param([string]$Msg)
    Write-Host "  [..] $Msg" -ForegroundColor Gray
}

function Write-Warn {
    param([string]$Msg)
    Write-Host "  [!!] $Msg" -ForegroundColor DarkYellow
}

function Read-YesNo {
    param(
        [string]$Prompt,
        [bool]$DefaultYes = $true
    )
    if ($Force) {
        return $DefaultYes
    }
    $hint = if ($DefaultYes) { "[Y/n]" } else { "[y/N]" }
    while ($true) {
        $ans = Read-Host "$Prompt $hint"
        if ([string]::IsNullOrWhiteSpace($ans)) {
            return $DefaultYes
        }
        $trim = $ans.Trim().ToLowerInvariant()
        if ($trim -eq "y" -or $trim -eq "yes") { return $true }
        if ($trim -eq "n" -or $trim -eq "no") { return $false }
        Write-Host "  Please enter Y or N / 请输入 Y 或 N" -ForegroundColor DarkYellow
    }
}

function Write-Utf8NoBom {
    param([string]$Path, [string]$Content)
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Content, $enc)
}

function Stop-VrcftProcesses {
    Write-Step "1/6" "检查正在运行的 VRCFaceTracking 进程 / Checking running VRCFaceTracking..."
    $procNames = @("VRCFaceTracking", "VRCFaceTracking.ModuleProcess")
    $running = @()
    foreach ($name in $procNames) {
        $found = Get-Process -Name $name -ErrorAction SilentlyContinue
        if ($found) {
            $running += $found
        }
    }

    if ($running.Count -eq 0) {
        Write-Ok "未检测到运行中的 VRCFaceTracking 进程 / No running VRCFaceTracking process."
        return
    }

    $desc = ($running | ForEach-Object { "$($_.ProcessName) (PID $($_.Id))" }) -join ", "
    Write-Warn "检测到正在运行 / Running processes detected: $desc"
    Write-Info "必须先关闭 VRCFaceTracking 才能安全替换 DLL 文件 / VRCFT must be closed to unlock DLL files."

    if (-not (Read-YesNo -Prompt "  是否现在关闭这些进程？/ Close these processes now?" -DefaultYes $true)) {
        throw "安装已取消：请手动关闭 VRCFaceTracking 后重试。/ Cancelled: Please close VRCFaceTracking manually and retry."
    }

    foreach ($p in $running) {
        try {
            if (-not $p.HasExited) {
                $null = $p.CloseMainWindow()
            }
        } catch { }
    }
    Start-Sleep -Milliseconds 1200

    foreach ($name in $procNames) {
        $still = Get-Process -Name $name -ErrorAction SilentlyContinue
        if ($still) {
            foreach ($p in $still) {
                try {
                    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
                } catch { }
            }
        }
    }
    Start-Sleep -Milliseconds 800
    Write-Ok "已关闭 VRCFaceTracking 进程 / VRCFaceTracking processes stopped."
}

function Get-SteamLibraryPaths {
    $libs = New-Object System.Collections.Generic.List[string]
    $steamRoots = @()

    try {
        $reg = Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue
        if ($reg -and -not [string]::IsNullOrWhiteSpace($reg.SteamPath)) {
            $steamRoots += ($reg.SteamPath -replace '/', '\')
        }
    } catch { }

    $steamRoots += @(
        "C:\Program Files (x86)\Steam",
        "C:\Program Files\Steam"
    )

    foreach ($root in ($steamRoots | Select-Object -Unique)) {
        if (-not (Test-Path $root)) { continue }
        if (-not $libs.Contains($root)) { $libs.Add($root) }
        $vdf = Join-Path $root "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            try {
                $content = Get-Content -Path $vdf -Raw -ErrorAction SilentlyContinue
                $matches = [regex]::Matches($content, '"path"\s+"([^"]+)"')
                foreach ($m in $matches) {
                    $libPath = $m.Groups[1].Value -replace '\\\\', '\'
                    if ((Test-Path $libPath) -and (-not $libs.Contains($libPath))) {
                        $libs.Add($libPath)
                    }
                }
            } catch { }
        }
    }
    return $libs
}

function Detect-VrcftTargetFramework {
    $candidates = New-Object System.Collections.Generic.List[string]

    foreach ($lib in (Get-SteamLibraryPaths)) {
        $candidates.Add((Join-Path $lib "steamapps\common\VRCFaceTracking\VRCFaceTracking.runtimeconfig.json"))
    }

    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $candidates.Add((Join-Path $env:LOCALAPPDATA "Programs\VRCFaceTracking\VRCFaceTracking.runtimeconfig.json"))
        $candidates.Add((Join-Path $env:LOCALAPPDATA "VRCFaceTracking\VRCFaceTracking.runtimeconfig.json"))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        $candidates.Add((Join-Path $env:ProgramFiles "VRCFaceTracking\VRCFaceTracking.runtimeconfig.json"))
    }
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        $candidates.Add((Join-Path ${env:ProgramFiles(x86)} "VRCFaceTracking\VRCFaceTracking.runtimeconfig.json"))
    }

    foreach ($cfgPath in ($candidates | Select-Object -Unique)) {
        if (-not (Test-Path $cfgPath)) { continue }
        try {
            $raw = Get-Content -Path $cfgPath -Raw -Encoding UTF8
            $json = $raw | ConvertFrom-Json
            $tfm = $null
            $fwVer = $null

            if ($json.runtimeOptions) {
                if ($json.runtimeOptions.tfm) {
                    $tfm = [string]$json.runtimeOptions.tfm
                }
                if ($json.runtimeOptions.framework -and $json.runtimeOptions.framework.version) {
                    $fwVer = [string]$json.runtimeOptions.framework.version
                } elseif ($json.runtimeOptions.frameworks) {
                    foreach ($fw in $json.runtimeOptions.frameworks) {
                        if ($fw.name -eq "Microsoft.NETCore.App" -and $fw.version) {
                            $fwVer = [string]$fw.version
                            break
                        }
                    }
                }
            }

            if ($tfm -match 'net7\.0' -or $fwVer -match '^7\.') {
                return @{ Tfm = "net7.0"; Source = $cfgPath; Detail = "tfm=$tfm, version=$fwVer" }
            }
            if ($tfm -match 'net(8|9|10)\.0' -or $fwVer -match '^(8|9|10)\.') {
                return @{ Tfm = "net10.0"; Source = $cfgPath; Detail = "tfm=$tfm, version=$fwVer" }
            }
        } catch { }
    }

    return $null
}

function Select-TargetFramework {
    Write-Step "2/6" "检测 VRCFaceTracking 版本 / Detecting VRCFaceTracking runtime..."
    if ($Target -ne "auto") {
        Write-Ok "使用命令行指定目标 / Using explicit target: $Target"
        return $Target
    }

    $detected = Detect-VrcftTargetFramework
    $defaultTfm = "net10.0"
    if ($detected) {
        $defaultTfm = $detected.Tfm
        Write-Ok "自动检测到 / Auto-detected: $($detected.Tfm) ($($detected.Detail))"
        Write-Info "来源 / Source: $($detected.Source)"
    } else {
        Write-Warn "未自动定位到 VRCFaceTracking.runtimeconfig.json，将使用交互选择 / Could not auto-detect runtimeconfig.json."
    }

    if ($Force) {
        Write-Info "非交互模式 (-Force)，采用 / Using: $defaultTfm"
        return $defaultTfm
    }

    $defaultChoice = if ($defaultTfm -eq "net7.0") { "2" } else { "1" }
    Write-Host ""
    Write-Host "  请选择目标版本 / Select VRCFaceTracking target:" -ForegroundColor White
    Write-Host "    [1] VRCFT 6.0 / 5.4.5+ (net10.0, 推荐 / Recommended)" -ForegroundColor Cyan
    Write-Host "    [2] VRCFT 5.2.x        (net7.0, Legacy)" -ForegroundColor Gray
    $choice = Read-Host "  输入选项并回车 / Enter choice [默认 / Default: $defaultChoice]"
    if ([string]::IsNullOrWhiteSpace($choice)) {
        $choice = $defaultChoice
    }

    switch ($choice.Trim()) {
        "1" { return "net10.0" }
        "2" { return "net7.0" }
        default {
            Write-Warn "无效选项 '$choice'，使用默认值 / Invalid choice, falling back to $defaultTfm"
            return $defaultTfm
        }
    }
}

function Backup-ConflictingPicoModules {
    Write-Step "3/6" "扫描并安全备份冲突的旧 PICO 模块 / Scanning conflicting PICO modules..."
    if (-not (Test-Path $CustomLibsDir)) {
        New-Item -ItemType Directory -Path $CustomLibsDir -Force | Out-Null
        Write-Ok "CustomLibs 目录为空，无需替换 / CustomLibs is empty."
        return $null
    }

    $conflicts = New-Object System.Collections.Generic.List[System.IO.DirectoryInfo]
    $dirs = Get-ChildItem -Path $CustomLibsDir -Directory -ErrorAction SilentlyContinue

    foreach ($dir in $dirs) {
        $dirName = $dir.Name
        # Strictly exclude our own module and VirtualDesktop
        if ($dirName -ieq $ModuleId) { continue }
        if ($dirName -match 'VirtualDesktop') { continue }

        $isConflict = $false
        $reason = ""

        foreach ($cid in $KnownConflictIds) {
            if ($dirName -ieq $cid) {
                $isConflict = $true
                $reason = "Known legacy PICO ModuleId ($cid)"
                break
            }
        }

        if (-not $isConflict) {
            $mjPath = Join-Path $dir.FullName "module.json"
            if (Test-Path $mjPath) {
                try {
                    $mjRaw = Get-Content -Path $mjPath -Raw -Encoding UTF8
                    if ($mjRaw -match 'VirtualDesktop') {
                        continue
                    }
                    foreach ($dll in $KnownConflictDlls) {
                        if ($mjRaw -match [regex]::Escape($dll)) {
                            $isConflict = $true
                            $reason = "module.json references $dll"
                            break
                        }
                    }
                } catch { }
            }
        }

        if (-not $isConflict) {
            foreach ($dll in $KnownConflictDlls) {
                if (Test-Path (Join-Path $dir.FullName $dll)) {
                    $isConflict = $true
                    $reason = "Contains $dll"
                    break
                }
            }
        }

        if ($isConflict) {
            $conflicts.Add($dir)
            Write-Warn "发现冲突模块 / Conflicting module found: $dirName ($reason)"
        }
    }

    if ($conflicts.Count -eq 0) {
        Write-Ok "未发现冲突的旧 PICO 模块 / No conflicting PICO modules found."
        return $null
    }

    New-Item -ItemType Directory -Path $ReplacedBackupDir -Force | Out-Null
    foreach ($cdir in $conflicts) {
        $dest = Join-Path $ReplacedBackupDir $cdir.Name
        Move-Item -Path $cdir.FullName -Destination $dest -Force
        Write-Ok "已安全移入备份（未删除）/ Moved to backup: $($cdir.Name) -> $dest"
    }

    return $ReplacedBackupDir
}

function Resolve-PayloadDirectory {
    param([string]$SelectedTfm)
    $candidates = @(
        (Join-Path $ScriptDir ("payload\" + $SelectedTfm)),
        (Join-Path $ScriptDir $SelectedTfm),
        $ScriptDir
    )
    foreach ($cand in $candidates) {
        if ((Test-Path (Join-Path $cand "PicoSpaceProModule.dll")) -and (Test-Path (Join-Path $cand "module.json"))) {
            return $cand
        }
    }
    throw "找不到 $SelectedTfm 安装文件包 (PicoSpaceProModule.dll / module.json)。请确保完整解压了 OneClick 压缩包。/ Payload for $SelectedTfm not found."
}

function Install-ModuleFiles {
    param([string]$SelectedTfm)
    Write-Step "4/6" "安装 VRCFT-PicoSpacePro ($SelectedTfm) / Installing module files..."
    $payloadDir = Resolve-PayloadDirectory -SelectedTfm $SelectedTfm

    New-Item -ItemType Directory -Path $TargetModuleDir -Force | Out-Null

    Copy-Item -Path (Join-Path $payloadDir "PicoSpaceProModule.dll") -Destination (Join-Path $TargetModuleDir "PicoSpaceProModule.dll") -Force
    Copy-Item -Path (Join-Path $payloadDir "module.json") -Destination (Join-Path $TargetModuleDir "module.json") -Force

    $exampleCandidates = @(
        (Join-Path $payloadDir "PicoSpaceProConfig.example.json"),
        (Join-Path $ScriptDir "PicoSpaceProConfig.example.json")
    )
    $exampleSrc = $null
    foreach ($ec in $exampleCandidates) {
        if (Test-Path $ec) {
            $exampleSrc = $ec
            break
        }
    }

    if ($exampleSrc) {
        Copy-Item -Path $exampleSrc -Destination (Join-Path $TargetModuleDir "PicoSpaceProConfig.example.json") -Force
    }

    Write-Ok "模块已安装至 / Installed to: $TargetModuleDir (已内置 PICO Space Pro 头显图标)"
    return $exampleSrc
}

function Configure-LiveJson {
    param([string]$ExampleConfigPath)
    Write-Step "5/6" "配置实时热重载 JSON / Configuring PicoSpaceProConfig.json..."

    if ([string]::IsNullOrWhiteSpace($ExampleConfigPath) -or (-not (Test-Path $ExampleConfigPath))) {
        Write-Warn "未找到示例配置 PicoSpaceProConfig.example.json，跳过 / Example config not found, skipping."
        return
    }

    if (-not (Test-Path $LiveConfigPath)) {
        Copy-Item -Path $ExampleConfigPath -Destination $LiveConfigPath -Force
        Write-Ok "已创建默认热重载配置 / Created live config: $LiveConfigPath"
        return
    }

    Write-Info "检测到已有配置文件 / Existing config found: $LiveConfigPath"
    $shouldOverwrite = $false
    if ($OverwriteConfig) {
        $shouldOverwrite = $true
    } elseif (-not $Force) {
        $shouldOverwrite = Read-YesNo -Prompt "  是否用 v$ModuleVersion 默认模板覆盖现有配置？（默认保留原配置）/ Overwrite existing config with v$ModuleVersion defaults?" -DefaultYes $false
    }

    if ($shouldOverwrite) {
        New-Item -ItemType Directory -Path $BackupRoot -Force | Out-Null
        $cfgBackup = Join-Path $BackupRoot ("PicoSpaceProConfig_" + $Timestamp + ".json")
        Copy-Item -Path $LiveConfigPath -Destination $cfgBackup -Force
        Copy-Item -Path $ExampleConfigPath -Destination $LiveConfigPath -Force
        Write-Ok "已备份旧配置并写入新模板 / Backed up old config to $cfgBackup and wrote fresh template."
    } else {
        Write-Ok "已保留你现有的个人配置 / Preserved your existing configuration."
    }
}

function Configure-PicoConnectSettings {
    Write-Step "6/6" "检查 PICO Connect 面捕协议配置 / Checking PICO Connect settings.json..."
    if ($SkipPicoConfig) {
        Write-Info "已跳过 PICO Connect 配置 (-SkipPicoConfig) / Skipped by flag."
        return
    }

    $settingsPaths = @(
        (Join-Path $AppData "PICO Connect\settings.json"),
        (Join-Path $AppData "PICO Connect TMP\settings.json")
    )

    $foundAny = $false
    foreach ($sp in $settingsPaths) {
        if (-not (Test-Path $sp)) { continue }
        $foundAny = $true
        try {
            $raw = Get-Content -Path $sp -Raw -Encoding UTF8
            $obj = $raw | ConvertFrom-Json

            $hasLab = ($null -ne $obj.PSObject.Properties["lab"])
            if (-not $hasLab -or $null -eq $obj.lab) {
                $labObj = New-Object PSObject
                $labObj | Add-Member -MemberType NoteProperty -Name "faceTrackingMode" -Value 1 -Force
                $labObj | Add-Member -MemberType NoteProperty -Name "faceTrackingTransferProtocol" -Value 2 -Force
                $obj | Add-Member -MemberType NoteProperty -Name "lab" -Value $labObj -Force
                $needsUpdate = $true
            } else {
                $curMode = $obj.lab.faceTrackingMode
                $curProto = $obj.lab.faceTrackingTransferProtocol
                $needsUpdate = ($curMode -ne 1) -or ($curProto -ne 2)
                if ($needsUpdate) {
                    $obj.lab | Add-Member -MemberType NoteProperty -Name "faceTrackingMode" -Value 1 -Force
                    $obj.lab | Add-Member -MemberType NoteProperty -Name "faceTrackingTransferProtocol" -Value 2 -Force
                }
            }

            if ($needsUpdate) {
                New-Item -ItemType Directory -Path $BackupRoot -Force | Out-Null
                $tag = if ($sp -match 'TMP') { "PICO_Connect_TMP" } else { "PICO_Connect" }
                $bak = Join-Path $BackupRoot ($tag + "_settings_" + $Timestamp + ".json")
                Copy-Item -Path $sp -Destination $bak -Force

                $newJson = $obj | ConvertTo-Json -Depth 20
                Write-Utf8NoBom -Path $sp -Content $newJson
                Write-Ok "已更新 $sp -> lab.faceTrackingMode=1, lab.faceTrackingTransferProtocol=2 (备份: $bak)"
            } else {
                Write-Ok "配置已正确 / Already valid: $sp (mode=1, protocol=2)"
            }
        } catch {
            Write-Warn "更新 $sp 时跳过（解析失败）：$($_.Exception.Message)"
        }
    }

    if (-not $foundAny) {
        Write-Info "未找到本地 PICO Connect settings.json，安装 PICO Connect 后可在设置中开启面部追踪 / PICO Connect settings.json not found."
    }
}

# ======================== Main ========================
try {
    Write-Banner
    Stop-VrcftProcesses
    $selectedTfm = Select-TargetFramework
    $backupPath = Backup-ConflictingPicoModules
    $exampleCfg = Install-ModuleFiles -SelectedTfm $selectedTfm
    Configure-LiveJson -ExampleConfigPath $exampleCfg
    Configure-PicoConnectSettings

    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Green
    Write-Host "  安装完成！/ Installation Complete! (v$ModuleVersion, $selectedTfm)" -ForegroundColor Green
    Write-Host "==================================================================" -ForegroundColor Green
    Write-Host "  模块目录 / Module Dir : $TargetModuleDir" -ForegroundColor White
    Write-Host "  热重载配置 / Live JSON : $LiveConfigPath" -ForegroundColor White
    if ($backupPath) {
        Write-Host "  旧模块备份 / Backup    : $backupPath" -ForegroundColor White
    } else {
        Write-Host "  旧模块备份 / Backup    : (无冲突模块 / None replaced)" -ForegroundColor Gray
    }
    Write-Host ""
    Write-Host "  下一步 / Next Steps:" -ForegroundColor Cyan
    Write-Host "    1. 打开 PICO Connect 连接 PICO Space Pro，并启动 SteamVR。" -ForegroundColor White
    Write-Host "       Connect PICO Space Pro via PICO Connect & launch SteamVR." -ForegroundColor Gray
    Write-Host "    2. 启动 VRCFaceTracking，确认 'PICO Space Pro' 模块卡片显示 Eye & Face 绿色激活。" -ForegroundColor White
    Write-Host "       Launch VRCFaceTracking and verify 'PICO Space Pro' shows Eye & Face active." -ForegroundColor Gray
    Write-Host "    3. 在 VRChat 镜子前可直接编辑热重载 JSON，无需重启 VRCFT。" -ForegroundColor White
    Write-Host "       Live-tune PicoSpaceProConfig.json before a VRChat mirror with zero restart." -ForegroundColor Gray
    Write-Host ""
} catch {
    Write-Host ""
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
