# VRCFT-PicoSpacePro

[简体中文](README_zh.md) | **English**

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Dedicated **PICO Space Pro** (PICO OS 6 / PICO Connect 20.x) eye and face tracking module for **[VRCFaceTracking](https://docs.vrcft.io/)**, supporting both **VRCFT 6.0 / 5.4.5+ (`.NET 10`)** and **VRCFT 5.2.x (`.NET 7`)** multi-target builds.

---

## Why a Dedicated PICO Space Pro Module?

Real-device captures from **PICO Space Pro** over **PICO Connect 20.6.7 TMP** (`StreamingHeader16`, UDP `29765`, ~90 Hz) revealed five systematic hardware/SDK characteristics that generic PICO modules leave uncorrected:

| Empirical Finding (Real PSP Capture) | Raw Symptom in VRChat | How `VRCFT-PicoSpacePro` Solves It |
| :--- | :--- | :--- |
| **Heavy neutral baseline drift (44/52 channels)** (e.g., `MouthShrugUpper=0.336`, `MouthPucker=0.283`, `MouthClose=0.254`, `JawOpen=0.120`) | Avatar has permanent pursed/tense mouth and raised cheeks at rest | Per-channel neutral zero-point subtraction + deadzone rescaling (`0.000` at rest while preserving full `1.0` range) |
| **Constant `EyeBlink` floor (`0.1235` at rest)** | Avatar appears sleepy / half-closed eyes even when looking normally | Remaps `[BlinkOpenThreshold, BlinkClosedThreshold]` so neutral openness = **`1.000`** and full blink closes cleanly to **`0.000`** |
| **Muted vertical eye gaze** (`EyeLookUp` peaks at `0.345` above a `0.104` floor — only `0.24` net range) | Looking up barely moves avatar eyes | Removes gaze rest offsets and applies independent horizontal / upward / downward gains (`+0.302 -> +0.699` upward peak) |
| **Left/Right asymmetry & muted channels** (e.g., `EyeWideL=0.798` vs `R=0.567`, `MouthSmileL=0.526` vs `R=0.659`, `MouthFunnel=0.243`) | Crooked smiles, uneven eyebrows, weak cheeks/funnel | Per-channel gamma/gain curves + soft L/R symmetry blending with asymmetry protection for intentional winks/smirks |
| **Near-binary `TongueOut` step** (`0.004 -> 0.958 -> 1.0`, only 11/316 frames in `[0.2, 0.8)`) | Tongue snaps abruptly in/out and flickers on brief dropouts | Asymmetric rise/fall envelope + short dropout hold window (`11 -> 29` smooth transition frames) |

---

## Features

- **Native PICO Connect 20.x Protocol Support**:
  - `StreamingHeader16` (UDP `29765`, 908+ / 912-byte datagrams, `byte[2] == 2` face tracking header, nanosecond timestamp deduplication, zero-validity tolerance)
  - `StreamingBodyOnly` (UDP `29763`, 892-byte legacy/direct body)
  - Built-in `MARCO\0` -> `POLO` heartbeat responder and local loopback (`127.0.0.1`) safety by default
- **Composable PSP Signal-Processing Pipeline**:
  1. Neutral offset & deadzone rescaling + per-channel non-linear response curves (`Offset`, `Deadzone`, `Gain`, `Gamma`, `Min`, `Max`)
  2. Soft left/right symmetry blending with `MaxDeltaForBlend` protection for intentional single-side expressions
  3. Coupling guards (frown/jaw attenuation, smile/roll suppression, squint/blink protection, brow inner/down separation)
  4. Adaptive **One-Euro** low-pass filter (per-channel bypassable for crisp blinks)
  5. Continuous `TongueOut` envelope shaper + dropout hold/hysteresis
  6. **Strict VRCFT 6 Pupil Convention**: writes `0f` on VRCFT `>= 6.0` (no unmeasured pupil constriction) and neutral `3.5f` on VRCFT `5.x`
  7. **Strict SDK Ownership Boundary**: never overwrites or zeroes unowned eye/face channels
- **Live JSON Hot-Reload**: edit `PicoSpaceProConfig.json` in front of a VRChat mirror without restarting VRCFaceTracking (invalid JSON safely keeps the last known good config).
- **Opt-In External Directional Tongue Extension**: reserved loopback UDP receiver (`127.0.0.1:45682`, disabled by default) supporting `TJR1` (64B) / `TJR2` (80B) packets for `TongueOut/Left/Right/Up/Down/Roll` and extended shapes.
- **Offline Capture & Auto-Calibration Suite**: read-only UDP capture probe (`tools/psp_face_probe.py`) + offline replay & preset generator (`tools/PspReplayCalibrator`).

---

## Installation

1. Download the release bundle matching your VRCFaceTracking version from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases):
   - **VRCFaceTracking 6.0 / 5.4.5+ (Steam / `.NET 10`)**: `VRCFT-PicoSpacePro-net10.0.zip`
   - **VRCFaceTracking 5.2.x (`.NET 7`)**: `VRCFT-PicoSpacePro-net7.0.zip`
