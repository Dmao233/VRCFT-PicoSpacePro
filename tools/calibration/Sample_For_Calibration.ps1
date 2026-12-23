<#
.SYNOPSIS
    VRCFT-PicoSpacePro v1.5.1 - Zero-Dependency Windows WPF GUI Calibration Collector
    PICO Space Pro 零依赖可视化 10 步标准表情采样器 (Windows PowerShell 5.1+ / WPF)
.DESCRIPTION
    Listens on UDP 29765 (StreamingHeader16) and UDP 29763 (StreamingBodyOnly), replies
    POLO to MARCO\0 heartbeats, renders live blendshape preview bars, guides users through
    the canonical 10-stage calibration capture, outputs PspReplayCalibrator-compatible
    .jsonl / .summary.json / .report.md, and auto-packs psp_calibration_<timestamp>.zip.
    Privacy: records ONLY numeric 52+20 blendshape weights and sanitized timing metadata.
#>
[CmdletBinding()]
param(
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"

# Ensure STA apartment state for WPF
if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne [System.Threading.ApartmentState]::STA) {
    Write-Error "WPF GUI requires Single-Threaded Apartment (-STA). Launch via: powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 1
}

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Script:CollectorVersion = "1.5.1"
$Script:SubmissionEmail = "gucenfang@icloud.com"
$Script:Culture = [System.Globalization.CultureInfo]::InvariantCulture
$Script:ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $Script:OutputDir = Join-Path $Script:ScriptDir "captures"
} else {
    $Script:OutputDir = $OutDir
}

# Exact 52-slot PICO wire order (100% aligned with PicoShape.cs & psp_face_probe.py)
$Script:PicoShapes = @(
    "EyeLookDownL", "NoseSneerL", "EyeLookInL", "BrowInnerUp", "BrowDownR", "MouthClose",
    "MouthLowerDownR", "JawOpen", "MouthUpperUpR", "MouthShrugUpper", "MouthFunnel",
    "EyeLookInR", "EyeLookDownR", "NoseSneerR", "MouthRollUpper", "JawRight", "BrowDownL",
    "MouthShrugLower", "MouthRollLower", "MouthSmileL", "MouthPressL", "MouthSmileR",
    "MouthPressR", "MouthDimpleR", "MouthLeft", "JawForward", "EyeSquintL", "MouthFrownL",
    "EyeBlinkL", "CheekSquintL", "BrowOuterUpL", "EyeLookUpL", "JawLeft", "MouthStretchL",
    "MouthPucker", "EyeLookUpR", "BrowOuterUpR", "CheekSquintR", "EyeBlinkR", "MouthUpperUpL",
    "MouthFrownR", "EyeSquintR", "MouthStretchR", "CheekPuff", "EyeLookOutL", "EyeLookOutR",
    "EyeWideR", "EyeWideL", "MouthRight", "MouthDimpleL", "MouthLowerDownL", "TongueOut"
)

$Script:LrPairs = @(
    @("EyeBlinkL", "EyeBlinkR"),
    @("EyeWideL", "EyeWideR"),
    @("EyeSquintL", "EyeSquintR"),
    @("EyeLookUpL", "EyeLookUpR"),
    @("EyeLookDownL", "EyeLookDownR"),
    @("EyeLookInL", "EyeLookInR"),
    @("EyeLookOutL", "EyeLookOutR"),
    @("BrowDownL", "BrowDownR"),
    @("BrowOuterUpL", "BrowOuterUpR"),
    @("CheekSquintL", "CheekSquintR"),
    @("NoseSneerL", "NoseSneerR"),
    @("MouthSmileL", "MouthSmileR"),
    @("MouthFrownL", "MouthFrownR"),
    @("MouthDimpleL", "MouthDimpleR"),
    @("MouthStretchL", "MouthStretchR"),
    @("MouthPressL", "MouthPressR"),
    @("MouthUpperUpL", "MouthUpperUpR"),
    @("MouthLowerDownL", "MouthLowerDownR")
)

# Canonical 10 calibration stages (100% aligned with psp_face_probe.py & ReplayAnalyzer.cs)
$Script:SampleStages = @(
    @{ Key = "neutral";      TitleZh = "放松静息";     TitleEn = "Neutral Rest";        TipZh = "目视正前方，完全放松面部、自然闭嘴";       TipEn = "Look straight ahead, relax face & close mouth naturally"; PrepSec = 3.0 },
    @{ Key = "blink_squint"; TitleZh = "闭眼与眯眼";   TitleEn = "Blink & Squint";      TipZh = "先自然闭眼 1 秒，再用力眯眼";             TipEn = "Close eyes firmly for 1s, then squint tightly" },
    @{ Key = "eye_wide";     TitleZh = "睁大眼睛";     TitleEn = "Eye Wide";            TipZh = "尽量睁大双眼";                           TipEn = "Open both eyes as wide as possible" },
    @{ Key = "brow_up";      TitleZh = "挑眉";         TitleEn = "Brow Up";             TipZh = "用力向上抬起双眉";                       TipEn = "Raise both eyebrows upward" },
    @{ Key = "brow_down";    TitleZh = "皱眉";         TitleEn = "Brow Down";           TipZh = "用力向下皱紧双眉";                       TipEn = "Furrow and lower both eyebrows" },
    @{ Key = "eye_gaze";     TitleZh = "眼球四向转动"; TitleEn = "Eye Gaze 4-Way";      TipZh = "眼球依次向上、下、左、右看到极限，每个方向约 1.5 秒"; TipEn = "Look up, down, left, and right to full range, about 1.5s each"; HoldSec = 6.0 },
    @{ Key = "jaw_open";     TitleZh = "张大嘴";       TitleEn = "Jaw Open";            TipZh = "大幅度张开下巴（发「啊」音）";             TipEn = "Open jaw wide (say 'Ah')" },
    @{ Key = "smile";        TitleZh = "微笑 / 大笑";  TitleEn = "Smile";               TipZh = "用力微笑、嘴角向两侧上方拉起";             TipEn = "Smile widely, lifting both mouth corners" },
    @{ Key = "pucker_puff";  TitleZh = "撅嘴与鼓腮";   TitleEn = "Pucker & Cheek Puff"; TipZh = "先用力嘟嘴/撅嘴，再鼓起双颊";             TipEn = "Pucker lips tightly, then puff both cheeks" },
    @{ Key = "tongue_misc";  TitleZh = "吐舌与抿嘴";   TitleEn = "Tongue & Lip Press";  TipZh = "用力伸出舌头，最后轻抿双唇";               TipEn = "Stick tongue out fully, then lightly press lips" }
)

# Defaults per stage. PrepSec / HoldSec on a stage override them.
$Script:PrepDurationSec = 1.5
$Script:HoldDurationSec = 3.5

# Runtime state
$Script:Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$Script:UdpClients = New-Object System.Collections.ArrayList
$Script:Port29765Bound = $false
$Script:Port29763Bound = $false
$Script:LastBindError = ""
$Script:PoloBytes = [System.Text.Encoding]::ASCII.GetBytes("POLO")

$Script:TotalPacketsSeen = 0
$Script:LastPacketMono = -1.0
$Script:LastFormat = ""
$Script:LastPort = 0
$Script:RecentPacketTimes = New-Object System.Collections.Generic.Queue[double]
$Script:LatestShapes = New-Object float[] 52
$Script:LastUiRefreshMono = 0.0
$Script:LastVrcftCheckMono = -10.0

# Recording state: Idle | Prep | Recording | Completed
$Script:CaptureMode = "Idle"
$Script:CurrentStageIndex = 0
$Script:PhaseStartMono = 0.0
$Script:StageRecords = @{}
$Script:CurrentStageBuffer = New-Object System.Collections.ArrayList
$Script:LastZipPath = ""
$Script:LastReportPath = ""
$Script:LastJsonlPath = ""

#region Helper Functions

function ConvertTo-SanitizedSender {
    param([System.Net.IPEndPoint]$RemoteEndPoint)
    if ($null -eq $RemoteEndPoint) {
        return "peer:0"
    }
    $addr = $RemoteEndPoint.Address
    $port = $RemoteEndPoint.Port
    if ([System.Net.IPAddress]::IsLoopback($addr)) {
        return ("loopback:" + $port)
    }
    return ("peer:" + $port)
}

function Test-IsMarcoHeartbeat {
    param([byte[]]$Data)
    if ($null -eq $Data) { return $false }
    if ($Data.Length -ne 5 -and $Data.Length -ne 6) { return $false }
    if ($Data[0] -eq 0x4D -and $Data[1] -eq 0x41 -and $Data[2] -eq 0x52 -and $Data[3] -eq 0x43 -and $Data[4] -eq 0x4F) {
        if ($Data.Length -eq 5 -or $Data[5] -eq 0x00) {
            return $true
        }
    }
    return $false
}

function ConvertTo-HexBytes {
    param([byte[]]$Data, [int]$Offset, [int]$Length)
    if ($Length -le 0 -or $Offset -ge $Data.Length) { return "" }
    $actualLen = [Math]::Min($Length, $Data.Length - $Offset)
    $sb = New-Object System.Text.StringBuilder ($actualLen * 3)
    for ($i = 0; $i -lt $actualLen; $i++) {
        if ($i -gt 0) { [void]$sb.Append(" ") }
        [void]$sb.Append($Data[$Offset + $i].ToString("x2", $Script:Culture))
    }
    return $sb.ToString()
}

function Get-SanitizedFloat {
    param([float]$Value)
    if ([float]::IsNaN($Value) -or [float]::IsInfinity($Value)) {
        return 0.0
    }
    return [double]$Value
}

