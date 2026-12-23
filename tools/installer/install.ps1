<#
.SYNOPSIS
    VRCFT-PicoSpacePro v1.5.3 Windows One-Click Installer & Replacement Tool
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
$ModuleVersion = "1.5.3"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppData = $env:APPDATA
if ([string]::IsNullOrWhiteSpace($AppData)) {
    throw "APPDATA environment variable is not set."
}

$StandardVrcftAppData = Join-Path $AppData "VRCFaceTracking"
$VrcftAppData = $StandardVrcftAppData
$CustomLibsDir = Join-Path $VrcftAppData "CustomLibs"
$TargetModuleDir = Join-Path $CustomLibsDir $ModuleId
$LiveConfigPath = Join-Path $VrcftAppData "PicoSpaceProConfig.json"
$BackupRoot = Join-Path $VrcftAppData "Backup"
$Timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$ReplacedBackupDir = Join-Path $BackupRoot ("ReplacedPicoModules_" + $Timestamp)
$RunningHostDirs = New-Object System.Collections.Generic.List[string]
$PicoConnectFollowUp = ""  # "updated" or "skipped" once settings.json needed a change

$KnownConflictIds = @(
    "4d885bd8-e97f-4e0d-be40-55c8503e0620", # Pico4SAFT
    "8322e16d-c38b-42f0-8d35-68f27227b442", # UnifiedPicoModule
    "d710bc63-6912-4650-8050-0286fd46d1c8"  # PICO 4 Pro module (shares UDP 29765)
)
$KnownConflictDlls = @(
    "Pico4SAFTExtTrackingModule.dll",
    "UnifiedPicoModule.dll",
    "Pico4ProModule.dll"
)

function Set-VrcftDataRoot {
    param([string]$RootPath)
    $script:VrcftAppData = $RootPath
    $script:CustomLibsDir = Join-Path $RootPath "CustomLibs"
    $script:TargetModuleDir = Join-Path $script:CustomLibsDir $ModuleId
    $script:LiveConfigPath = Join-Path $RootPath "PicoSpaceProConfig.json"
    $script:BackupRoot = Join-Path $RootPath "Backup"
    $script:ReplacedBackupDir = Join-Path $script:BackupRoot ("ReplacedPicoModules_" + $Timestamp)
}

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

function Get-MsixVrcftAppDataPaths {
    $results = New-Object System.Collections.Generic.List[string]
    if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        return $results
    }
    $packagesDir = Join-Path $env:LOCALAPPDATA "Packages"
    if (-not (Test-Path $packagesDir)) {
        return $results
    }
    try {
        $pkgDirs = Get-ChildItem -Path $packagesDir -Directory -Filter "96ba052f-0948-44d8-86c4-a0212e4ae047_*" -ErrorAction SilentlyContinue
        foreach ($pkg in $pkgDirs) {
            $roamingVrcft = Join-Path $pkg.FullName "LocalCache\Roaming\VRCFaceTracking"
            if (Test-Path $roamingVrcft) {
                $results.Add($roamingVrcft)
            }
        }
    } catch { }
    return $results
}

function Select-VrcftDataRoot {
    $msixPaths = Get-MsixVrcftAppDataPaths
    if ($msixPaths.Count -eq 0) {
        Set-VrcftDataRoot -RootPath $StandardVrcftAppData
        return
    }

    $msixPath = $msixPaths[0]
    $hasStandard = Test-Path $StandardVrcftAppData
    Write-Warn "检测到 Microsoft Store (MSIX) 版 VRCFaceTracking 数据目录 / Detected Microsoft Store (MSIX) VRCFT data folder:"
    Write-Info "  MSIX: $msixPath"

    if (-not $hasStandard) {
        Write-Info "未检测到标准 %APPDATA%\VRCFaceTracking，将使用 MSIX 目录 / Standard AppData folder not found; using MSIX path."
        Set-VrcftDataRoot -RootPath $msixPath
        return
    }

    Write-Info "  标准 / Standard: $StandardVrcftAppData"
    if ($Force) {
        Write-Info "非交互模式 (-Force)，保持标准目录 / Non-interactive mode, keeping standard AppData folder."
        Set-VrcftDataRoot -RootPath $StandardVrcftAppData
        return
    }

    Write-Host ""
    Write-Host "  请选择模块安装数据目录 / Select VRCFaceTracking data directory:" -ForegroundColor White
    Write-Host "    [1] 标准目录 / Standard (%APPDATA%\VRCFaceTracking) — Steam / 独立版 / 便携版" -ForegroundColor Cyan
    Write-Host "    [2] Microsoft Store (MSIX) Roaming 目录 ($msixPath)" -ForegroundColor Gray
    while ($true) {
        $pick = Read-Host "  输入选项 [1/2] (默认 / Default: 1)"
        if ([string]::IsNullOrWhiteSpace($pick) -or $pick.Trim() -eq "1") {
            Set-VrcftDataRoot -RootPath $StandardVrcftAppData
            return
        }
        if ($pick.Trim() -eq "2") {
            Set-VrcftDataRoot -RootPath $msixPath
            return
        }
        Write-Host "  请输入 1 或 2 / Please enter 1 or 2" -ForegroundColor DarkYellow
    }
}