2. Open VRCFaceTracking -> **Module Registry** -> **Install Module from `.zip`** (or extract into `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\`).
3. Restart VRCFaceTracking. The module appears as **PICO Space Pro**.

---

## PICO Connect 20.x Setup Notes

In your PICO Connect settings (or config JSON):
- Set **`faceTrackingMode = 1`** (full face + eye blendshape streaming).
- Set **`faceTrackingTransferProtocol = 2`** (`StreamingHeader16` over UDP `29765`).

> **Important (PICO Connect TMP 20.6.7 on Windows):** Do **not** set `faceTrackingMode = 2` on Windows PICO Connect TMP 20.6.7 — the client automatically resets `faceTrackingMode = 2` back to `0` (disabled). Use `faceTrackingMode = 1`.

---

## Live JSON Hot-Reload Tuning

Copy [`config/PicoSpaceProConfig.example.json`](config/PicoSpaceProConfig.example.json) to either:
- `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json`, or
- `PicoSpaceProConfig.json` next to `PicoSpaceProModule.dll`.

Save any change while VRCFaceTracking is running; the module debounces and hot-reloads the configuration automatically within ~200 ms. Built-in presets:
- `"PspDefault"` — empirically tuned defaults for PICO Space Pro
- `"RawNeutral"` — unboosted, unfiltered pass-through for A/B comparison

---

## Personal Calibration Workflow

Every face and headset fit has slightly different rest offsets. You can generate a personalized `PicoSpaceProConfig.json` in 2 minutes:

1. **Record a 10-stage capture** with the read-only probe (close VRCFaceTracking temporarily so UDP `29765` is free):
   ```bash
   python tools/psp_face_probe.py sample --out captures/my_psp_sample.jsonl
   ```
2. **Replay and generate a calibrated config**:
   ```bash
   dotnet run --project tools/PspReplayCalibrator -- captures/my_psp_sample.jsonl \
     --preset PspDefault \
     --out-config PicoSpaceProConfig.json \
     --out-report captures/my_psp_report.md
   ```
3. Copy the generated `PicoSpaceProConfig.json` into `%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json` (changes apply live).

---

## Optional: Local Headset Icon Extraction

To keep this repository 100% MIT-licensed, the bundled module card icon (`src/VRCFT.PicoSpacePro/Assets/space-pro-hmd.png`) is an original minimalist VR headset silhouette.

If you prefer to display the headset artwork from your own local Windows PICO Connect installation, run:

```bash
python tools/extract-pico-connect-icon.py
```

This extracts the PNG from your local `app.asar` into `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\Assets\space-pro-hmd.png`, which the module automatically prefers over the embedded icon.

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
3. Build, test, and package both `net10.0` and `net7.0` bundles:
   ```bash
   dotnet build VRCFT-PicoSpacePro.sln -c Release
   dotnet test VRCFT-PicoSpacePro.sln -c Release --no-build
   ./tools/package.sh
   ```

---

## License & Disclaimer

Licensed under the [MIT License](LICENSE).

This is an independent open-source community project and is not affiliated with, endorsed by, or sponsored by PICO, ByteDance, or VRCFaceTracking.