function Parse-PicoBody {
    param([byte[]]$Data, [int]$Offset)

    $faceTs = [System.BitConverter]::ToInt64($Data, $Offset)
    $shapes = New-Object double[] 52
    for ($i = 0; $i -lt 52; $i++) {
        $v = [System.BitConverter]::ToSingle($Data, $Offset + 8 + ($i * 4))
        $shapes[$i] = Get-SanitizedFloat $v
    }

    $extraVisemes = New-Object double[] 20
    for ($i = 0; $i -lt 20; $i++) {
        $v = [System.BitConverter]::ToSingle($Data, $Offset + 216 + ($i * 4))
        $extraVisemes[$i] = Get-SanitizedFloat $v
    }

    $validity = New-Object double[] 10
    for ($i = 0; $i -lt 10; $i++) {
        $v = [System.BitConverter]::ToSingle($Data, $Offset + 296 + ($i * 4))
        $validity[$i] = Get-SanitizedFloat $v
    }

    $laughing = Get-SanitizedFloat ([System.BitConverter]::ToSingle($Data, $Offset + 336))

    $emotion = New-Object double[] 10
    for ($i = 0; $i -lt 10; $i++) {
        $v = [System.BitConverter]::ToSingle($Data, $Offset + 340 + ($i * 4))
        $emotion[$i] = Get-SanitizedFloat $v
    }

    $reservedNonZero = 0
    $reservedEnd = $Offset + 892
    for ($i = $Offset + 380; $i -lt $reservedEnd; $i++) {
        if ($Data[$i] -ne 0) {
            $reservedNonZero++
        }
    }

    return @{
        face_ts = $faceTs
        shapes = $shapes
        extra_visemes = $extraVisemes
        validity = $validity
        laughing = $laughing
        emotion = $emotion
        reserved_nonzero_count = $reservedNonZero
    }
}

function Parse-PicoDatagram {
    param(
        [int]$Port,
        [byte[]]$Data,
        [double]$RecvMono,
        [string]$SenderTag
    )

    $length = $Data.Length
    $rec = @{
        t = $RecvMono
        port = $Port
        len = $length
        sender = $SenderTag
        format = "Unknown"
        header = $null
        trailing_hex = ""
        body = $null
        stage = ""
    }

    if ($Port -eq 29765 -and $length -ge 908) {
        $sc1 = [int]$Data[0]
        $sc2 = [int]$Data[1]
        $ttype = [int]$Data[2]
        $subtype = [int]$Data[3]
        $mpack = [int]$Data[4]
        $cidx = [int]$Data[5]
        $ver = [int][System.BitConverter]::ToUInt16($Data, 6)
        $transportTs = [System.BitConverter]::ToUInt64($Data, 8)
        $rec.format = "StreamingHeader16"
        $rec.header = @{
            hex16 = (ConvertTo-HexBytes -Data $Data -Offset 0 -Length 16)
            startCode1 = $sc1
            startCode2 = $sc2
            trackingType = $ttype
            subType = $subtype
            multiPack = $mpack
            currentIndex = $cidx
            version = $ver
            transportTs = $transportTs
        }
        if ($length -gt 908) {
            $rec.trailing_hex = ConvertTo-HexBytes -Data $Data -Offset 908 -Length ($length - 908)
        }
        if ($ttype -eq 2) {
            $rec.body = Parse-PicoBody -Data $Data -Offset 16
        }
    } elseif ($Port -eq 29763 -and $length -eq 892) {
        $rec.format = "StreamingBodyOnly"
        $rec.body = Parse-PicoBody -Data $Data -Offset 0
    }

    return $rec
}