function Stop-VrcftProcesses {
    Write-Step "1/6" "检查正在运行的 VRCFaceTracking 进程 / Checking running VRCFaceTracking..."
    $procNames = @("VRCFaceTracking", "VRCFaceTracking.ModuleProcess")
    $running = @()
    $script:RunningHostDirs.Clear()

    foreach ($name in $procNames) {
        $found = Get-Process -Name $name -ErrorAction SilentlyContinue
        if ($found) {
            $running += $found
            foreach ($p in $found) {
                $exePath = $null
                try {
                    if ($p.MainModule -and -not [string]::IsNullOrWhiteSpace($p.MainModule.FileName)) {
                        $exePath = $p.MainModule.FileName
                    }
                } catch { }
                if ([string]::IsNullOrWhiteSpace($exePath)) {
                    try {
                        $cim = Get-CimInstance -ClassName Win32_Process -Filter ("ProcessId = " + $p.Id) -ErrorAction SilentlyContinue
                        if ($cim -and -not [string]::IsNullOrWhiteSpace($cim.ExecutablePath)) {
                            $exePath = $cim.ExecutablePath
                        }
                    } catch { }
                }
                if (-not [string]::IsNullOrWhiteSpace($exePath)) {
                    $exeDir = Split-Path -Parent $exePath
                    if (-not [string]::IsNullOrWhiteSpace($exeDir) -and (-not $script:RunningHostDirs.Contains($exeDir))) {
                        $script:RunningHostDirs.Add($exeDir)
                    }
                }
            }
        }
    }

    if ($running.Count -eq 0) {
        Write-Ok "未检测到运行中的 VRCFaceTracking 进程 / No running VRCFaceTracking process."
        return
    }

    $desc = ($running | ForEach-Object { "$($_.ProcessName) (PID $($_.Id))" }) -join ", "
    Write-Warn "检测到正在运行 / Running processes detected: $desc"
    if ($script:RunningHostDirs.Count -gt 0) {
        Write-Info ("已记录进程目录用于版本识别 / Captured host dir(s): " + ($script:RunningHostDirs -join "; "))
    }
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

function Get-ShortcutVrcftDirs {
    $dirs = New-Object System.Collections.Generic.List[string]
    $shortcutRoots = @()
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $shortcutRoots += (Join-Path $env:USERPROFILE "Desktop")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:PUBLIC)) {
        $shortcutRoots += (Join-Path $env:PUBLIC "Desktop")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:APPDATA)) {
        $shortcutRoots += (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramData)) {
        $shortcutRoots += (Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs")
    }

    $wsh = $null
    try {
        $wsh = New-Object -ComObject WScript.Shell
    } catch {
        return $dirs
    }

    foreach ($root in ($shortcutRoots | Select-Object -Unique)) {
        if (-not (Test-Path $root)) { continue }
        try {
            $lnks = Get-ChildItem -Path $root -Filter "*VRCFaceTracking*.lnk" -Recurse -ErrorAction SilentlyContinue
            foreach ($lnk in $lnks) {
                try {
                    $sc = $wsh.CreateShortcut($lnk.FullName)
                    if ($sc -and -not [string]::IsNullOrWhiteSpace($sc.TargetPath)) {
                        $tDir = Split-Path -Parent $sc.TargetPath
                        if (-not [string]::IsNullOrWhiteSpace($tDir) -and (Test-Path $tDir) -and (-not $dirs.Contains($tDir))) {
                            $dirs.Add($tDir)
                        }
                    }
                } catch { }
            }
        } catch { }
    }
    return $dirs
}

