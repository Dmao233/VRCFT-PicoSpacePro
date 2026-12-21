# VRCFT-PicoSpacePro

[简体中文](README_zh.md) | **English**

[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](LICENSE)
[![Version: v1.3.0](https://img.shields.io/badge/Release-v1.3.0-38BDF8.svg)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases)

Dedicated **PICO Space Pro** (PICO OS 6 / PICO Connect 20.x) eye and face tracking module for **[VRCFaceTracking](https://docs.vrcft.io/)**, with native multi-target builds for **VRCFT 6.0 / 5.4.5+ (`.NET 10`)** and **VRCFT 5.2.x (`.NET 7`)**, built-in PICO Space Pro headset card artwork, and a **zero-dependency Windows One-Click Installer & Rollback bundle**.

---

## Quickstart (4-Step Setup & Live Mirror Tuning)

![VRCFT-PicoSpacePro 4-Step Quickstart & Live Tuning Guide](docs/images/quickstart-workflow.png)

### Method 1: Windows One-Click Installer (Recommended, Zero Python Required)

1. Download **`VRCFT-PicoSpacePro-Windows-OneClick.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases).
2. **Extract the entire ZIP** to a normal folder first (do not double-click scripts inside a ZIP preview window).
3. Double-click **`Install_OneClick.bat`**. The PowerShell 5.1+ installer automatically:
   - Detects running `VRCFaceTracking` processes (recording the executable folder before stopping them cleanly so DLLs are unlocked);
   - Auto-detects **VRCFT 6.0 / 5.4.5+ (`net10.0`)** vs **VRCFT 5.2.x (`net7.0`)** by scanning the running process folder, custom drive-root installs (e.g. `C:\VRCFaceTracking`, `D:\VRCFaceTracking`), Steam libraries, AppData/Program Files, shortcuts, SteamVR `appconfig.json`, and `%APPDATA%\VRCFaceTracking\Logs\` (also detects Microsoft Store MSIX data folders; never silently defaults to `net10.0` when ambiguous or undetected);
   - Safely scans `%APPDATA%\VRCFaceTracking\CustomLibs` for conflicting legacy PICO modules (`Pico4SAFT` / `UnifiedPicoModule`) and **moves them into `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_<timestamp>\`** (never deletes, never touches VirtualDesktop);
   - Installs `v1.3.0` (with the built-in PICO Space Pro headset icon) and seeds `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` (preserving any existing user config by default);
   - Backs up and verifies `%APPDATA%\PICO Connect\settings.json` and `%APPDATA%\PICO Connect TMP\settings.json`, ensuring `lab.faceTrackingMode = 1` and `lab.faceTrackingTransferProtocol = 2`.
4. Connect PICO Space Pro via PICO Connect -> **Launch SteamVR** -> Open **VRCFaceTracking** and verify the **PICO Space Pro** card shows Eye & Face active.

### Method 2: Manual ZIP Import Inside VRCFaceTracking

If you prefer manual installation, download the standalone ZIP **strictly matching your VRCFaceTracking host version** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases):
- **VRCFaceTracking 6.0 / 5.4.5+ (Steam / `.NET 10`)** -> `VRCFT-PicoSpacePro-net10.0.zip`
- **VRCFaceTracking 5.2.x (Legacy / `.NET 7`)** -> `VRCFT-PicoSpacePro-net7.0.zip`

> **Important:** Installing `net10.0.zip` on **VRCFT 5.2.x** will fail with `No Modules Loaded` and `Could not load file or assembly 'System.Runtime, Version=10.0.0.0'`. Always pick `net7.0.zip` for VRCFT 5.2.x (starting in `v1.1.1`, each ZIP's `module.json` `DownloadUrl` points strictly to its own TFM so auto-update never crosses TFMs).

Open VRCFaceTracking -> **Module Registry** -> **Install Module from `.zip`** (or extract into `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\`), ensure any legacy PICO module is removed/disabled, and restart VRCFaceTracking.

### Uninstall & One-Click Rollback

To cleanly remove `VRCFT-PicoSpacePro` and optionally restore your previous backed-up PICO module:
- Double-click **`Uninstall_Rollback.bat`** inside the One-Click folder (or run `tools/installer/uninstall.ps1`).
- It removes our module directory, locates the latest `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_*` backup to offer one-click restoration back to `CustomLibs`, and preserves your `PicoSpaceProConfig.json` unless you opt to delete it.

---

## Why a Dedicated PICO Space Pro Module?

![PICO Space Pro Real-Device Calibration Benchmark and TongueShaper Waveform](docs/images/before-after-calibration.png)

Real-device captures from **PICO Space Pro** over **PICO Connect 20.6.7 TMP** (`StreamingHeader16`, UDP `29765`, ~90 Hz, 3,156 frames across 10 expression stages) revealed five systematic hardware/SDK characteristics left uncorrected by generic PICO modules:

| Empirical Finding (Real PSP Capture) | Raw Symptom in VRChat | How `VRCFT-PicoSpacePro` Solves It |
| :--- | :--- | :--- |
| **Heavy neutral baseline drift (44/52 channels)** (e.g., `MouthShrugUpper=0.336`, `MouthPucker=0.283`, `MouthClose=0.254`, `JawOpen=0.120`) | Avatar has permanent pursed/tense mouth and raised cheeks at rest | Per-channel neutral zero-point subtraction + deadzone rescaling (`0.000` at rest while preserving full `1.0` range) |
| **Constant `EyeBlink` floor (`0.1235` at rest)** | Avatar appears sleepy / half-closed eyes even when looking normally | Remaps `[BlinkOpenThreshold=0.125, BlinkClosedThreshold=0.85]` with linear `OpennessGamma=1.0` so neutral openness = **`1.000`**, partial blinks track smoothly, and full blink closes cleanly to **`0.000`** |
| **Muted vertical eye gaze** (`EyeLookUp` peaks at `0.345` above a `0.104` floor — only `0.24` net range) | Looking up barely moves avatar eyes | Cancels opposing-pair common-mode floor differentially (with optional `GazeRestOffsetX/Y`, `GazeDeadzone=0.003`) and applies independent horizontal / upward / downward gains (`+0.302 -> +0.750` upward peak) |
| **Left/Right asymmetry & muted channels** (e.g., `EyeWideL=0.798` vs `R=0.567`, `MouthSmileL=0.526` vs `R=0.659`, `MouthFunnel=0.243`) | Crooked smiles, uneven eyebrows, weak cheeks/funnel | Per-channel gamma/gain curves + soft L/R symmetry blending with asymmetry protection for intentional winks/smirks |
| **Near-binary `TongueOut` step** (`0.004 -> 0.958 -> 1.0`, only 11/316 frames in `[0.2, 0.8)`) | Tongue snaps abruptly in/out and flickers on brief dropouts | Asymmetric rise/fall envelope + short dropout hold window (**`11 -> 29`** smooth transition frames) |

### What's New in `v1.3.0` (Standalone `PspCalibrationStudio.exe` Desktop App)

- **Standalone Zero-Dependency Windows WPF Desktop App (`PspCalibrationStudio-win-x64.zip` -> `PspCalibrationStudio.exe`)**: Self-contained single-file `net10.0-windows` (`win-x64`) native executable with custom multi-resolution app icon (`app_icon.ico` / `app_icon_512.png`) — no `.NET` runtime or Python installation required.
- **Live 2D Eye-Gaze & Eyelid Visualizer + 8-Channel Telemetry**: Split dark-studio dashboard featuring dual animated circular eye-tracking reticles (live glowing iris/pupil gaze tracking + animated upper/lower eyelid blink curtains) alongside 8 real-time blendshape bars (`EyeBlink L/R`, `EyeLook Up/Down`, `EyeLook Left/Right`, `JawOpen`, `MouthSmile`, `MouthPucker`, `CheekPuff`, `TongueOut`) at ~30 Hz.
- **One-Click Stop VRCFT & Automatic UDP 29765 Rebind**: Detects running `VRCFaceTracking` processes, offers a one-click red **Stop VRCFT** button, and automatically rebinds UDP `29765` within 1 second once freed (whether closed via button or manually).
- **10-Stage Guided Capture + Auto-ZIP**: Canonical 10-stage bilingual capture with redo/cancel, zero-frame guard, and automatic `captures\psp_calibration_<timestamp>.zip` creation (100% compatible with `tools/PspReplayCalibrator`).

### What's New in `v1.2.0` (Zero-Python Windows WPF GUI Calibration Collector)

- **Zero-Python Native Windows GUI Collector (`calibration\Sample_For_Calibration.bat` -> `Sample_For_Calibration.ps1`)**: Built directly on Windows PowerShell 5.1+ and WPF with zero external dependencies.
- **Live Preflight & Visual Preview**: Auto-detects running `VRCFaceTracking` processes (with a one-click **Stop VRCFT** button to free UDP `29765`), replies `POLO` to `MARCO\0` heartbeats, and renders 8 real-time blendshape bars (`EyeBlink L/R`, `EyeLook Up/Down`, `EyeLook Left/Right`, `JawOpen`, `MouthSmile`, `MouthPucker`, `CheekPuff`, `TongueOut`) in a VR-readable dark dashboard.
- **10-Stage Guided Capture + One-Click ZIP**: Guides users through the canonical 10 expression stages with redo/cancel controls, writes `PspReplayCalibrator`-compatible `.jsonl` / `.summary.json` / `.report.md`, and automatically packs **`psp_calibration_<timestamp>.zip`** with Open Folder and Copy Email buttons.

### What's New in `v1.1.1` (VRCFT 5.2.x / `net7.0` Packaging & Installer Reliability)

- **Fixed Cross-TFM Auto-Update Bug (`module.json` `DownloadUrl`)**: `VRCFT-PicoSpacePro-net7.0.zip` and `payload/net7.0/module.json` now point strictly to `VRCFT-PicoSpacePro-net7.0.zip` (while `net10.0` bundles point to `net10.0.zip`), preventing VRCFT 5.2.x's built-in updater from overwriting a `net7.0` installation with `net10.0`.
- **Hardened `install.ps1` Host Detection**: Captures running `VRCFaceTracking` process paths before closing them, scans fixed drive-root installs (`C:\VRCFaceTracking`, `D:\VRCFaceTracking`, etc.), shortcuts, SteamVR `appconfig.json`, Microsoft Store MSIX data directories, and `%APPDATA%\VRCFaceTracking\Logs\` (`VRCFT Version X.Y.Z`), and **never silently defaults to `net10.0`** when detection is missing or ambiguous.
- **Automated `net7.0` AssemblyReference Audit Gate**: Added permanent unit-test and packaging verification ensuring `net7.0` `PicoSpaceProModule.dll` never leaks `System.Runtime, Version=10.0.0.0` or any `.NET 8+` `System.*` reference.

### What's New in `v1.1.0` (Flagship Eye Engine & PICO Firmware Quirks Guard)

- **Dual-State Critically-Damped 30 Hz Deblocking (`Eye.Dynamics`)**: Replaces raw One-Euro gaze jitter/step trade-offs with an exact analytical critically-damped (`zeta = 1.0`) second-order spring featuring velocity/step-gated saccade (`22 Hz`) and fixation (`6.5 Hz`) regimes. Guarantees **0% overshoot**, snaps cleanly after `>150 ms` packet gaps, and reduces `eye_gaze` max per-frame jump by **57.4%** (`0.629 -> 0.268`) on real 3,156-frame PICO Space Pro captures while preserving 1-frame saccade onset.
- **Conjugate Gaze + Clamped Vergence & Restrained Eyelid-Gaze Coupling (`Eye.Conjugate`, `Eye.EyelidGazeCoupling`)**: Averages common-mode conjugate motion (strong `0.80` vertical conjugacy) while preserving natural close-up convergence within `MaxVergenceDelta = 0.15` to prevent cross-eye/wall-eye drift. Adds gentle, live-configurable downward eyelid follow (`DownwardDroopWeight = 0.12`, set to `0.0` to disable) without fighting avatar EyeLook or full blinks.
- **Guarded Adaptive Baseline (`Eye.AdaptiveBaseline`)**: Slowly compensates tiny headset-shift gaze/blink drift (`tau = 25 s`, hard-clamped to `±0.06` gaze / `±0.04` blink) only when centered, steady, calmly open, and facially quiet for `>= 1.5 s` — never absorbs intentional glances or expressions.
- **PICO Firmware Quirk Guards (`Eye.WinkLatch`, `Coupling.MouthLeftRightDifferential`)**:
  - **Single-Eye Wink Collapse Latch**: Holds clean asymmetric winks across PICO's symmetric ~`0.4–0.6` half-lid collapse zone with a `4.0 s` safety timeout and clean release on double-blink or eyes-open.
  - **Mouth Left/Right Differential Guard**: Eliminates simultaneous `MouthLeft`/`MouthRight` opposing-side bleed (`594 -> 0` crosstalk frames on the 3,156-frame capture) while keeping lateral shifts crisp.
- **Full Backward Compatibility**: Existing `v1.0.x` `PicoSpaceProConfig.json` files load seamlessly with safe v1.1.0 defaults.

---

## End-to-End Signal Processing Architecture

![VRCFT-PicoSpacePro End-to-End Signal Processing Pipeline](docs/images/pipeline-architecture.png)

- **Native PICO Connect 20.x Protocol Support**:
  - `StreamingHeader16` (UDP `29765`, 908+ / 912-byte datagrams, `byte[2] == 2` face tracking header, nanosecond timestamp deduplication, zero-validity tolerance)
  - `StreamingBodyOnly` (UDP `29763`, 892-byte legacy/direct body)
  - Built-in `MARCO\0` -> `POLO` heartbeat responder and local loopback (`127.0.0.1`) safety by default
- **Composable 6-Stage PSP Signal-Processing Pipeline**:
  1. Neutral offset & deadzone rescaling
  2. Per-channel non-linear `Gain` / `Gamma` response curves
  3. Soft left/right symmetry blending (with `MaxDeltaForBlend` wink/smirk protection) + expression coupling guards
  4. Eye openness blink remap + independent horizontal / upward / downward gaze gains
  5. Adaptive **One-Euro** low-pass filter (per-channel bypassable for crisp blinks)
  6. Continuous `TongueOut` envelope shaper (55 ms rise / 90 ms hold / 130 ms fall) + opt-in external directional tongue `TJR1`/`TJR2` UDP hook (`127.0.0.1:45682`, disabled by default)
- **Strict Host Conventions & Ownership Boundaries**:
  - **VRCFT 6 Pupil Convention**: writes `0f` on VRCFT `>= 6.0` (preventing false pupil constriction) and neutral `3.5f` on VRCFT `5.x`;
  - Never overwrites or zeroes unowned eye/face channels outside `(ownsEye, ownsFace)`.

---

## Live JSON Hot-Reload Tuning

The One-Click installer seeds `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` automatically (for manual installs, copy [`config/PicoSpaceProConfig.example.json`](config/PicoSpaceProConfig.example.json) there or alongside `PicoSpaceProModule.dll`).

Save any change while standing in front of a VRChat mirror; the module debounces and hot-reloads within ~200 ms with zero restart (invalid JSON safely keeps the last known good config). Built-in presets:
- `"PspDefault"` — empirically tuned defaults for PICO Space Pro
- `"RawNeutral"` — unboosted, unfiltered pass-through for A/B comparison

### Personal 2-Minute Auto-Calibration

Every face and headset fit has slightly different rest offsets. You can generate a personalized `PicoSpaceProConfig.json` in 2 minutes:

1. **Record a 10-stage capture** with the read-only probe (close VRCFaceTracking temporarily so UDP `29765` is free):
   ```bash
   python tools/psp_face_probe.py sample --out captures
   ```
2. **Replay and generate a calibrated config**:
   ```bash
   dotnet run --project tools/PspReplayCalibrator -- captures/sample_<timestamp>.jsonl \
     --preset PspDefault \
     --out-config PicoSpaceProConfig.json \
     --out-report captures/my_psp_report.md
   ```
3. Copy the generated `PicoSpaceProConfig.json` into `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` (applies live).

---

## Community Calibration Data Contribution

<img src="tools/PspCalibrationStudio/Assets/app_icon_512.png" alt="PspCalibrationStudio Icon" width="72" align="left" style="margin-right: 14px;" />

> **Note:** The initial `PspDefault` preset was fitted on a single user's headset capture and may vary across different face shapes and headset fits. We welcome **PICO Space Pro** users to optionally contribute anonymized numeric captures to help generalize `PspDefault` and refine the signal-processing pipeline.

<br clear="left" />

### Privacy Commitment
- The standalone **`PspCalibrationStudio.exe`** desktop app, One-Click GUI fallback (`calibration\Sample_For_Calibration.bat`), and optional CLI (`tools/psp_face_probe.py`) record **ONLY numeric 52+20 blendshape weights and sanitized timing/header metadata** (`loopback` / `peer` tags only — **NO IP addresses, NO images/video, NO audio, NO username or machine info**).
- Submitted captures are used **solely for calibrating and improving this open-source module's default presets and signal-processing pipeline**, never redistributed or used for any other purpose.

### How to Contribute (3 Steps — Standalone `.exe`, Zero Dependencies!)
1. Download **`PspCalibrationStudio-win-x64.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) and extract **`PspCalibrationStudio.exe`** (or use the lightweight `calibration\Sample_For_Calibration.bat` included in the One-Click bundle).
2. Connect your PICO Space Pro and ensure **SteamVR** is running. Double-click **`PspCalibrationStudio.exe`** (click **Stop VRCFT** in the top-right header if VRCFaceTracking is running; UDP `29765` rebinds automatically within 1s). Verify the live 2D Eye-Gaze & Eyelid visualizer and 8 bars move, then click **Start Capture** for the ~1-minute 10-stage guided recording.
3. When finished, the app automatically packs **`captures\psp_calibration_<timestamp>.zip`** (containing `.report.md`, `.summary.json`, and `.jsonl`) and provides one-click **Open Folder** and **Copy Email** buttons:
   - **Submission Email**: `gucenfang@icloud.com`
   - **Suggested Subject**: `[PSP Calibration] <PICO Connect version> / <Optional note>`
   - Or attach the ZIP via a [GitHub Issue](https://github.com/Dmao233/VRCFT-PicoSpacePro/issues) if you prefer. (Advanced CLI fallback: `python tools/psp_face_probe.py sample`.)

---

## Troubleshooting FAQ

<details>
<summary><b>0. VRCFT 5.2.x shows <code>No Modules Loaded</code> and logs <code>Could not load file or assembly 'System.Runtime, Version=10.0.0.0'</code>?</b></summary>

- This means the **`net10.0`** bundle (for VRCFT 6.0 / 5.4.5+) was installed into a **VRCFT 5.2.x (`.NET 7`)** host (or an older `v1.1.0` `net7.0` install was overwritten by auto-update).
- **Fix**: Download **`v1.1.1+`**, run `Install_OneClick.bat` and select **`[2] VRCFT 5.2.x (net7.0)`** (or manually install `VRCFT-PicoSpacePro-net7.0.zip`), then restart VRCFaceTracking.
</details>

<details>
<summary><b>1. Module loads in VRCFaceTracking, but eye/face values stay flat?</b></summary>

- **SteamVR must be running**: PICO Connect 20.x only streams UDP `29765` face-tracking packets while an active SteamVR session is running. Connecting PICO Connect without launching SteamVR produces no UDP stream.
- Verify Face Tracking (VRCFT Compatibility Mode) is enabled in PICO Connect settings.
</details>

<details>
<summary><b>2. Why must <code>faceTrackingMode</code> be <code>1</code> instead of <code>2</code>?</b></summary>

- On Windows **PICO Connect TMP 20.6.7**, setting `lab.faceTrackingMode = 2` causes the client to automatically reset it back to `0` (disabled).
- Always use `lab.faceTrackingMode = 1` and `lab.faceTrackingTransferProtocol = 2` (configured automatically by `Install_OneClick.bat`).
</details>

<details>
<summary><b>3. UDP 29765 port conflict / legacy PICO module conflict?</b></summary>

- Do not run `Pico4SAFT` or `UnifiedPicoModule` alongside `VRCFT-PicoSpacePro`, as they bind the same UDP `29765` port.
- `Install_OneClick.bat` automatically moves conflicting legacy PICO modules into `%APPDATA%\VRCFaceTracking\Backup\` without touching `VirtualDesktop`.
</details>

<details>
<summary><b>4. Can I customize the module card icon?</b></summary>

- `v1.1.0+` bundles the PICO Space Pro headset icon out of the box.
- To override it with your own custom PNG, place any image at `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\Assets\space-pro-hmd.png`; the module automatically prefers disk overrides at startup.
</details>

---

## Building From Source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Provide the VRCFaceTracking host reference DLLs (`VRCFaceTracking.Core.dll` and `VRCFaceTracking.SDK.dll`, not committed to git) in one of these locations:
   - Environment/MSBuild property `VrcftSdkRoot`
   - Repository-local `.sdk/` folder
   - User cache: `~/Library/Caches/VRCFT-SDK` (macOS/Linux) or `%LOCALAPPDATA%\VRCFT-SDK` (Windows)

   Expected directory layout:
   ```text
   <VrcftSdkRoot>/
     v6.0/
       VRCFaceTracking.Core.dll
       VRCFaceTracking.SDK.dll
     v5.2/
       VRCFaceTracking.Core.dll
       VRCFaceTracking.SDK.dll
   ```
3. Build, test, and package all 4 release archives (`net10.0.zip`, `net7.0.zip`, `Windows-OneClick.zip`, and `PspCalibrationStudio-win-x64.zip`):
   ```bash
   dotnet build VRCFT-PicoSpacePro.sln -c Release
   dotnet test VRCFT-PicoSpacePro.sln -c Release --no-build
   ./tools/package.sh
   ```

---

## License & Disclaimer

Source code is licensed under the **[MIT + NO CLAUDE License (`MITNC-1.0`)](LICENSE)** (`SPDX-License-Identifier: LicenseRef-MITNC-1.0`) — MIT-style permissive terms for everyone except Anthropic, PBC and its excluded affiliates/pipelines. Note that `MITNC-1.0` is a source-available license derived from MIT, not an OSI-approved open-source license.

This is an independent open-source community project and is not affiliated with, endorsed by, or sponsored by PICO, ByteDance, or VRCFaceTracking. PICO and PICO Space Pro product names and headset artwork are trademarks/property of PICO / ByteDance; used solely for non-commercial community device identification in VRCFaceTracking.