function Escape-JsonString {
    param([string]$Text)
    if ($null -eq $Text) { return "" }
    $escaped = $Text.Replace("\", "\\").Replace('"', '\"').Replace("`r", "\r").Replace("`n", "\n").Replace("`t", "\t")
    return $escaped
}

function Append-JsonFloatArray {
    param([System.Text.StringBuilder]$Sb, [double[]]$Values)
    [void]$Sb.Append("[")
    for ($i = 0; $i -lt $Values.Length; $i++) {
        if ($i -gt 0) { [void]$Sb.Append(",") }
        [void]$Sb.Append($Values[$i].ToString("0.######", $Script:Culture))
    }
    [void]$Sb.Append("]")
}

function Format-JsonlLine {
    param([hashtable]$Rec)
    $sb = New-Object System.Text.StringBuilder 2048
    [void]$sb.Append("{")
    [void]$sb.Append('"t":').Append($Rec.t.ToString("0.######", $Script:Culture))
    [void]$sb.Append(',"port":').Append($Rec.port)
    [void]$sb.Append(',"len":').Append($Rec.len)
    [void]$sb.Append(',"sender":"').Append((Escape-JsonString $Rec.sender)).Append('"')
    [void]$sb.Append(',"format":"').Append((Escape-JsonString $Rec.format)).Append('"')
    if (-not [string]::IsNullOrEmpty($Rec.stage)) {
        [void]$sb.Append(',"stage":"').Append((Escape-JsonString $Rec.stage)).Append('"')
    }
    if ($null -ne $Rec.header) {
        $h = $Rec.header
        [void]$sb.Append(',"header":{')
        [void]$sb.Append('"hex16":"').Append((Escape-JsonString $h.hex16)).Append('"')
        [void]$sb.Append(',"startCode1":').Append($h.startCode1)
        [void]$sb.Append(',"startCode2":').Append($h.startCode2)
        [void]$sb.Append(',"trackingType":').Append($h.trackingType)
        [void]$sb.Append(',"subType":').Append($h.subType)
        [void]$sb.Append(',"multiPack":').Append($h.multiPack)
        [void]$sb.Append(',"currentIndex":').Append($h.currentIndex)
        [void]$sb.Append(',"version":').Append($h.version)
        [void]$sb.Append(',"transportTs":').Append($h.transportTs.ToString($Script:Culture))
        [void]$sb.Append("}")
        [void]$sb.Append(',"trailing_hex":"').Append((Escape-JsonString $Rec.trailing_hex)).Append('"')
    }
    if ($null -ne $Rec.body) {
        $b = $Rec.body
        [void]$sb.Append(',"body":{')
        [void]$sb.Append('"face_ts":').Append($b.face_ts.ToString($Script:Culture))
        [void]$sb.Append(',"shapes":')
        Append-JsonFloatArray -Sb $sb -Values $b.shapes
        [void]$sb.Append(',"extra_visemes":')
        Append-JsonFloatArray -Sb $sb -Values $b.extra_visemes
        [void]$sb.Append(',"validity":')
        Append-JsonFloatArray -Sb $sb -Values $b.validity
        [void]$sb.Append(',"laughing":').Append($b.laughing.ToString("0.######", $Script:Culture))
        [void]$sb.Append(',"emotion":')
        Append-JsonFloatArray -Sb $sb -Values $b.emotion
        [void]$sb.Append(',"reserved_nonzero_count":').Append($b.reserved_nonzero_count)
        [void]$sb.Append("}")
    }
    [void]$sb.Append("}")
    return $sb.ToString()
}

function Get-Percentile {
    param([double[]]$Sorted, [double]$P)
    if ($null -eq $Sorted -or $Sorted.Length -eq 0) { return 0.0 }
    $idx = [int][Math]::Round(($Sorted.Length - 1) * $P)
    if ($idx -lt 0) { $idx = 0 }
    if ($idx -ge $Sorted.Length) { $idx = $Sorted.Length - 1 }
    return [Math]::Round($Sorted[$idx], 2)
}

function Build-CaptureSummary {
    param(
        [System.Collections.ArrayList]$AllRecords,
        [hashtable]$StageMap
    )

    $total = $AllRecords.Count
    if ($total -eq 0) {
        return [ordered]@{ total_packets = 0 }
    }

    $t0 = [double]$AllRecords[0].t
    $t1 = [double]$AllRecords[$total - 1].t
    $duration = [Math]::Max($t1 - $t0, 0.000001)

    $dtsList = New-Object System.Collections.Generic.List[double]
    for ($i = 1; $i -lt $total; $i++) {
        $dtsList.Add(([double]$AllRecords[$i].t - [double]$AllRecords[$i - 1].t) * 1000.0)
    }
    $dtsArr = $dtsList.ToArray()
    [Array]::Sort($dtsArr)

    $ports = @{}
    $formats = @{}
    $lengths = @{}
    $headersSeen = @{}
    $trailingSeen = @{}

    $shapeMin = New-Object double[] 52
    $shapeMax = New-Object double[] 52
    $shapeSum = New-Object double[] 52
    $shapeSqSum = New-Object double[] 52
    $shapeCount = New-Object int[] 52
    for ($i = 0; $i -lt 52; $i++) {
        $shapeMin[$i] = [double]::PositiveInfinity
        $shapeMax[$i] = [double]::NegativeInfinity
    }

    $extraNonZero = New-Object int[] 20
    $extraMax = New-Object double[] 20
    $validityNonZero = New-Object int[] 10
    $validityMax = New-Object double[] 10
    $emotionNonZero = New-Object int[] 10
    $emotionMax = New-Object double[] 10
    $laughingMax = 0.0
    $reservedNonZeroFrames = 0

    $faceTsCount = 0
    $faceTsMin = [long]::MaxValue
    $faceTsMax = [long]::MinValue
    $faceTsPrev = [long]::MinValue
    $faceTsDup = 0
    $faceTsBreak = 0

    foreach ($r in $AllRecords) {
        $pKey = [string]$r.port
        if ($ports.ContainsKey($pKey)) { $ports[$pKey]++ } else { $ports[$pKey] = 1 }

        $fKey = [string]$r.format
        if ($formats.ContainsKey($fKey)) { $formats[$fKey]++ } else { $formats[$fKey] = 1 }

        $lKey = [string]$r.len
        if ($lengths.ContainsKey($lKey)) { $lengths[$lKey]++ } else { $lengths[$lKey] = 1 }

        if ($null -ne $r.header) {
            $parts = ([string]$r.header.hex16).Split(" ")
            if ($parts.Length -ge 8) {
                $h8 = ($parts[0..7] -join " ")
                if ($headersSeen.ContainsKey($h8)) { $headersSeen[$h8]++ } else { $headersSeen[$h8] = 1 }
            }
        }
        if (-not [string]::IsNullOrEmpty($r.trailing_hex)) {
            $th = [string]$r.trailing_hex
            if ($trailingSeen.ContainsKey($th)) { $trailingSeen[$th]++ } else { $trailingSeen[$th] = 1 }
        }

        $b = $r.body
        if ($null -eq $b) { continue }

        $fts = [long]$b.face_ts
        if ($faceTsCount -gt 0) {
            if ($fts -lt $faceTsPrev) { $faceTsBreak++ }
            elseif ($fts -eq $faceTsPrev) { $faceTsDup++ }
        }
        $faceTsPrev = $fts
        if ($fts -lt $faceTsMin) { $faceTsMin = $fts }
        if ($fts -gt $faceTsMax) { $faceTsMax = $fts }
        $faceTsCount++

        $sh = $b.shapes
        for ($i = 0; $i -lt 52; $i++) {
            $v = [double]$sh[$i]
            if ($v -lt $shapeMin[$i]) { $shapeMin[$i] = $v }
            if ($v -gt $shapeMax[$i]) { $shapeMax[$i] = $v }
            $shapeSum[$i] += $v
            $shapeSqSum[$i] += ($v * $v)
            $shapeCount[$i]++
        }

        $ev = $b.extra_visemes
        for ($i = 0; $i -lt 20; $i++) {
            $av = [Math]::Abs([double]$ev[$i])
            if ($av -gt 0.000001) {
                $extraNonZero[$i]++
                if ($av -gt $extraMax[$i]) { $extraMax[$i] = $av }
            }
        }

        $vv = $b.validity
        for ($i = 0; $i -lt 10; $i++) {
            $av = [Math]::Abs([double]$vv[$i])
            if ($av -gt 0.000001) {
                $validityNonZero[$i]++
                if ($av -gt $validityMax[$i]) { $validityMax[$i] = $av }
            }
        }

        $em = $b.emotion
        for ($i = 0; $i -lt 10; $i++) {
            $av = [Math]::Abs([double]$em[$i])
            if ($av -gt 0.000001) {
                $emotionNonZero[$i]++
                if ($av -gt $emotionMax[$i]) { $emotionMax[$i] = $av }
            }
        }

        $al = [Math]::Abs([double]$b.laughing)
        if ($al -gt $laughingMax) { $laughingMax = $al }
        if ([int]$b.reserved_nonzero_count -gt 0) { $reservedNonZeroFrames++ }
    }

    $channelStats = [ordered]@{}
    $deadChannels = New-Object System.Collections.ArrayList
    $weakChannels = New-Object System.Collections.ArrayList

    for ($i = 0; $i -lt 52; $i++) {
        $name = $Script:PicoShapes[$i]
        $cnt = $shapeCount[$i]
        if ($cnt -gt 0) {
            $mean = $shapeSum[$i] / $cnt
            $variance = [Math]::Max(0.0, ($shapeSqSum[$i] / $cnt) - ($mean * $mean))
            $std = [Math]::Sqrt($variance)
            $minV = $shapeMin[$i]
            $maxV = $shapeMax[$i]
            $channelStats[$name] = [ordered]@{
                min = [Math]::Round($minV, 5)
                max = [Math]::Round($maxV, 5)
                mean = [Math]::Round($mean, 5)
                std = [Math]::Round($std, 5)
                range = [Math]::Round($maxV - $minV, 5)
            }
            if ($maxV -le 0.00001) { [void]$deadChannels.Add($name) }
            elseif ($maxV -lt 0.15) { [void]$weakChannels.Add($name) }
        } else {
            $channelStats[$name] = [ordered]@{ min = 0.0; max = 0.0; mean = 0.0; std = 0.0; range = 0.0 }
            [void]$deadChannels.Add($name)
        }
    }

    $stageSummary = [ordered]@{}
    $neutralDrift = New-Object System.Collections.ArrayList

    foreach ($st in $Script:SampleStages) {
        $key = $st.Key
        $recs = $StageMap[$key]
        if ($null -eq $recs) { continue }

        $sMin = New-Object double[] 52
        $sMax = New-Object double[] 52
        $sSum = New-Object double[] 52
        $sCnt = New-Object int[] 52
        for ($i = 0; $i -lt 52; $i++) {
            $sMin[$i] = [double]::PositiveInfinity
            $sMax[$i] = [double]::NegativeInfinity
        }

        foreach ($r in $recs) {
            if ($null -eq $r.body) { continue }
            $sh = $r.body.shapes
            for ($i = 0; $i -lt 52; $i++) {
                $v = [double]$sh[$i]
                if ($v -lt $sMin[$i]) { $sMin[$i] = $v }
                if ($v -gt $sMax[$i]) { $sMax[$i] = $v }
                $sSum[$i] += $v
                $sCnt[$i]++
            }
        }

        $items = New-Object System.Collections.ArrayList
        for ($i = 0; $i -lt 52; $i++) {
            if ($sCnt[$i] -gt 0) {
                $meanV = [Math]::Round($sSum[$i] / $sCnt[$i], 4)
                $maxV = [Math]::Round($sMax[$i], 4)
                $minV = [Math]::Round($sMin[$i], 4)
                $obj = [ordered]@{
                    channel = $Script:PicoShapes[$i]
                    mean = $meanV
                    max = $maxV
                    min = $minV
                }
                [void]$items.Add($obj)
                if ($key -eq "neutral" -and $meanV -ge 0.03) {
                    [void]$neutralDrift.Add($obj)
                }
            }
        }

        $top10 = @($items | Sort-Object -Property @{ Expression = { $_.max }; Descending = $true } | Select-Object -First 10)
        $stageSummary[$key] = [ordered]@{
            packets = $recs.Count
            top10 = $top10
        }
    }

    $neutralDriftSorted = @($neutralDrift | Sort-Object -Property @{ Expression = { $_.mean }; Descending = $true })

    $asymmetry = New-Object System.Collections.ArrayList
    foreach ($pair in $Script:LrPairs) {
        $lName = $pair[0]
        $rName = $pair[1]
        $lm = [double]$channelStats[$lName].max
        $rm = [double]$channelStats[$rName].max
        $diff = [Math]::Abs($lm - $rm)
        if ([Math]::Max($lm, $rm) -gt 0.05 -and $diff -ge 0.12) {
            [void]$asymmetry.Add([ordered]@{
                pair = ($lName + " / " + $rName)
                left_max = $lm
                right_max = $rm
                abs_diff = [Math]::Round($diff, 4)
            })
        }
    }
    $asymmetrySorted = @($asymmetry | Sort-Object -Property @{ Expression = { $_.abs_diff }; Descending = $true })

    $extraList = @()
    for ($i = 0; $i -lt 20; $i++) {
        if ($extraNonZero[$i] -gt 0) {
            $extraList += [ordered]@{ slot = (52 + $i); nonzero_frames = $extraNonZero[$i]; max_abs = [Math]::Round($extraMax[$i], 5) }
        }
    }
    $valList = @()
    for ($i = 0; $i -lt 10; $i++) {
        if ($validityNonZero[$i] -gt 0) {
            $valList += [ordered]@{ idx = $i; nonzero_frames = $validityNonZero[$i]; max_abs = [Math]::Round($validityMax[$i], 5) }
        }
    }
    $emoList = @()
    for ($i = 0; $i -lt 10; $i++) {
        if ($emotionNonZero[$i] -gt 0) {
            $emoList += [ordered]@{ idx = $i; nonzero_frames = $emotionNonZero[$i]; max_abs = [Math]::Round($emotionMax[$i], 5) }
        }
    }

    $avgHz = 0.0
    if ($total -gt 1) {
        $avgHz = [Math]::Round(($total - 1) / $duration, 2)
    }

    $maxDt = 0.0
    if ($dtsArr.Length -gt 0) {
        $maxDt = [Math]::Round($dtsArr[$dtsArr.Length - 1], 2)
    }

    return [ordered]@{
        collector = ("VRCFT-PicoSpacePro GUI v" + $Script:CollectorVersion)
        total_packets = $total
        duration_sec = [Math]::Round($duration, 2)
        avg_hz = $avgHz
        dt_ms = [ordered]@{
            p50 = (Get-Percentile -Sorted $dtsArr -P 0.50)
            p95 = (Get-Percentile -Sorted $dtsArr -P 0.95)
            p99 = (Get-Percentile -Sorted $dtsArr -P 0.99)
            max = $maxDt
        }
        ports = $ports
        formats = $formats
        lengths = $lengths
        header_first8_hex = $headersSeen
        trailing_bytes_hex = $trailingSeen
        face_ts_stats = [ordered]@{
            samples = $faceTsCount
            min = $(if ($faceTsCount -gt 0) { $faceTsMin } else { 0 })
            max = $(if ($faceTsCount -gt 0) { $faceTsMax } else { 0 })
            duplicates = $faceTsDup
            monotonic_breaks = $faceTsBreak
        }
        extra_visemes_nonzero = $extraList
        validity_nonzero = $valList
        emotion_nonzero = $emoList
        laughing_max = [Math]::Round($laughingMax, 5)
        reserved_nonzero_frames = $reservedNonZeroFrames
        dead_channels = @($deadChannels)
        weak_channels = @($weakChannels)
        neutral_drift = $neutralDriftSorted
        asymmetry_alerts = $asymmetrySorted
        stages = $stageSummary
        channels = $channelStats
    }
}

function Render-ReportMarkdown {
    param(
        [System.Collections.IDictionary]$Summary,
        [string]$TimestampStr,
        [string]$UserNote
    )

    $sb = New-Object System.Text.StringBuilder 8192
    [void]$sb.AppendLine("# PICO Space Pro 面捕协议与通道体检报告（sample / $TimestampStr）")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("- **采集工具 / Collector**：``VRCFT-PicoSpacePro GUI v$($Script:CollectorVersion)``")
    if (-not [string]::IsNullOrWhiteSpace($UserNote)) {
        $cleanNote = $UserNote.Replace("`r", " ").Replace("`n", " ").Trim()
        [void]$sb.AppendLine("- **PICO Connect 版本 / 备注**：``$cleanNote``")
    }
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 1. 协议与传输体检")
    [void]$sb.AppendLine("- **总包数 / 时长 / 平均帧率**：``$($Summary.total_packets)`` 包 / ``$($Summary.duration_sec.ToString('0.##', $Script:Culture)) s`` / **``$($Summary.avg_hz.ToString('0.##', $Script:Culture)) Hz``**")
    [void]$sb.AppendLine("- **帧间隔 (ms)**：P50=``$($Summary.dt_ms.p50.ToString('0.##', $Script:Culture))``，P95=``$($Summary.dt_ms.p95.ToString('0.##', $Script:Culture))``，P99=``$($Summary.dt_ms.p99.ToString('0.##', $Script:Culture))``，Max=``$($Summary.dt_ms.max.ToString('0.##', $Script:Culture))``")
    [void]$sb.AppendLine("- **格式与包长**：``$($Summary.formats | ConvertTo-Json -Compress)`` / ``$($Summary.lengths | ConvertTo-Json -Compress)``")
    [void]$sb.AppendLine("- **faceTimestamp**：samples=``$($Summary.face_ts_stats.samples)``, duplicates=``$($Summary.face_ts_stats.duplicates)``, breaks=``$($Summary.face_ts_stats.monotonic_breaks)``")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 2. 通道异常摘要")
    $deadText = if ($Summary.dead_channels.Count -gt 0) { $Summary.dead_channels -join ", " } else { "无" }
    $weakText = if ($Summary.weak_channels.Count -gt 0) { $Summary.weak_channels -join ", " } else { "无" }
    [void]$sb.AppendLine("- **全程恒为 0 通道（$($Summary.dead_channels.Count) 个）**：``$deadText``")
    [void]$sb.AppendLine("- **极弱通道（0 < max < 0.15，共 $($Summary.weak_channels.Count) 个）**：``$weakText``")

    if ($Summary.neutral_drift.Count -gt 0) {
        [void]$sb.AppendLine("- **静息零点漂移（neutral 均值 >= 0.03，共 $($Summary.neutral_drift.Count) 个）**：")
        foreach ($d in $Summary.neutral_drift) {
            [void]$sb.AppendLine("  - ``$($d.channel)``: mean=``$($d.mean.ToString('0.0000', $Script:Culture))``, min=``$($d.min.ToString('0.0000', $Script:Culture))``, max=``$($d.max.ToString('0.0000', $Script:Culture))``")
        }
    }

    if ($Summary.asymmetry_alerts.Count -gt 0) {
        [void]$sb.AppendLine("- **左右峰值不对称（差值 >= 0.12）**：")
        foreach ($a in $Summary.asymmetry_alerts) {
            [void]$sb.AppendLine("  - ``$($a.pair)``: L=``$($a.left_max.ToString('0.0000', $Script:Culture))``, R=``$($a.right_max.ToString('0.0000', $Script:Culture))``, diff=``$($a.abs_diff.ToString('0.0000', $Script:Culture))``")
        }
    }

    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 3. 各标准动作 Top 10 激活通道")
    foreach ($st in $Script:SampleStages) {
        $key = $st.Key
        if (-not $Summary.stages.Contains($key)) { continue }
        $stData = $Summary.stages[$key]
        [void]$sb.AppendLine("### $($st.TitleZh)（``$key``，$($stData.packets) 包）")
        [void]$sb.AppendLine("| 通道 | 峰值 (max) | 均值 (mean) | 最小 (min) |")
        [void]$sb.AppendLine("|---|---:|---:|---:|")
        foreach ($item in $stData.top10) {
            [void]$sb.AppendLine("| ``$($item.channel)`` | $($item.max.ToString('0.0000', $Script:Culture)) | $($item.mean.ToString('0.0000', $Script:Culture)) | $($item.min.ToString('0.0000', $Script:Culture)) |")
        }
    }

    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 4. 全 52 通道总览（按峰值降序）")
    [void]$sb.AppendLine("| 通道 | 峰值 (max) | 均值 (mean) | 最小 (min) | 跨度 (range) |")
    [void]$sb.AppendLine("|---|---:|---:|---:|---:|")
    $sortedChannels = @($Summary.channels.GetEnumerator() | Sort-Object -Property @{ Expression = { $_.Value.max }; Descending = $true })
    foreach ($entry in $sortedChannels) {
        $s = $entry.Value
        [void]$sb.AppendLine("| ``$($entry.Key)`` | $($s.max.ToString('0.0000', $Script:Culture)) | $($s.mean.ToString('0.0000', $Script:Culture)) | $($s.min.ToString('0.0000', $Script:Culture)) | $($s.range.ToString('0.0000', $Script:Culture)) |")
    }
    [void]$sb.AppendLine("")
    return $sb.ToString()
}

function Close-UdpListeners {
    foreach ($entry in $Script:UdpClients) {
        try { $entry.Client.Close() } catch { }
        try { $entry.Client.Dispose() } catch { }
    }
    $Script:UdpClients.Clear()
    $Script:Port29765Bound = $false
    $Script:Port29763Bound = $false
}

function Start-UdpListeners {
    Close-UdpListeners
    $Script:LastBindError = ""

    # PICO Connect sends to this PC only. Loopback also avoids the Windows Firewall prompt.
    foreach ($p in @(29765, 29763)) {
        try {
            $udp = New-Object System.Net.Sockets.UdpClient
            $udp.Client.ReceiveBufferSize = 262144
            $udp.Client.Bind((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $p)))
            [void]$Script:UdpClients.Add(@{ Port = $p; Client = $udp })
            if ($p -eq 29765) { $Script:Port29765Bound = $true }
            if ($p -eq 29763) { $Script:Port29763Bound = $true }
        } catch {
            if ($p -eq 29765) {
                $Script:LastBindError = $_.Exception.Message
            }
        }
    }
}

function Get-RunningVrcftProcesses {
    $list = New-Object System.Collections.ArrayList
    foreach ($name in @("VRCFaceTracking", "VRCFaceTracking.ModuleProcess")) {
        $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
        if ($null -ne $procs) {
            foreach ($p in $procs) {
                [void]$list.Add($p)
            }
        }
    }
    return $list
}

#endregion

#region WPF XAML UI

[xml]$Xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="VRCFT-PicoSpacePro v1.5.1 — 校准表情采样器 / Calibration Collector"
        Width="940" Height="760" MinWidth="820" MinHeight="640"
        WindowStartupLocation="CenterScreen"
        Background="#0F172A" Foreground="#F8FAFC"
        FontFamily="Segoe UI, Microsoft YaHei UI, sans-serif">
    <Window.Resources>
        <Style x:Key="CardBorder" TargetType="Border">
            <Setter Property="Background" Value="#1E293B"/>
            <Setter Property="BorderBrush" Value="#334155"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="CornerRadius" Value="12"/>
            <Setter Property="Padding" Value="16"/>
        </Style>
        <Style x:Key="PrimaryButton" TargetType="Button">
            <Setter Property="Background" Value="#38BDF8"/>
            <Setter Property="Foreground" Value="#0F172A"/>
            <Setter Property="FontWeight" Value="Bold"/>
            <Setter Property="FontSize" Value="15"/>
            <Setter Property="Padding" Value="18,10"/>
            <Setter Property="BorderThickness" Value="0"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="bg" Background="{TemplateBinding Background}" CornerRadius="8" Padding="{TemplateBinding Padding}">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="bg" Property="Background" Value="#7DD3FC"/>
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter TargetName="bg" Property="Background" Value="#334155"/>
                                <Setter Property="Foreground" Value="#94A3B8"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key="SecondaryButton" TargetType="Button">
            <Setter Property="Background" Value="#334155"/>
            <Setter Property="Foreground" Value="#F8FAFC"/>
            <Setter Property="FontWeight" Value="SemiBold"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="Padding" Value="14,8"/>
            <Setter Property="BorderThickness" Value="0"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="bg" Background="{TemplateBinding Background}" CornerRadius="8" Padding="{TemplateBinding Padding}">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="bg" Property="Background" Value="#475569"/>
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter TargetName="bg" Property="Opacity" Value="0.45"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key="DangerButton" TargetType="Button">
            <Setter Property="Background" Value="#EF4444"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontWeight" Value="Bold"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="Padding" Value="14,7"/>
            <Setter Property="BorderThickness" Value="0"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="bg" Background="{TemplateBinding Background}" CornerRadius="8" Padding="{TemplateBinding Padding}">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="bg" Property="Background" Value="#F87171"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key="LiveBar" TargetType="ProgressBar">
            <Setter Property="Height" Value="12"/>
            <Setter Property="Minimum" Value="0"/>
            <Setter Property="Maximum" Value="1"/>
            <Setter Property="Background" Value="#0F172A"/>
            <Setter Property="Foreground" Value="#38BDF8"/>
            <Setter Property="BorderThickness" Value="0"/>
        </Style>
    </Window.Resources>

    <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
        <Grid Margin="20">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
                <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>

            <!-- SECTION A: Connection & Port Preflight Header -->
            <Border Grid.Row="0" Style="{StaticResource CardBorder}" Margin="0,0,0,14">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto"/>
                        <RowDefinition Height="Auto"/>
                    </Grid.RowDefinitions>
                    <DockPanel Grid.Row="0" LastChildFill="True">
                        <StackPanel DockPanel.Dock="Right" Orientation="Horizontal" VerticalAlignment="Center">
                            <Border x:Name="StatusPill" Background="#334155" CornerRadius="14" Padding="12,5" Margin="0,0,10,0">
                                <StackPanel Orientation="Horizontal">
                                    <Ellipse x:Name="StatusDot" Width="10" Height="10" Fill="#F59E0B" VerticalAlignment="Center" Margin="0,0,8,0"/>
                                    <TextBlock x:Name="StatusText" Text="Waiting for UDP 29765 / 29763" FontSize="13" FontWeight="SemiBold" Foreground="#F8FAFC"/>
                                </StackPanel>
                            </Border>
                            <Button x:Name="StopVrcftBtn" Content="关闭 VRCFT / Stop VRCFT" Style="{StaticResource DangerButton}" Visibility="Collapsed"/>
                        </StackPanel>
                        <StackPanel VerticalAlignment="Center">
                            <TextBlock Text="PICO Space Pro 校准表情采样器" FontSize="22" FontWeight="Bold" Foreground="#F8FAFC"/>
                            <TextBlock Text="VRCFT-PicoSpacePro v1.5.1 · Zero-Python Calibration Collector" FontSize="12" Foreground="#94A3B8" Margin="0,2,0,0"/>
                        </StackPanel>
                    </DockPanel>

                    <Border x:Name="PortAlertBanner" Grid.Row="1" Background="#451A03" BorderBrush="#F59E0B" BorderThickness="1" CornerRadius="8" Padding="10,8" Margin="0,12,0,0" Visibility="Collapsed">
                        <TextBlock x:Name="PortAlertText" TextWrapping="Wrap" FontSize="13" Foreground="#FDE68A"
                                   Text="检测到 VRCFaceTracking 正在运行或 UDP 29765 被占用。请点击右上角「关闭 VRCFT / Stop VRCFT」以释放端口。"/>
                    </Border>
                </Grid>
            </Border>

            <!-- SECTION B: Live Visual Preview Bars -->
            <Border Grid.Row="1" Style="{StaticResource CardBorder}" Margin="0,0,0,14">
                <StackPanel>
                    <DockPanel Margin="0,0,0,10">
                        <TextBlock x:Name="LiveStatsText" DockPanel.Dock="Right" Text="0 packets · 0.0 Hz" FontSize="12" Foreground="#94A3B8" VerticalAlignment="Center"/>
                        <TextBlock Text="实时信号预览 / Live Signal Preview" FontSize="15" FontWeight="Bold" Foreground="#38BDF8"/>
                    </DockPanel>

                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="18"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="Auto"/>
                        </Grid.RowDefinitions>

                        <!-- Row 0 Left: EyeBlink L / R -->
                        <StackPanel Grid.Row="0" Grid.Column="0" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValBlink" DockPanel.Dock="Right" Text="L 0.00 / R 0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="左/右闭眼 · EyeBlink L / R" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="6"/>
                                    <ColumnDefinition Width="*"/>
                                </Grid.ColumnDefinitions>
                                <ProgressBar x:Name="BarBlinkL" Grid.Column="0" Style="{StaticResource LiveBar}"/>
                                <ProgressBar x:Name="BarBlinkR" Grid.Column="2" Style="{StaticResource LiveBar}"/>
                            </Grid>
                        </StackPanel>

                        <!-- Row 0 Right: JawOpen -->
                        <StackPanel Grid.Row="0" Grid.Column="2" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValJaw" DockPanel.Dock="Right" Text="0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="张嘴 · JawOpen" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <ProgressBar x:Name="BarJaw" Style="{StaticResource LiveBar}"/>
                        </StackPanel>

                        <!-- Row 1 Left: EyeLook Up / Down -->
                        <StackPanel Grid.Row="1" Grid.Column="0" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValGazeY" DockPanel.Dock="Right" Text="U 0.00 / D 0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="视线 上/下 · EyeLook Up / Down" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="6"/>
                                    <ColumnDefinition Width="*"/>
                                </Grid.ColumnDefinitions>
                                <ProgressBar x:Name="BarGazeUp" Grid.Column="0" Style="{StaticResource LiveBar}"/>
                                <ProgressBar x:Name="BarGazeDown" Grid.Column="2" Style="{StaticResource LiveBar}"/>
                            </Grid>
                        </StackPanel>

                        <!-- Row 1 Right: MouthSmile -->
                        <StackPanel Grid.Row="1" Grid.Column="2" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValSmile" DockPanel.Dock="Right" Text="0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="微笑 · MouthSmile" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <ProgressBar x:Name="BarSmile" Style="{StaticResource LiveBar}"/>
                        </StackPanel>

                        <!-- Row 2 Left: EyeLook Left / Right -->
                        <StackPanel Grid.Row="2" Grid.Column="0" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValGazeX" DockPanel.Dock="Right" Text="L 0.00 / R 0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="视线 左/右 · EyeLook Left / Right" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="6"/>
                                    <ColumnDefinition Width="*"/>
                                </Grid.ColumnDefinitions>
                                <ProgressBar x:Name="BarGazeLeft" Grid.Column="0" Style="{StaticResource LiveBar}"/>
                                <ProgressBar x:Name="BarGazeRight" Grid.Column="2" Style="{StaticResource LiveBar}"/>
                            </Grid>
                        </StackPanel>

                        <!-- Row 2 Right: MouthPucker -->
                        <StackPanel Grid.Row="2" Grid.Column="2" Margin="0,0,0,8">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValPucker" DockPanel.Dock="Right" Text="0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="撅嘴 · MouthPucker" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <ProgressBar x:Name="BarPucker" Style="{StaticResource LiveBar}"/>
                        </StackPanel>

                        <!-- Row 3 Left: CheekPuff -->
                        <StackPanel Grid.Row="3" Grid.Column="0">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValCheek" DockPanel.Dock="Right" Text="0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="鼓腮 · CheekPuff" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <ProgressBar x:Name="BarCheek" Style="{StaticResource LiveBar}"/>
                        </StackPanel>

                        <!-- Row 3 Right: TongueOut -->
                        <StackPanel Grid.Row="3" Grid.Column="2">
                            <DockPanel Margin="0,0,0,3">
                                <TextBlock x:Name="ValTongue" DockPanel.Dock="Right" Text="0.00" FontSize="12" Foreground="#CBD5E1"/>
                                <TextBlock Text="吐舌 · TongueOut" FontSize="13" Foreground="#E2E8F0"/>
                            </DockPanel>
                            <ProgressBar x:Name="BarTongue" Style="{StaticResource LiveBar}" Foreground="#22C55E"/>
                        </StackPanel>
                    </Grid>
                </StackPanel>
            </Border>

            <!-- SECTION C: 10-Stage Guided Recording Panel / Completion Card -->
            <Border Grid.Row="2" Style="{StaticResource CardBorder}" Margin="0,0,0,14">
                <Grid>
                    <!-- Recording Panel -->
                    <StackPanel x:Name="RecordingPanel" Visibility="Visible">
                        <DockPanel Margin="0,0,0,10">
                            <TextBlock x:Name="StepCounterText" DockPanel.Dock="Right" Text="Step 0 / 10" FontSize="15" FontWeight="Bold" Foreground="#38BDF8"/>
                            <TextBlock Text="10 步引导式标准表情采样 / 10-Stage Guided Capture" FontSize="15" FontWeight="Bold" Foreground="#F8FAFC"/>
                        </DockPanel>

                        <Border Background="#0F172A" BorderBrush="#334155" BorderThickness="1" CornerRadius="10" Padding="18" Margin="0,0,0,12">
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="Auto"/>
                                </Grid.ColumnDefinitions>
                                <StackPanel Grid.Column="0" VerticalAlignment="Center" Margin="0,0,16,0">
                                    <TextBlock x:Name="PhaseBadgeText" Text="就绪 / READY" FontSize="12" FontWeight="Bold" Foreground="#38BDF8"/>
                                    <TextBlock x:Name="StageTitleText" Text="等待面捕数据流..." FontSize="26" FontWeight="Bold" Foreground="#F8FAFC" Margin="0,4,0,4"/>
                                    <TextBlock x:Name="StageTipText" Text="请先启动 SteamVR 并戴上头显 / Please launch SteamVR first" FontSize="15" Foreground="#CBD5E1" TextWrapping="Wrap"/>
                                </StackPanel>
                                <Border Grid.Column="1" Background="#1E293B" CornerRadius="10" Padding="18,10" MinWidth="112" VerticalAlignment="Center">
                                    <StackPanel HorizontalAlignment="Center">
                                        <TextBlock x:Name="CountdownText" Text="--" FontSize="36" FontWeight="Bold" Foreground="#38BDF8" HorizontalAlignment="Center"/>
                                        <TextBlock x:Name="CountdownSubText" Text="秒 / sec" FontSize="11" Foreground="#94A3B8" HorizontalAlignment="Center"/>
                                    </StackPanel>
                                </Border>
                            </Grid>
                        </Border>

                        <ProgressBar x:Name="StageProgressBar" Height="10" Minimum="0" Maximum="100" Value="0" Background="#0F172A" Foreground="#22C55E" BorderThickness="0" Margin="0,0,0,14"/>

                        <DockPanel Margin="0,0,0,14">
                            <TextBlock DockPanel.Dock="Left" Text="PICO Connect 版本 / 备注 (可选):" FontSize="13" Foreground="#94A3B8" VerticalAlignment="Center" Margin="0,0,10,0"/>
                            <TextBox x:Name="NotesTextBox" Background="#0F172A" Foreground="#F8FAFC" BorderBrush="#334155" BorderThickness="1"
                                     Padding="8,6" FontSize="13" CaretBrush="#38BDF8"
                                     ToolTip="例如: PICO Connect 20.6.7 TMP (仅写入 report.md 头部元数据，绝不含个人信息)"/>
                        </DockPanel>

                        <StackPanel Orientation="Horizontal">
                            <Button x:Name="StartCaptureBtn" Content="开始 1 分钟采样 / Start Capture" Style="{StaticResource PrimaryButton}" IsEnabled="False" Margin="0,0,10,0"/>
                            <Button x:Name="RedoStepBtn" Content="重录当前步 / Redo Step" Style="{StaticResource SecondaryButton}" IsEnabled="False" Margin="0,0,10,0"/>
                            <Button x:Name="CancelCaptureBtn" Content="取消 / Cancel" Style="{StaticResource SecondaryButton}" IsEnabled="False"/>
                        </StackPanel>
                    </StackPanel>

                    <!-- Completion Summary Card -->
                    <StackPanel x:Name="CompletionPanel" Visibility="Collapsed">
                        <TextBlock Text="10 步标准采样已完成并自动打包 / Capture Complete!" FontSize="22" FontWeight="Bold" Foreground="#22C55E" Margin="0,0,0,8"/>
                        <TextBlock x:Name="CompletionSummaryText" FontSize="14" Foreground="#E2E8F0" TextWrapping="Wrap" Margin="0,0,0,10"/>
                        <Border Background="#0F172A" BorderBrush="#22C55E" BorderThickness="1" CornerRadius="8" Padding="12" Margin="0,0,0,14">
                            <StackPanel>
                                <TextBlock Text="已生成打包文件 / Ready-to-Send ZIP:" FontSize="12" Foreground="#94A3B8"/>
                                <TextBlock x:Name="CompletionZipPathText" FontSize="13" FontWeight="SemiBold" Foreground="#38BDF8" TextWrapping="Wrap" Margin="0,4,0,0"/>
                            </StackPanel>
                        </Border>
                        <TextBlock Text="可将生成的 ZIP 发送至 gucenfang@icloud.com 帮助优化 PICO Space Pro 默认预设，或直接用于 PspReplayCalibrator 个人校准。"
                                   FontSize="13" Foreground="#CBD5E1" TextWrapping="Wrap" Margin="0,0,0,14"/>
                        <StackPanel Orientation="Horizontal">
                            <Button x:Name="OpenFolderBtn" Content="打开文件夹（已选中 ZIP）/ Open Folder" Style="{StaticResource PrimaryButton}" Margin="0,0,10,0"/>
                            <Button x:Name="CopyEmailBtn" Content="复制投稿邮箱 / Copy gucenfang@icloud.com" Style="{StaticResource SecondaryButton}" Margin="0,0,10,0"/>
                            <Button x:Name="RecordAgainBtn" Content="再次采样 / Record Again" Style="{StaticResource SecondaryButton}"/>
                        </StackPanel>
                    </StackPanel>
                </Grid>
            </Border>

            <!-- SECTION D: Privacy Footer -->
            <Border Grid.Row="3" Background="#0B1220" BorderBrush="#1E293B" BorderThickness="1" CornerRadius="8" Padding="12,8">
                <TextBlock TextWrapping="Wrap" FontSize="12" Foreground="#94A3B8" HorizontalAlignment="Center"
                           Text="隐私承诺 / Privacy: 仅记录 52+20 维纯数值与脱敏时间标签，绝不含图像、视频、音频、IP 或本机信息 / Numeric weights only — NO images, video, audio, IP, or machine info."/>
            </Border>
        </Grid>
    </ScrollViewer>
</Window>
"@

$Reader = New-Object System.Xml.XmlNodeReader $Xaml
$Window = [Windows.Markup.XamlReader]::Load($Reader)

# Resolve named controls
$StatusPill = $Window.FindName("StatusPill")
$StatusDot = $Window.FindName("StatusDot")
$StatusText = $Window.FindName("StatusText")
$StopVrcftBtn = $Window.FindName("StopVrcftBtn")
$PortAlertBanner = $Window.FindName("PortAlertBanner")
$PortAlertText = $Window.FindName("PortAlertText")

$LiveStatsText = $Window.FindName("LiveStatsText")
$ValBlink = $Window.FindName("ValBlink")
$BarBlinkL = $Window.FindName("BarBlinkL")
$BarBlinkR = $Window.FindName("BarBlinkR")
$ValJaw = $Window.FindName("ValJaw")
$BarJaw = $Window.FindName("BarJaw")
$ValGazeY = $Window.FindName("ValGazeY")
$BarGazeUp = $Window.FindName("BarGazeUp")
$BarGazeDown = $Window.FindName("BarGazeDown")
$ValSmile = $Window.FindName("ValSmile")
$BarSmile = $Window.FindName("BarSmile")
$ValGazeX = $Window.FindName("ValGazeX")
$BarGazeLeft = $Window.FindName("BarGazeLeft")
$BarGazeRight = $Window.FindName("BarGazeRight")
$ValPucker = $Window.FindName("ValPucker")
$BarPucker = $Window.FindName("BarPucker")
$ValCheek = $Window.FindName("ValCheek")
$BarCheek = $Window.FindName("BarCheek")
$ValTongue = $Window.FindName("ValTongue")
$BarTongue = $Window.FindName("BarTongue")

$RecordingPanel = $Window.FindName("RecordingPanel")
$CompletionPanel = $Window.FindName("CompletionPanel")
$StepCounterText = $Window.FindName("StepCounterText")
$PhaseBadgeText = $Window.FindName("PhaseBadgeText")
$StageTitleText = $Window.FindName("StageTitleText")
$StageTipText = $Window.FindName("StageTipText")
$CountdownText = $Window.FindName("CountdownText")
$CountdownSubText = $Window.FindName("CountdownSubText")
$StageProgressBar = $Window.FindName("StageProgressBar")
$NotesTextBox = $Window.FindName("NotesTextBox")
$StartCaptureBtn = $Window.FindName("StartCaptureBtn")
$RedoStepBtn = $Window.FindName("RedoStepBtn")
$CancelCaptureBtn = $Window.FindName("CancelCaptureBtn")

$CompletionSummaryText = $Window.FindName("CompletionSummaryText")
$CompletionZipPathText = $Window.FindName("CompletionZipPathText")
$OpenFolderBtn = $Window.FindName("OpenFolderBtn")
$CopyEmailBtn = $Window.FindName("CopyEmailBtn")
$RecordAgainBtn = $Window.FindName("RecordAgainBtn")

$BrushSky = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString("#38BDF8"))
$BrushGreen = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString("#22C55E"))
$BrushAmber = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString("#F59E0B"))
$BrushRed = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString("#EF4444"))

#endregion

#region UI State & Capture Logic

function Update-ConnectionHeader {
    param([double]$NowMono)

    if (($NowMono - $Script:LastVrcftCheckMono) -ge 1.0) {
        $Script:LastVrcftCheckMono = $NowMono
        $vrcft = Get-RunningVrcftProcesses
        $hasVrcft = ($vrcft.Count -gt 0)
        if ($hasVrcft) {
            $StopVrcftBtn.Visibility = [System.Windows.Visibility]::Visible
        } else {
            $StopVrcftBtn.Visibility = [System.Windows.Visibility]::Collapsed
        }

        if (-not $Script:Port29765Bound -and -not $hasVrcft) {
            Start-UdpListeners
        }

        if (-not $Script:Port29765Bound) {
            $PortAlertBanner.Visibility = [System.Windows.Visibility]::Visible
            if ($hasVrcft) {
                $PortAlertText.Text = "检测到 VRCFaceTracking 正在运行且占用 UDP 29765。请点击右上角「关闭 VRCFT / Stop VRCFT」以自动释放并重连。"
            } else {
                $PortAlertText.Text = "UDP 29765 端口被其他程序占用（$($Script:LastBindError)）。请关闭占用程序后重试。"
            }
        } elseif ($hasVrcft) {
            $PortAlertBanner.Visibility = [System.Windows.Visibility]::Visible
            $PortAlertText.Text = "检测到 VRCFaceTracking 正在运行。建议点击右上角「关闭 VRCFT / Stop VRCFT」以免抢占面捕数据流。"
        } else {
            $PortAlertBanner.Visibility = [System.Windows.Visibility]::Collapsed
        }
    }

    while ($Script:RecentPacketTimes.Count -gt 0 -and ($NowMono - $Script:RecentPacketTimes.Peek()) -gt 1.5) {
        [void]$Script:RecentPacketTimes.Dequeue()
    }
    $hz = 0.0
    if ($Script:RecentPacketTimes.Count -gt 1) {
        $hz = [Math]::Round($Script:RecentPacketTimes.Count / 1.5, 1)
    }

    $isStreaming = ($Script:LastPacketMono -ge 0.0 -and ($NowMono - $Script:LastPacketMono) -le 1.5)
    if (-not $Script:Port29765Bound -and -not $Script:Port29763Bound) {
        $StatusDot.Fill = $BrushRed
        $StatusText.Text = "UDP 29765 Busy / 端口被占用"
    } elseif ($isStreaming) {
        $StatusDot.Fill = $BrushGreen
        $fmtShort = if ($Script:LastFormat -eq "StreamingHeader16") { "Header16" } elseif ($Script:LastFormat -eq "StreamingBodyOnly") { "BodyOnly" } else { "UDP" }
        $StatusText.Text = ("Streaming (~" + $hz.ToString("0.0", $Script:Culture) + " Hz, " + $fmtShort + ")")
    } else {
        $StatusDot.Fill = $BrushAmber
        $StatusText.Text = "Waiting for UDP 29765 / 29763"
    }

    $LiveStatsText.Text = ("$($Script:TotalPacketsSeen) packets · " + $hz.ToString("0.0", $Script:Culture) + " Hz")

    if ($Script:CaptureMode -eq "Idle") {
        if ($isStreaming) {
            $StartCaptureBtn.IsEnabled = $true
            $StageTitleText.Text = "头显数据流已就绪 / Ready to Capture"
            $StageTipText.Text = "先把本窗口移到屏幕正前方，再做几个眨眼、张嘴、微笑，确认进度条会跳动。点击「开始 1 分钟采样」后立即平视正前方，3 秒后开始第 1 步。 / Move this window straight ahead of you, check that the bars move, then click Start Capture and look straight ahead. Step 1 starts after 3 seconds."
        } else {
            $StartCaptureBtn.IsEnabled = $false
            $StageTitleText.Text = "等待面捕数据流 / Waiting for Stream..."
            $StageTipText.Text = "请先启动 SteamVR 并戴上头显 / Please launch SteamVR first"
        }
    }
}

function Clamp-Unit {
    param([double]$Val)
    if ($Val -lt 0.0) { return 0.0 }
    if ($Val -gt 1.0) { return 1.0 }
    return $Val
}

function Update-PreviewBars {
    $s = $Script:LatestShapes
    $blinkL = Clamp-Unit ([double]$s[28])
    $blinkR = Clamp-Unit ([double]$s[38])
    $BarBlinkL.Value = $blinkL
    $BarBlinkR.Value = $blinkR
    $ValBlink.Text = ("L " + $blinkL.ToString("0.00", $Script:Culture) + " / R " + $blinkR.ToString("0.00", $Script:Culture))

    $gazeUp = Clamp-Unit (0.5 * ([double]$s[31] + [double]$s[35]))
    $gazeDown = Clamp-Unit (0.5 * ([double]$s[0] + [double]$s[12]))
    $BarGazeUp.Value = $gazeUp
    $BarGazeDown.Value = $gazeDown
    $ValGazeY.Text = ("U " + $gazeUp.ToString("0.00", $Script:Culture) + " / D " + $gazeDown.ToString("0.00", $Script:Culture))

    $gazeLeft = Clamp-Unit (0.5 * ([double]$s[44] + [double]$s[11]))
    $gazeRight = Clamp-Unit (0.5 * ([double]$s[2] + [double]$s[45]))
    $BarGazeLeft.Value = $gazeLeft
    $BarGazeRight.Value = $gazeRight
    $ValGazeX.Text = ("L " + $gazeLeft.ToString("0.00", $Script:Culture) + " / R " + $gazeRight.ToString("0.00", $Script:Culture))

    $jaw = Clamp-Unit ([double]$s[7])
    $BarJaw.Value = $jaw
    $ValJaw.Text = $jaw.ToString("0.00", $Script:Culture)

    $smile = Clamp-Unit (0.5 * ([double]$s[19] + [double]$s[21]))
    $BarSmile.Value = $smile
    $ValSmile.Text = $smile.ToString("0.00", $Script:Culture)

    $pucker = Clamp-Unit ([double]$s[34])
    $BarPucker.Value = $pucker
    $ValPucker.Text = $pucker.ToString("0.00", $Script:Culture)

    $cheek = Clamp-Unit ([double]$s[43])
    $BarCheek.Value = $cheek
    $ValCheek.Text = $cheek.ToString("0.00", $Script:Culture)

    $tongue = Clamp-Unit ([double]$s[51])
    $BarTongue.Value = $tongue
    $ValTongue.Text = $tongue.ToString("0.00", $Script:Culture)
}

function Get-StageSeconds {
    param([int]$StageIdx, [string]$Phase)
    $st = $Script:SampleStages[$StageIdx]
    if ($Phase -eq "Prep") {
        if ($st.ContainsKey("PrepSec")) { return [double]$st.PrepSec }
        return [double]$Script:PrepDurationSec
    }
    if ($st.ContainsKey("HoldSec")) { return [double]$st.HoldSec }
    return [double]$Script:HoldDurationSec
}

function Enter-StagePrep {
    param([int]$StageIdx)
    $Script:CurrentStageIndex = $StageIdx
    $Script:CaptureMode = "Prep"
    $Script:PhaseStartMono = $Script:Stopwatch.Elapsed.TotalSeconds
    $Script:CurrentStageBuffer.Clear()

    $st = $Script:SampleStages[$StageIdx]
    $StepCounterText.Text = ("Step " + ($StageIdx + 1) + " / " + $Script:SampleStages.Count)
    $PhaseBadgeText.Text = "准备下一动作 / GET READY"
    $PhaseBadgeText.Foreground = $BrushAmber
    $StageTitleText.Text = ($st.TitleZh + " · " + $st.TitleEn)
    $StageTipText.Text = ($st.TipZh + "  /  " + $st.TipEn)
    $CountdownText.Foreground = $BrushAmber
    $StageProgressBar.Foreground = $BrushAmber
    $StageProgressBar.Value = 0
}

function Enter-StageRecording {
    $Script:CaptureMode = "Recording"
    $Script:PhaseStartMono = $Script:Stopwatch.Elapsed.TotalSeconds
    $Script:CurrentStageBuffer.Clear()

    $PhaseBadgeText.Text = "正在采样（请保持动作）/ RECORDING"
    $PhaseBadgeText.Foreground = $BrushGreen
    $CountdownText.Foreground = $BrushGreen
    $StageProgressBar.Foreground = $BrushGreen
    $StageProgressBar.Value = 0
}

function Reset-ToIdle {
    $Script:CaptureMode = "Idle"
    $Script:CurrentStageIndex = 0
    $Script:StageRecords = @{}
    $Script:CurrentStageBuffer.Clear()

    $RecordingPanel.Visibility = [System.Windows.Visibility]::Visible
    $CompletionPanel.Visibility = [System.Windows.Visibility]::Collapsed
    $StepCounterText.Text = "Step 0 / 10"
    $PhaseBadgeText.Text = "就绪 / READY"
    $PhaseBadgeText.Foreground = $BrushSky
    $CountdownText.Text = "--"
    $CountdownText.Foreground = $BrushSky
    $StageProgressBar.Value = 0
    $RedoStepBtn.IsEnabled = $false
    $CancelCaptureBtn.IsEnabled = $false
    $NotesTextBox.IsEnabled = $true
}

function Complete-CaptureAndPack {
    $Script:CaptureMode = "Completed"
    $RedoStepBtn.IsEnabled = $false
    $CancelCaptureBtn.IsEnabled = $false
    $StartCaptureBtn.IsEnabled = $false
    $NotesTextBox.IsEnabled = $true

    $allRecords = New-Object System.Collections.ArrayList
    foreach ($st in $Script:SampleStages) {
        $recs = $Script:StageRecords[$st.Key]
        if ($null -ne $recs) {
            foreach ($r in $recs) {
                [void]$allRecords.Add($r)
            }
        }
    }

    if ($allRecords.Count -eq 0) {
        [void][System.Windows.MessageBox]::Show(
            "未采集到任何数据包，请确认 SteamVR 运行且头显在线。`nNo packets captured. Please ensure SteamVR is running and headset is active.",
            "VRCFT-PicoSpacePro Calibration Collector",
            [System.Windows.MessageBoxButton]::OK,
            [System.Windows.MessageBoxImage]::Warning)
        Reset-ToIdle
        return
    }

    try {
        if (-not (Test-Path -LiteralPath $Script:OutputDir)) {
            [void](New-Item -ItemType Directory -Path $Script:OutputDir -Force)
        }

        $ts = Get-Date -Format "yyyyMMdd_HHmmss"
        $jsonlPath = Join-Path $Script:OutputDir ("sample_" + $ts + ".jsonl")
        $jsonPath = Join-Path $Script:OutputDir ("sample_" + $ts + ".summary.json")
        $mdPath = Join-Path $Script:OutputDir ("sample_" + $ts + ".report.md")
        $zipPath = Join-Path $Script:OutputDir ("psp_calibration_" + $ts + ".zip")

        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        $writer = New-Object System.IO.StreamWriter($jsonlPath, $false, $utf8NoBom)
        try {
            foreach ($r in $allRecords) {
                $writer.WriteLine((Format-JsonlLine -Rec $r))
            }
        } finally {
            $writer.Dispose()
        }

        $summary = Build-CaptureSummary -AllRecords $allRecords -StageMap $Script:StageRecords
        $summaryJson = $summary | ConvertTo-Json -Depth 10
        [System.IO.File]::WriteAllText($jsonPath, $summaryJson, $utf8NoBom)

        $userNote = $NotesTextBox.Text
        $reportMd = Render-ReportMarkdown -Summary $summary -TimestampStr $ts -UserNote $userNote
        [System.IO.File]::WriteAllText($mdPath, $reportMd, $utf8NoBom)

        if (Test-Path -LiteralPath $zipPath) {
            Remove-Item -LiteralPath $zipPath -Force
        }
        $archive = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $jsonlPath, [System.IO.Path]::GetFileName($jsonlPath), [System.IO.Compression.CompressionLevel]::Optimal)
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $jsonPath, [System.IO.Path]::GetFileName($jsonPath), [System.IO.Compression.CompressionLevel]::Optimal)
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $mdPath, [System.IO.Path]::GetFileName($mdPath), [System.IO.Compression.CompressionLevel]::Optimal)
        } finally {
            $archive.Dispose()
        }
    } catch {
        [void][System.Windows.MessageBox]::Show(
            ("保存或打包校准文件失败，请检查目录写入权限或磁盘空间：`n" + $_.Exception.Message + "`n`nFailed to save or pack calibration files. Please check folder permissions or disk space."),
            "VRCFT-PicoSpacePro Calibration Collector",
            [System.Windows.MessageBoxButton]::OK,
            [System.Windows.MessageBoxImage]::Error)
        Reset-ToIdle
        return
    }

    $Script:LastZipPath = $zipPath
    $Script:LastReportPath = $mdPath
    $Script:LastJsonlPath = $jsonlPath

    $driftCount = if ($null -ne $summary.neutral_drift) { $summary.neutral_drift.Count } else { 0 }
    $deadCount = if ($null -ne $summary.dead_channels) { $summary.dead_channels.Count } else { 0 }
    $CompletionSummaryText.Text = ("共采集 $($summary.total_packets) 帧 · 平均 $($summary.avg_hz.ToString('0.0', $Script:Culture)) Hz · 静息漂移通道 $driftCount 个 · 全程为 0 通道 $deadCount 个`n" +
        "Captured $($summary.total_packets) frames at $($summary.avg_hz.ToString('0.0', $Script:Culture)) Hz (neutral drift: $driftCount, zero channels: $deadCount).")
    $CompletionZipPathText.Text = $zipPath

    $RecordingPanel.Visibility = [System.Windows.Visibility]::Collapsed
    $CompletionPanel.Visibility = [System.Windows.Visibility]::Visible
}