function Get-SteamVrAppConfigVrcftDirs {
    $dirs = New-Object System.Collections.Generic.List[string]
    foreach ($lib in (Get-SteamLibraryPaths)) {
        $appCfg = Join-Path $lib "config\appconfig.json"
        if (-not (Test-Path $appCfg)) { continue }
        try {
            $raw = Get-Content -Path $appCfg -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
            $json = $raw | ConvertFrom-Json
            if ($json -and $json.manifest_paths) {
                foreach ($mp in $json.manifest_paths) {
                    if ($mp -match 'VRCFaceTracking') {
                        $mDir = Split-Path -Parent ([string]$mp)
                        if (-not [string]::IsNullOrWhiteSpace($mDir) -and (Test-Path $mDir) -and (-not $dirs.Contains($mDir))) {
                            $dirs.Add($mDir)
                        }
                    }
                }
            }
        } catch { }
    }
    return $dirs
}

function Parse-RuntimeConfigTfm {
    param([string]$ConfigPath)
    if (-not (Test-Path $ConfigPath)) { return $null }
    try {
        $raw = Get-Content -Path $ConfigPath -Raw -Encoding UTF8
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
            return @{ Tfm = "net7.0"; Source = $ConfigPath; Detail = "runtimeconfig (tfm=$tfm, version=$fwVer)" }
        }
        if ($tfm -match 'net(8|9|10)\.0' -or $fwVer -match '^(8|9|10)\.') {
            return @{ Tfm = "net10.0"; Source = $ConfigPath; Detail = "runtimeconfig (tfm=$tfm, version=$fwVer)" }
        }
    } catch { }
    return $null
}

function Detect-VrcftFromLogs {
    $logRoots = New-Object System.Collections.Generic.List[string]
    $logRoots.Add((Join-Path $VrcftAppData "Logs"))
    if ($VrcftAppData -ine $StandardVrcftAppData) {
        $logRoots.Add((Join-Path $StandardVrcftAppData "Logs"))
    }
    foreach ($mp in (Get-MsixVrcftAppDataPaths)) {
        $mpLog = Join-Path $mp "Logs"
        if (-not $logRoots.Contains($mpLog)) {
            $logRoots.Add($mpLog)
        }
    }

    $logFiles = @()
    foreach ($lr in ($logRoots | Select-Object -Unique)) {
        if (-not (Test-Path $lr)) { continue }
        $files = Get-ChildItem -Path $lr -File -ErrorAction SilentlyContinue |
            Sort-Object -Property LastWriteTime -Descending |
            Select-Object -First 5
        if ($files) {
            $logFiles += $files
        }
    }

    $sortedLogs = $logFiles | Sort-Object -Property LastWriteTime -Descending
    foreach ($lf in $sortedLogs) {
        try {
            $lines = Get-Content -Path $lf.FullName -TotalCount 120 -ErrorAction SilentlyContinue
            foreach ($line in $lines) {
                if ($line -match 'VRCFT Version\s+(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?') {
                    $major = [int]$Matches[1]
                    $minor = [int]$Matches[2]
                    $verStr = $Matches[0]
                    if ($major -eq 5 -and $minor -le 3) {
                        return @{ Tfm = "net7.0"; Source = $lf.FullName; Detail = "log ($verStr)" }
                    }
                    if ($major -ge 6 -or ($major -eq 5 -and $minor -ge 4)) {
                        return @{ Tfm = "net10.0"; Source = $lf.FullName; Detail = "log ($verStr)" }
                    }
                }
            }
        } catch { }
    }
    return $null
}

