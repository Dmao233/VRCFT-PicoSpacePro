<div align="center">

<a href="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest">
  <img src="docs/images/hero-banner-en.png" alt="VRCFT-PicoSpacePro v1.4.1 — Universal Eye & Face Tracking Engine and All-in-One Studio for PICO Space Pro" width="100%" />
</a>

<br />

[![Release](https://img.shields.io/badge/Release-v1.4.1-38BDF8?style=flat-square&logo=github&logoColor=white)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest)
[![VRCFT](https://img.shields.io/badge/VRCFaceTracking-6.0%20%7C%205.4.5%2B%20%7C%205.2.x-22D3EE?style=flat-square)](https://docs.vrcft.io/)
[![Target Frameworks](https://img.shields.io/badge/.NET-10.0%20%26%207.0-0EA5E9?style=flat-square&logo=dotnet&logoColor=white)](#installation)
[![License](https://img.shields.io/badge/License-MITNC--1.0-EF4444?style=flat-square)](LICENSE)

[简体中文](README_zh.md) · **English**

[Installation](#installation) · [Studio Tour](#pico-space-pro-studio-v141) · [Benchmark](#cross-user-zero-config-benchmark) · [Architecture](#signal-processing-architecture) · [Calibration Data](#community-calibration-submissions) · [FAQ](#faq)

</div>

---

A dedicated **[VRCFaceTracking](https://docs.vrcft.io/)** universal eye and face tracking module engineered specifically for **PICO Space Pro** (PICO OS 6 / PICO Connect 20.x).

Instead of hardcoding a single wearer's resting bias, the module pairs a **2–3 second session auto-calibration engine** with the all-in-one **PICO Space Pro Studio** desktop app. No Python, no manual JSON editing — put on your headset, relax and look forward for a moment, and the module automatically adapts eye blink floors, vertical gaze center, and resting mouth baselines for any wearer. New in `v1.4.1`: once the fit looks right, **Save and lock** it in one click and automatic calibration stays off. Works on both **VRCFT 6.0 / 5.4.5+ (`.NET 10`)** and **VRCFT 5.2.x (`.NET 7`)**.

---

## PICO Space Pro Studio v1.4.1

<div align="center">
  <img src="docs/images/studio-showcase-en.png" alt="PICO Space Pro Studio v1.4.1 Four-Tab Showcase" width="100%" />
</div>

- **Modules & Online Updates**: Auto-detects Steam, custom-path, and MSIX VRCFaceTracking installations along with the exact runtime (`net10.0` vs `net7.0`). Installs or upgrades the embedded module in one click, safely backs up conflicting legacy PICO modules without touching VirtualDesktop, checks GitHub Releases on demand, and supports instant rollback.
- **First-Run Guide & Release Notes** *(new in v1.4.1)*: New users get a four-step guide from install to first mirror. After an upgrade, Studio opens with what changed, and a newer GitHub release shows its notes before you download anything. Both can be reopened from the title bar.
- **Guided Calibration with 3D Demonstrations**: Default `Auto` mode works out of the box. For enthusiasts wanting a tailored curve, copy a 3D avatar as it performs each of the 10 capture stages, with live meters showing what the headset reads, to apply a personal calibration profile in one click or export an anonymized ZIP for community tuning.
- **Live Mirror Tuning (200 ms Hot-Reload)**: Switch between `Auto`, `Personal`, and `Raw` live in front of a VRChat mirror. Eye and face auto-calibration have separate switches (`AutoEye`, `AutoFace`), and **Save and lock** turns the current fit into a fixed `Personal` profile. Includes one-click **Recenter**, Smile-Blink Guard, Conjugate Gaze, Wink Collapse Latch, and a live tongue response curve preview — changes apply atomically in ~200 ms with zero VRCFT restart.
- **4-Point Preflight Diagnostics**: Verify PICO Connect protocol (`Mode 1 · Protocol 2`), live UDP `29765 / 29763` packet rate, host runtime match, and config hot-reload status at a glance, with one-click copy of a sanitized diagnostic report.

---

## Installation

### Option 1: PICO Space Pro Studio (Recommended, Single-File Zero-Dependency)

1. Download **`PspCalibrationStudio-win-x64.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) and extract it to a regular folder.
2. Launch **`PspCalibrationStudio.exe`** (self-contained `.NET 10` + offline WebView2 UI with both `v1.4.1` module payloads embedded — no `.NET` runtime or Python needed).
3. On the **Modules** home screen, click **Install / Reinstall bundled**. Studio matches your VRCFT runtime, backs up legacy PICO modules, and verifies PICO Connect settings (`faceTrackingMode = 1`, `faceTrackingTransferProtocol = 2`).
4. Connect PICO Space Pro → launch **SteamVR** → open **VRCFaceTracking** → relax and look straight ahead for 2–3 seconds in VRChat for automatic session lock.
5. If you are the only wearer, calibrating once or twice is enough: open **Tuning** in Studio and click **Save and lock** to keep this fit and turn automatic calibration off.

<details>
<summary><strong>Option 2: Lightweight Windows One-Click Batch Installer & Rollback</strong></summary>

1. Download **`VRCFT-PicoSpacePro-Windows-OneClick.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) and extract it completely (do not double-click inside an archive viewer).
2. Run **`Install_OneClick.bat`** to auto-detect your VRCFT host (`net10.0` vs `net7.0`, never silently falling back to `net10.0`), back up old PICO modules safely, install `v1.4.1`, and verify PICO Connect settings.
3. Run **`Uninstall_Rollback.bat`** anytime to uninstall and optionally restore the latest backup under `%APPDATA%\VRCFaceTracking\Backup\ReplacedPicoModules_*` (keeps your config by default).

</details>

<details>
<summary><strong>Option 3: Manual .zip Import Inside VRCFaceTracking</strong></summary>

Download the exact bundle matching your VRCFaceTracking version from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest):

| VRCFaceTracking Version | Module Package | Notes |
| :--- | :--- | :--- |
| **VRCFT 6.0 / 5.4.5+ (Steam / `.NET 10`)** | `VRCFT-PicoSpacePro-net10.0.zip` | Isolated `DownloadUrl` targeting `net10.0.zip` |
| **VRCFT 5.2.x (Legacy / `.NET 7`)** | `VRCFT-PicoSpacePro-net7.0.zip` | Isolated `DownloadUrl` targeting `net7.0.zip` with assembly audit tests |

Open VRCFaceTracking → **Module Registry** → **Install Module from `.zip`** (or extract to `%APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\`), remove conflicting legacy PICO modules, and restart VRCFT.

</details>

---

## Cross-User Zero-Config Benchmark

<div align="center">
  <img src="docs/images/universal-benchmark-en.png" alt="Cross-User 90 Hz Zero-Config Auto-Calibration Replay Benchmark" width="100%" />
</div>

Multi-user 90 Hz real-device captures on **PICO Space Pro + PICO Connect 20.6.7 TMP** (`StreamingHeader16`, UDP `29765`) revealed large wearer-dependent resting baselines (e.g., User A neutral `EyeBlink = 0.124`, `MouthRollLower = 0.190` vs. User B `EyeBlink = 0.314`, `MouthRollLower = 0.516`, `GazeY = -0.191`). Static PICO 4 Pro multipliers or single-user fitted offsets break immediately on a second wearer, causing half-closed eyes, downward gaze bias, and permanent resting mouth artifacts.

| Dimension | Legacy P4P / Single-User Static Preset | `VRCFT-PicoSpacePro v1.4.0` (Default `Auto`) |
| :--- | :--- | :--- |
| **Cross-User Eye Blink Floor (`0.00–0.42`)** | High-floor wearers stay half-closed (`0.665–0.686`) | **2–3s session lock**: both wearers reach **`1.000`** neutral openness & **`0.000`** full blink |
| **Neutral Gaze Center & Desk-Look Guard** | Vertical bias leaves avatar staring down (`-0.356`) | Relative gate + **excursion-return guard** centers gaze (`0.000 / -0.033`) without absorbing desk gazes |
| **Resting Mouth Bias & Drift Immunity** | Resting mouth channels false-trigger at `0.40–0.56` | Intent-gated estimator **locks at 15 calm blocks (~1.5s)**: **`0` false triggers**, **0% drift** over 10s held smiles |
| **Smile → Blink Crosstalk Guard** | Full smiles pull blink up by `+0.215` (squinting) | Cross-user conditional floor rescues smile openness (**`0.518 → 0.842`** / **`0.729 → 0.997`**) while true blinks hit `0` |
| **30 Hz Stepped Gaze & Mouth Crosstalk** | Stepped jumps & simultaneous `MouthL/R` activation | Dual-state critically-damped spring (**0% overshoot**) + post-filter `MouthL/R` exclusion (**`3,133 → 0` frames**) |
| **Near-Binary `TongueOut` Snapping** | Instant pop-in/out & flicker on drop frames | Asymmetric rise/fall envelope + short-drop hold window |

*Measured on `v1.4.0`. The `Auto` signal path is unchanged in `v1.4.1`.*

### Three-Tier Mutually Exclusive Calibration Model

- **`Auto` (Default)**: Zero static per-user offsets; learns eye and face anchors per session and resets cleanly on `≥ 5s` disconnect or one-click **Recenter**. `AutoEye` and `AutoFace` can be switched off independently. The learned numbers are written to `PicoSpaceProSessionSnapshot.json` for Studio, and are never applied to your config unless you lock them.
- **`Personal` (Fixed)**: Created by **Save and lock** from the current `Auto` session, which keeps the same look, or fitted via Studio's 10-stage live capture. Online calibration is off, so offsets and curves are applied strictly once (zero double-subtraction). **Restore** or `Auto` brings back the previous behavior at any time.
- **`Raw` (Passthrough)**: Unmodified hardware signal for direct A/B mirror comparison.
- **Seamless `SchemaVersion = 2` Migration**: Shipped `v1.x` default configs automatically upgrade in memory to `Auto`; user-customized `v1.x` files stay intact under `Legacy` and are never silently overwritten.

---

## Signal Processing Architecture

<div align="center">
  <img src="docs/images/pipeline-architecture.png" alt="VRCFT-PicoSpacePro v1.4.1 End-to-End Signal Architecture" width="100%" />
</div>

- **Zero-Allocation Hot Path**: Verified **`0 managed bytes`** allocated over 900 consecutive frames, backed by **155 / 155 xUnit tests** covering dual-TFM assembly reference audits, cross-user blink plateaus, 10s prolonged expression anti-drift, atomic frame-boundary hot-reload, and disconnect resets.
- **Native Dual Protocol Support**: Decodes both `StreamingHeader16` (UDP `29765`, 912 B) and `StreamingBodyOnly` (UDP `29763`, 892 B) with built-in loopback `MARCO\0 → POLO` handshake.
- **Strict Host Ownership**: Respects `(ownsEye, ownsFace)` isolation; writes `0f` pupil diameter on VRCFT `6.0+` (avoiding constricted pupils) and neutral `3.5f` on VRCFT `5.x`; includes an opt-in `TJR1/TJR2` external directional tongue UDP bridge (`127.0.0.1:45682`, disabled by default).

---

## Community Calibration Submissions

Face shapes and headset fit vary widely. If you would like to help broaden `VRCFT-PicoSpacePro`'s multi-user calibration priors, you can submit an anonymized 10-stage capture straight from Studio:

1. Launch **`PspCalibrationStudio.exe`** → open **Guided Calibration** (if VRCFT is running, click Stop VRCFT in the app to rebind UDP `29765` automatically within 1 second).
2. Copy the avatar's demonstration through the 10 stages (~50 seconds total).
3. Click **Export Anonymized ZIP** and email `psp_calibration_<timestamp>.zip` to:

> **Submission Email**: `gucenfang@icloud.com`
> **Suggested Subject**: `[PSP Calibration] Optional Nickname`

- **Privacy Guarantee**: Exported archives contain only 52-channel floating-point blendshape weights, relative timestamps, and stage tags — **never** video, audio, usernames, hostnames, or IP addresses — and are used solely to improve universal calibration defaults.

---

## FAQ

<details>
<summary><strong>1. VRCFT shows <code>No Modules Loaded</code> with <code>Could not load file or assembly 'System.Runtime, Version=10.0.0.0'</code></strong></summary>

You are running **VRCFaceTracking 5.2.x (`.NET 7`)** with the `net10.0` module installed.
Use **`PspCalibrationStudio.exe`** to reinstall automatically, or manually install **`VRCFT-PicoSpacePro-net7.0.zip`**. Both packages isolate their `module.json` `DownloadUrl` per TFM to prevent cross-runtime overwrites.

</details>

<details>
<summary><strong>2. PICO Connect is connected, but VRCFT receives no face tracking data</strong></summary>

Check these three items:
1. Ensure `%APPDATA%\PICO Connect\settings.json` has `lab.faceTrackingMode = 1` and `lab.faceTrackingTransferProtocol = 2` (PICO Connect TMP 20.6.7 resets `mode = 2` to `0`; Studio enforces `mode = 1`);
2. Launch order: **PICO Connect → SteamVR → VRCFaceTracking**;
3. Open the **Diagnostics** tab in Studio to see which of the 4 checks needs attention.

</details>

<details>
<summary><strong>3. Installed an internal 2.0.0 test build earlier and Studio does not prompt to update to 1.4.1?</strong></summary>

Because the release version was set to minor iteration `1.4.1`, machines with the `2.0.0` test build simply need one click on **Reinstall bundled** on the **Modules** tab.

</details>

<details>
<summary><strong>4. Release History (v1.4.0 – v1.0.1)</strong></summary>

- **`v1.4.0`**: Cross-user 2–3 s session auto-calibration, all-in-one Studio with module manager, 3D guided calibration, live tuning, and diagnostics.
- **`v1.3.0`**: Introduced standalone `.NET 10` single-file `PspCalibrationStudio.exe` with custom multi-resolution app icon.
- **`v1.2.0`**: Added zero-Python Windows PowerShell WPF graphical calibration collector.
- **`v1.1.1`**: Isolated `net7.0` / `net10.0` `DownloadUrl`, hardened installer host detection for custom roots & MSIX, added permanent `AssemblyReferenceAuditTests`.
- **`v1.1.0`**: Added dual-state critically-damped gaze engine, conjugate gaze, single-eye wink collapse latch, and mouth L/R differential crosstalk guard.
- **`v1.0.1`**: Initial public release with dual `net10.0` / `net7.0` targets, Windows One-Click installer/rollback, bundled HMD icon, and community calibration submission workflow.

</details>

<details>
<summary><strong>5. Building & Packaging from Source</strong></summary>

Prerequisites: `.NET 10 SDK` + `Node.js 20+` (for building the Studio offline web UI).

```bash
# 1. Build solution and run all 155 xUnit tests
dotnet build VRCFT-PicoSpacePro.sln -c Release
dotnet test VRCFT-PicoSpacePro.sln -c Release

# 2. Build offline Studio UI and produce all 4 release archives
./tools/package.sh
```

Generated artifacts under `artifacts/`:
- `PspCalibrationStudio-win-x64.zip` (Recommended all-in-one desktop Studio)
- `VRCFT-PicoSpacePro-Windows-OneClick.zip` (One-click batch installer & rollback)
- `VRCFT-PicoSpacePro-net10.0.zip` (Standalone module for VRCFT 6.0 / 5.4.5+)
- `VRCFT-PicoSpacePro-net7.0.zip` (Standalone module for VRCFT 5.2.x)

</details>

---

## License & Attribution

- **Author**: [Dmao233](https://github.com/Dmao233)
- **License**: Licensed under [**MITNC-1.0** (`LicenseRef-MITNC-1.0`, MIT + NO CLAUDE)](LICENSE).
- **Trademarks & Artwork**: Independent community project with no affiliation to PICO or ByteDance. The bundled headset icon is derived from local PICO Connect client assets; PICO trademarks and product designs belong to their respective owners.