function Advance-CaptureState {
    param([double]$NowMono)

    if ($Script:CaptureMode -eq "Prep") {
        $elapsed = $NowMono - $Script:PhaseStartMono
        $duration = Get-StageSeconds -StageIdx $Script:CurrentStageIndex -Phase "Prep"
        $rem = [Math]::Max(0.0, $duration - $elapsed)
        $CountdownText.Text = $rem.ToString("0.0", $Script:Culture)
        $StageProgressBar.Value = [Math]::Min(100.0, ($elapsed / $duration) * 100.0)
        if ($elapsed -ge $duration) {
            Enter-StageRecording
        }
    } elseif ($Script:CaptureMode -eq "Recording") {
        $elapsed = $NowMono - $Script:PhaseStartMono
        $duration = Get-StageSeconds -StageIdx $Script:CurrentStageIndex -Phase "Hold"
        $rem = [Math]::Max(0.0, $duration - $elapsed)
        $CountdownText.Text = $rem.ToString("0.0", $Script:Culture)
        $StageProgressBar.Value = [Math]::Min(100.0, ($elapsed / $duration) * 100.0)
        if ($elapsed -ge $duration) {
            $stKey = $Script:SampleStages[$Script:CurrentStageIndex].Key
            $copyBuf = New-Object System.Collections.ArrayList
            foreach ($item in $Script:CurrentStageBuffer) {
                [void]$copyBuf.Add($item)
            }
            $Script:StageRecords[$stKey] = $copyBuf
            $nextIdx = $Script:CurrentStageIndex + 1
            if ($nextIdx -lt $Script:SampleStages.Count) {
                Enter-StagePrep -StageIdx $nextIdx
            } else {
                Complete-CaptureAndPack
            }
        }
    }
}