function Detect-VrcftTargetFramework {
    $candidateDirs = New-Object System.Collections.Generic.List[string]
    $addDir = {
        param([string]$DirPath)
        if ([string]::IsNullOrWhiteSpace($DirPath)) { return }
        $norm = $DirPath.TrimEnd('\')
        if (-not [string]::IsNullOrWhiteSpace($norm) -and (-not $candidateDirs.Contains($norm))) {
            $candidateDirs.Add($norm)
        }
    }

    # 1. Running VRCFaceTracking process directory (highest priority)
    foreach ($rd in $script:RunningHostDirs) {
        & $addDir $rd
    }

    # 2. Fixed drive roots (e.g. C:\VRCFaceTracking, D:\VRCFaceTracking, E:\..., F:\...)
    $driveRoots = @()
    try {
        $fixedDrives = [System.IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady }
        foreach ($drv in $fixedDrives) {
            $driveRoots += $drv.RootDirectory.FullName.TrimEnd('\')
        }
    } catch { }
    if ($driveRoots.Count -eq 0) {
        $driveRoots = @("C:", "D:", "E:", "F:")
    }
    foreach ($drv in ($driveRoots | Select-Object -Unique)) {
        & $addDir (Join-Path ($drv + "\") "VRCFaceTracking")
        & $addDir (Join-Path ($drv + "\") "VRCFT")
        & $addDir (Join-Path ($drv + "\") "Apps\VRCFaceTracking")
        & $addDir (Join-Path ($drv + "\") "Tools\VRCFaceTracking")
    }

    # 3. Steam libraries
    foreach ($lib in (Get-SteamLibraryPaths)) {
        & $addDir (Join-Path $lib "steamapps\common\VRCFaceTracking")
    }

    # 4. Standard Windows install & user folders
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        & $addDir (Join-Path $env:LOCALAPPDATA "Programs\VRCFaceTracking")
        & $addDir (Join-Path $env:LOCALAPPDATA "VRCFaceTracking")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        & $addDir (Join-Path $env:ProgramFiles "VRCFaceTracking")
    }
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        & $addDir (Join-Path ${env:ProgramFiles(x86)} "VRCFaceTracking")
    }
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        & $addDir (Join-Path $env:USERPROFILE "Desktop\VRCFaceTracking")
        & $addDir (Join-Path $env:USERPROFILE "Downloads\VRCFaceTracking")
    }

    # 5. SteamVR appconfig.json & Desktop/Start Menu shortcuts
    foreach ($sd in (Get-SteamVrAppConfigVrcftDirs)) {
        & $addDir $sd
    }
    foreach ($ld in (Get-ShortcutVrcftDirs)) {
        & $addDir $ld
    }

    # Inspect all existing runtimeconfig.json candidates
    $foundEntries = New-Object System.Collections.Generic.List[hashtable]
    foreach ($dir in $candidateDirs) {
        $cfgPath = Join-Path $dir "VRCFaceTracking.runtimeconfig.json"
        $parsed = Parse-RuntimeConfigTfm -ConfigPath $cfgPath
        if ($parsed) {
            $foundEntries.Add($parsed)
        }
    }

    if ($foundEntries.Count -gt 0) {
        $distinctTfms = @($foundEntries | ForEach-Object { $_.Tfm } | Select-Object -Unique)
        if ($distinctTfms.Count -eq 1) {
            return @{
                Tfm = $foundEntries[0].Tfm
                Source = $foundEntries[0].Source
                Detail = $foundEntries[0].Detail
                Ambiguous = $false
                Candidates = $foundEntries
            }
        }

        # Multiple installations with conflicting TFMs found
        return @{
            Tfm = $null
            Source = $null
            Detail = "Multiple VRCFT installations with different runtimes detected"
            Ambiguous = $true
            Candidates = $foundEntries
        }
    }

    # 6. Fallback: Parse latest VRCFT log ("VRCFT Version X.Y.Z")
    $fromLog = Detect-VrcftFromLogs
    if ($fromLog) {
        return @{
            Tfm = $fromLog.Tfm
            Source = $fromLog.Source
            Detail = $fromLog.Detail
            Ambiguous = $false
            Candidates = @($fromLog)
        }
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
    $detectedTfm = $null

    if ($detected -and (-not $detected.Ambiguous) -and (-not [string]::IsNullOrWhiteSpace($detected.Tfm))) {
        $detectedTfm = $detected.Tfm
        Write-Ok "自动检测到 / Auto-detected: $detectedTfm ($($detected.Detail))"
        Write-Info "来源 / Source: $($detected.Source)"
    } elseif ($detected -and $detected.Ambiguous) {
        Write-Warn "检测到多个不同版本的 VRCFaceTracking 安装，无法自动唯一判定 / Multiple VRCFT installations with different runtimes detected:"
        foreach ($cand in $detected.Candidates) {
            Write-Info ("  - " + $cand.Tfm + " : " + $cand.Source + " (" + $cand.Detail + ")")
        }
    } else {
        Write-Warn "未自动定位到 VRCFaceTracking 安装目录或运行日志 / Could not auto-detect VRCFaceTracking version."
        Write-Info "请查看 VRCFaceTracking 主界面或日志中的版本号：5.2.x 必须选 [2] net7.0，6.0 / 5.4.5+ 选 [1] net10.0。"
        Write-Info "Check VRCFT version in UI or logs: pick [2] net7.0 for VRCFT 5.2.x, or [1] net10.0 for VRCFT 6.0 / 5.4.5+."
    }

    if ($Force) {
        if (-not [string]::IsNullOrWhiteSpace($detectedTfm)) {
            Write-Info "非交互模式 (-Force)，采用自动检测结果 / Using detected target: $detectedTfm"
            return $detectedTfm
        }
        throw "非交互模式 (-Force) 无法自动唯一确定 VRCFT 版本，请显式传入 -Target net7.0（VRCFT 5.2.x）或 -Target net10.0（VRCFT 6.0 / 5.4.5+）。/ Cannot auto-detect unique VRCFT runtime in -Force mode; pass -Target net7.0 or -Target net10.0 explicitly."
    }

    Write-Host ""
    Write-Host "  请选择目标版本 / Select VRCFaceTracking target:" -ForegroundColor White
    Write-Host "    [1] VRCFT 6.0 / 5.4.5+ (net10.0, Steam / .NET 10)" -ForegroundColor Cyan
    Write-Host "    [2] VRCFT 5.2.x        (net7.0,  Legacy / .NET 7)" -ForegroundColor Yellow

    if (-not [string]::IsNullOrWhiteSpace($detectedTfm)) {
        $defaultChoice = if ($detectedTfm -eq "net7.0") { "2" } else { "1" }
        while ($true) {
            $choice = Read-Host "  输入选项并回车 / Enter choice [默认 / Default: $defaultChoice ($detectedTfm)]"
            if ([string]::IsNullOrWhiteSpace($choice)) {
                return $detectedTfm
            }
            switch ($choice.Trim()) {
                "1" { return "net10.0" }
                "2" { return "net7.0" }
                default {
                    Write-Warn "无效选项 '$choice'，请输入 1 或 2 / Invalid choice, please enter 1 or 2."
                }
            }
        }
    }

    # Ambiguous or not found: NEVER silently default to net10.0; require explicit selection
    while ($true) {
        $choice = Read-Host "  请明确输入 1 (net10.0) 或 2 (net7.0) 并回车 / Please enter 1 (net10.0) or 2 (net7.0)"
        switch ($choice.Trim()) {
            "1" { return "net10.0" }
            "2" { return "net7.0" }
            default {
                Write-Warn "未自动检测到版本，必须明确输入 1 或 2（5.2.x 选 2，6.0/5.4.5+ 选 1）/ Please explicitly enter 1 or 2."
            }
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
        $dllPath = Join-Path $cand "PicoSpaceProModule.dll"
        $metaPath = Join-Path $cand "module.json"
        $licPath = Join-Path $cand "LICENSE"
        if (-not (Test-Path $licPath)) {
            $licPath = Join-Path $ScriptDir "LICENSE"
        }
        if ((Test-Path $dllPath) -and (Test-Path $metaPath) -and (Test-Path $licPath)) {
            try {
                $dllInfo = Get-Item -Path $dllPath -ErrorAction Stop
                if ($dllInfo.Length -le 0) { continue }
                $null = (Get-Content -Path $metaPath -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json)
                $null = Get-Content -Path $licPath -TotalCount 1 -ErrorAction Stop
                return $cand
            } catch {
                throw "安装包文件损坏或不可读 ($cand)：$($_.Exception.Message) / Payload unreadable."
            }
        }
    }
    throw "找不到完整的 $SelectedTfm 安装文件包 (PicoSpaceProModule.dll / module.json / LICENSE)。请确保完整解压了 OneClick 压缩包。/ Complete payload for $SelectedTfm not found."
}

function Restore-BackedUpModules {
    param([string]$BackupDir)
    if ([string]::IsNullOrWhiteSpace($BackupDir) -or (-not (Test-Path $BackupDir))) {
        return
    }
    Write-Warn "安装失败，正在自动还原已移出的旧模块 / Install failed; restoring backed-up modules..."
    $backed = Get-ChildItem -Path $BackupDir -Directory -ErrorAction SilentlyContinue
    foreach ($dir in $backed) {
        $dest = Join-Path $CustomLibsDir $dir.Name
        if (-not (Test-Path $dest)) {
            try {
                Move-Item -Path $dir.FullName -Destination $dest -Force -ErrorAction Stop
                Write-Ok "已还原旧模块 / Restored: $($dir.Name)"
            } catch {
                Write-Warn "还原 $($dir.Name) 失败：$($_.Exception.Message)"
            }
        }
    }
}

function Install-ModuleFiles {
    param(
        [string]$SelectedTfm,
        [string]$PayloadDir
    )
    Write-Step "4/6" "安装 VRCFT-PicoSpacePro ($SelectedTfm) / Installing module files..."
    if ([string]::IsNullOrWhiteSpace($PayloadDir)) {
        $PayloadDir = Resolve-PayloadDirectory -SelectedTfm $SelectedTfm
    }

    New-Item -ItemType Directory -Path $TargetModuleDir -Force | Out-Null

    Copy-Item -Path (Join-Path $PayloadDir "PicoSpaceProModule.dll") -Destination (Join-Path $TargetModuleDir "PicoSpaceProModule.dll") -Force
    Copy-Item -Path (Join-Path $PayloadDir "module.json") -Destination (Join-Path $TargetModuleDir "module.json") -Force

    $licSrc = Join-Path $PayloadDir "LICENSE"
    if (-not (Test-Path $licSrc)) {
        $licSrc = Join-Path $ScriptDir "LICENSE"
    }
    if (Test-Path $licSrc) {
        Copy-Item -Path $licSrc -Destination (Join-Path $TargetModuleDir "LICENSE") -Force
    }

    $exampleCandidates = @(
        (Join-Path $PayloadDir "PicoSpaceProConfig.example.json"),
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

function Get-PicoConnectProcesses {
    return @(Get-Process -Name @("PICO Connect", "PICOConnect", "PICO Connect TMP", "PICOConnectTMP") -ErrorAction SilentlyContinue)
}

# Reads one settings.json and prepares the fix in memory. Writes nothing.
function Read-PicoConnectSettings {
    param([string]$Path)
    $obj = Get-Content -Path $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($null -eq $obj) { throw "settings.json is empty / 文件为空" }
    if ($null -eq $obj.PSObject.Properties["lab"] -or $null -eq $obj.lab) {
        $obj | Add-Member -MemberType NoteProperty -Name "lab" -Value (New-Object PSObject) -Force
    }
    $needsUpdate = ($obj.lab.faceTrackingMode -ne 1) -or ($obj.lab.faceTrackingTransferProtocol -ne 2)
    if ($needsUpdate) {
        $obj.lab | Add-Member -MemberType NoteProperty -Name "faceTrackingMode" -Value 1 -Force
        $obj.lab | Add-Member -MemberType NoteProperty -Name "faceTrackingTransferProtocol" -Value 2 -Force
    }
    return @{ Settings = $obj; NeedsUpdate = $needsUpdate }
}

# True when PICO Connect is not running, or the user agreed to close it and it is gone.
function Confirm-PicoConnectClosed {
    if ((Get-PicoConnectProcesses).Count -eq 0) { return $true }

    Write-Warn "PICO Connect 正在运行，直接改配置不会生效，且退出时可能被覆盖。"
    Write-Warn "PICO Connect is running: a change made now has no effect and may be overwritten when it exits."
    if ($Force) {
        Write-Warn "非交互模式 (-Force) 不会关闭 PICO Connect，以免中断串流 / -Force never closes PICO Connect, so your stream is not interrupted."
        return $false
    }

    Write-Host ""
    Write-Host "  关闭 PICO Connect 会使当前串流短暂断开，请选择 / Closing PICO Connect briefly disconnects the current stream:" -ForegroundColor White
    Write-Host "    [1] 关闭 PICO Connect 并立即备份修复（完成后请重新启动 PICO Connect）" -ForegroundColor Cyan
    Write-Host "        Close PICO Connect, back up and fix now (start it again afterwards)" -ForegroundColor Gray
    Write-Host "    [2] 跳过此步，我稍后自行彻底退出 PICO Connect（含系统托盘）再处理" -ForegroundColor Cyan
    Write-Host "        Skip. I will fully exit PICO Connect (including the tray icon) later" -ForegroundColor Gray
    while ($true) {
        $pick = Read-Host "  输入选项 [1/2] (默认 / Default: 2)"
        if ([string]::IsNullOrWhiteSpace($pick) -or $pick.Trim() -eq "2") { return $false }
        if ($pick.Trim() -eq "1") { break }
        Write-Host "  请输入 1 或 2 / Please enter 1 or 2" -ForegroundColor DarkYellow
    }

    foreach ($p in (Get-PicoConnectProcesses)) {
        try { $null = $p.CloseMainWindow() } catch { }
    }
    Start-Sleep -Milliseconds 2000
    # Closing the window can leave it in the tray.
    foreach ($p in (Get-PicoConnectProcesses)) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
    }
    Start-Sleep -Milliseconds 800
    if ((Get-PicoConnectProcesses).Count -gt 0) {
        Write-Warn "未能完全关闭 PICO Connect / PICO Connect could not be closed completely."
        return $false
    }
    Write-Ok "已关闭 PICO Connect / PICO Connect closed."
    return $true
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
    $closed = $null
    foreach ($sp in $settingsPaths) {
        if (-not (Test-Path $sp)) { continue }
        $foundAny = $true
        try {
            $state = Read-PicoConnectSettings -Path $sp
            if ($state.NeedsUpdate) {
                if ($null -eq $closed) { $closed = Confirm-PicoConnectClosed }
                if (-not $closed) {
                    $script:PicoConnectFollowUp = "skipped"
                    Write-Warn "未修改 / Not changed: $sp"
                    continue
                }
                # PICO Connect may have saved its settings while closing.
                $state = Read-PicoConnectSettings -Path $sp
            }

            if ($state.NeedsUpdate) {
                New-Item -ItemType Directory -Path $BackupRoot -Force | Out-Null
                $tag = if ($sp -match 'TMP') { "PICO_Connect_TMP" } else { "PICO_Connect" }
                $bak = Join-Path $BackupRoot ($tag + "_settings_" + $Timestamp + ".json")
                Copy-Item -Path $sp -Destination $bak -Force

                $newJson = $state.Settings | ConvertTo-Json -Depth 20
                Write-Utf8NoBom -Path $sp -Content $newJson
                Write-Ok "已更新 $sp -> lab.faceTrackingMode=1, lab.faceTrackingTransferProtocol=2 (备份: $bak)"
                if ($script:PicoConnectFollowUp -ne "skipped") { $script:PicoConnectFollowUp = "updated" }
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
    if ($closed -or $script:PicoConnectFollowUp -eq "updated") {
        Write-Warn "请重新打开 PICO Connect 使新配置生效 / Start PICO Connect again to apply the new settings."
    }
    if ($script:PicoConnectFollowUp -eq "skipped") {
        Write-Warn "请彻底退出 PICO Connect（含系统托盘），再重跑本安装脚本，或手动把 lab.faceTrackingMode 改为 1、lab.faceTrackingTransferProtocol 改为 2，然后重新打开 PICO Connect。"
        Write-Warn "Fully exit PICO Connect (including the tray icon), then run this installer again or set both values by hand, and start PICO Connect again."
    }
}

# ======================== Main ========================
try {
    Write-Banner
    Stop-VrcftProcesses
    Select-VrcftDataRoot
    $selectedTfm = Select-TargetFramework
    $payloadDir = Resolve-PayloadDirectory -SelectedTfm $selectedTfm
    $backupPath = Backup-ConflictingPicoModules
    try {
        $exampleCfg = Install-ModuleFiles -SelectedTfm $selectedTfm -PayloadDir $payloadDir
    } catch {
        Restore-BackedUpModules -BackupDir $backupPath
        throw
    }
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
    if ($PicoConnectFollowUp -eq "skipped") {
        Write-Host "    0. PICO Connect 配置尚未修改，面捕可能收不到数据，请先按上面第 6 步的提示处理。" -ForegroundColor Yellow
        Write-Host "       PICO Connect settings were not changed, so tracking data may not arrive. Follow the notes in step 6 first." -ForegroundColor Yellow
    }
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