#endregion

#region Button Handlers & Poll Timer

$StopVrcftBtn.Add_Click({
    $procs = Get-RunningVrcftProcesses
    foreach ($p in $procs) {
        try { if (-not $p.HasExited) { $null = $p.CloseMainWindow() } } catch { }
    }
    Start-Sleep -Milliseconds 600
    $still = Get-RunningVrcftProcesses
    foreach ($p in $still) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
    Start-Sleep -Milliseconds 400
    Start-UdpListeners
    $Script:LastVrcftCheckMono = -10.0
    Update-ConnectionHeader -NowMono $Script:Stopwatch.Elapsed.TotalSeconds
})

$StartCaptureBtn.Add_Click({
    $Script:StageRecords = @{}
    $StartCaptureBtn.IsEnabled = $false
    $RedoStepBtn.IsEnabled = $true
    $CancelCaptureBtn.IsEnabled = $true
    $NotesTextBox.IsEnabled = $false
    Enter-StagePrep -StageIdx 0
})

$RedoStepBtn.Add_Click({
    if ($Script:CaptureMode -eq "Prep" -or $Script:CaptureMode -eq "Recording") {
        Enter-StagePrep -StageIdx $Script:CurrentStageIndex
    }
})

$CancelCaptureBtn.Add_Click({
    Reset-ToIdle
})

$OpenFolderBtn.Add_Click({
    if (-not [string]::IsNullOrEmpty($Script:LastZipPath) -and (Test-Path -LiteralPath $Script:LastZipPath)) {
        Start-Process explorer.exe -ArgumentList ('/select,"' + $Script:LastZipPath + '"')
    } elseif (Test-Path -LiteralPath $Script:OutputDir) {
        Start-Process explorer.exe -ArgumentList ('"' + $Script:OutputDir + '"')
    }
})

$CopyEmailBtn.Add_Click({
    try {
        [System.Windows.Clipboard]::SetText($Script:SubmissionEmail)
        $CopyEmailBtn.Content = "已复制邮箱 / Copied: " + $Script:SubmissionEmail
    } catch { }
})

$RecordAgainBtn.Add_Click({
    $CopyEmailBtn.Content = "复制投稿邮箱 / Copy " + $Script:SubmissionEmail
    Reset-ToIdle
})

# Non-blocking UDP poll + UI refresh timer (~50 Hz poll, ~28 Hz bar update)
$PollTimer = New-Object System.Windows.Threading.DispatcherTimer
$PollTimer.Interval = [TimeSpan]::FromMilliseconds(20)
$PollTimer.Add_Tick({
    $nowMono = $Script:Stopwatch.Elapsed.TotalSeconds
    $processedThisTick = 0

    foreach ($entry in $Script:UdpClients) {
        $client = $entry.Client
        $port = $entry.Port
        while ($processedThisTick -lt 32) {
            $avail = 0
            try { $avail = $client.Available } catch { break }
            if ($avail -le 0) { break }

            $remoteEp = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
            $data = $null
            try {
                $data = $client.Receive([ref]$remoteEp)
            } catch {
                break
            }
            if ($null -eq $data -or $data.Length -eq 0) { continue }
            $processedThisTick++

            if (Test-IsMarcoHeartbeat -Data $data) {
                try { [void]$client.Send($Script:PoloBytes, $Script:PoloBytes.Length, $remoteEp) } catch { }
                continue
            }

            $recvMono = $Script:Stopwatch.Elapsed.TotalSeconds
            $senderTag = ConvertTo-SanitizedSender -RemoteEndPoint $remoteEp
            $rec = Parse-PicoDatagram -Port $port -Data $data -RecvMono $recvMono -SenderTag $senderTag

            if ($null -ne $rec.body) {
                $Script:TotalPacketsSeen++
                $Script:LastPacketMono = $recvMono
                $Script:LastFormat = $rec.format
                $Script:LastPort = $port
                $Script:RecentPacketTimes.Enqueue($recvMono)

                $sh = $rec.body.shapes
                for ($i = 0; $i -lt 52; $i++) {
                    $Script:LatestShapes[$i] = [float]$sh[$i]
                }

                if ($Script:CaptureMode -eq "Recording") {
                    $rec.stage = $Script:SampleStages[$Script:CurrentStageIndex].Key
                    [void]$Script:CurrentStageBuffer.Add($rec)
                }
            }
        }
    }

    Advance-CaptureState -NowMono $nowMono

    if (($nowMono - $Script:LastUiRefreshMono) -ge 0.035) {
        $Script:LastUiRefreshMono = $nowMono
        Update-ConnectionHeader -NowMono $nowMono
        Update-PreviewBars
    }
})

$Window.Add_Loaded({
    Start-UdpListeners
    Update-ConnectionHeader -NowMono $Script:Stopwatch.Elapsed.TotalSeconds
    $PollTimer.Start()
})

$Window.Add_Closing({
    try { $PollTimer.Stop() } catch { }
    Close-UdpListeners
})

#endregion

[void]$Window.ShowDialog()
