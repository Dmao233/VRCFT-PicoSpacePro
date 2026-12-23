<div align="center">

<a href="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest">
  <img src="docs/images/hero-banner-en.png" alt="VRCFT-PicoSpacePro: when you smile, your avatar smiles too. Eye and face tracking modules for VRCFaceTracking, for PICO Space Pro and PICO 4 Pro" width="100%" />
</a>

<br />
<br />

<a href="https://github.com/benaclejames/VRCFaceTracking"><img src="docs/images/vrcft-official-icon.png" alt="VRCFaceTracking icon" width="88" /></a>

**Eye and face tracking modules for [VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking)**<br />
Import one `.zip` and go. The desktop app is optional.

[![Release](https://img.shields.io/badge/Release-v1.5.3-38BDF8?style=flat-square&logo=github&logoColor=white)](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest)
[![VRCFT](https://img.shields.io/badge/VRCFaceTracking-6.0%20%7C%205.4.5%2B%20%7C%205.2.x-22D3EE?style=flat-square)](https://docs.vrcft.io/)
[![Target Frameworks](https://img.shields.io/badge/.NET-10.0%20%26%207.0-0EA5E9?style=flat-square&logo=dotnet&logoColor=white)](#installation)
[![License](https://img.shields.io/badge/License-MITNC--1.0-EF4444?style=flat-square)](LICENSE)

[简体中文](README_zh.md) · **English**

[In 30 Seconds](#in-30-seconds) · [Installation](#installation) · [What You Should See](#what-it-looks-like-when-it-works) · [No Signal?](#no-signal-check-these-three) · [Two Modules](#two-headsets-two-modules) · [Studio](#studio) · [Calibration Modes](#three-calibration-modes) · [Benchmark](#cross-user-zero-config-benchmark) · [Architecture](#signal-processing-architecture) · [Calibration Data](#community-calibration-submissions) · [FAQ](#faq)

</div>

---

## In 30 Seconds

| Question | Answer |
| :--- | :--- |
| **What is this?** | Two standalone modules for VRCFaceTracking (VRCFT) that bring your headset's eye and face tracking into VRChat. One is for **PICO Space Pro**, the other for **PICO 4 Pro**. |
| **Desktop&nbsp;app?** | **Not needed.** The module does all of the tracking. Studio, the desktop app, only helps you install, calibrate and find problems. Tracking is the same without it. |
| **Streaming?** | **PICO Connect only.** With Virtual Desktop or any other streaming app, these modules receive no data. |
| **Which file?** | **One** ZIP. Pick it by headset and VRCFT version from [this table](#route-a-module-zip-only-no-desktop-app). |
| **Calibration?** | Automatic. Put on the headset, relax and look ahead for 2–3 seconds. It adapts to you. |
| **Is&nbsp;it&nbsp;working?** | On the VRCFT home page the module is switched on **and** outgoing OSC is above 0. [See real screenshots](#what-it-looks-like-when-it-works) |
| **No signal?** | [Check three things](#no-signal-check-these-three): the streaming app, the switch in the headset, and two numbers in PICO Connect. |

---

## Installation

Pick either route. Both end with the same module running inside VRCFT.

| | Route A: module ZIP only | Route B: with Studio |
| :--- | :--- | :--- |
| **Install** | Import one `.zip` in VRCFT | One click, picks the right version |
| **Update** | Uninstall the old version, restart VRCFT, then import the new one | One click |
| **PICO Connect settings** | You check two numbers yourself | Checked for you, with a one-click repair |
| **Calibration** | Automatic in 2–3 seconds | The same, plus guided calibration, live tuning and save and lock |

### Route A: Module ZIP Only (No Desktop App)

1. Download **one** ZIP that matches your headset and VRCFT version. VRCFT shows its version under Settings → About.

   | VRCFT version | PICO Space Pro | PICO 4 Pro |
   | :--- | :--- | :--- |
   | **6.0 / 5.4.5+ (Steam / `.NET 10`)** | [`VRCFT-PicoSpacePro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net10.0.zip) | [`VRCFT-Pico4Pro-net10.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net10.0.zip) |
   | **5.2.x (Legacy / `.NET 7`)** | [`VRCFT-PicoSpacePro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-PicoSpacePro-net7.0.zip) | [`VRCFT-Pico4Pro-net7.0.zip`](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/VRCFT-Pico4Pro-net7.0.zip) |

2. Open VRCFT → **Module Registry** → install from `.zip` (the **+** button next to the search box in 6.0) and choose the file you downloaded. Do not extract it first.
3. Remove every other PICO module, then restart VRCFT. They share UDP `29765` and would take data from each other.
4. Check two numbers in PICO Connect: `faceTrackingMode = 1` and `faceTrackingTransferProtocol = 2`. [Where to change them](#no-signal-check-these-three)
5. Connect the headset in PICO Connect → start **SteamVR** → open **VRCFT** → enter VRChat, relax and look ahead for 2–3 seconds. [This is what you should see](#what-it-looks-like-when-it-works)

> **When you update the module**: click **Uninstall** on the old version in Module Registry, **restart VRCFT**, then import the new `.zip`. Replacing a DLL that is in use can crash VRCFT.

<details>
<summary><strong>Prefer to copy the files yourself?</strong></summary>

Extract the ZIP into the matching folder under `%APPDATA%\VRCFaceTracking\CustomLibs\`, then restart VRCFT:

- PICO Space Pro: `6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812`
- PICO 4 Pro: `d710bc63-6912-4650-8050-0286fd46d1c8`

</details>

### Route B: With the Optional Studio App

1. Download **`PspCalibrationStudio-win-x64.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) and extract all of it to a regular folder.
2. Run **`PspCalibrationStudio.exe`**. It needs no .NET or Python, and the modules for both headsets are inside. If it does not open, see item 2 of the [FAQ](#faq).
3. In **Modules**, pick your headset and click **Install**. Studio matches your VRCFT version, backs up other PICO modules and checks PICO Connect. If it asks for a repair, click once, then open PICO Connect again.
4. Connect the headset in PICO Connect → start **SteamVR** → open **VRCFT** → enter VRChat, relax and look ahead for 2–3 seconds. [This is what you should see](#what-it-looks-like-when-it-works)
5. Are you the only one who wears the headset? Once it looks right, click **Save and lock** in **Tuning**, and it stops relearning.

<details>
<summary><strong>Another way: the Windows batch installer (PICO Space Pro only)</strong></summary>

1. Download **`VRCFT-PicoSpacePro-Windows-OneClick.zip`** from [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest) and extract all of it before you run anything. Do not start it from inside an archive viewer.
2. Double-click **`Install_OneClick.bat`**. It detects your VRCFT version, backs up other PICO modules, installs the module and checks PICO Connect. If the settings need a change while PICO Connect is running, it asks first: close and fix it now, or do it yourself later (the default).
3. To uninstall or go back to an older module, double-click **`Uninstall_Rollback.bat`**. It asks whether to restore the latest backup, and keeps your settings by default.

The ZIP also has a recorder that needs no Python, `calibration\Sample_For_Calibration.bat`, for sending in [calibration data](#community-calibration-submissions).

</details>

---

## What It Looks Like When It Works

These are real screenshots of VRCFT 6.0 with a PICO Space Pro, shown in Chinese. The PICO 4 Pro module has its own name and icon, and your version number is the one you installed.

**1. Home: the module is on and data is going out**

<p align="center">
  <img src="docs/images/vrcft-paired-home.png" alt="VRCFT home page: the PICO Space Pro module is switched on, eye and face tracking are marked active, and OSC sends 95 messages per second" width="760" />
</p>

- The switch next to the module is on, and below its name it says `Eye Tracking Active` and `Face Tracking Active` (眼追已激活, 面捕已激活).
- `msgs/sec Outgoing` (传出) under OSC is above 0 and keeps changing. **This is the one that matters most**: the module also says active when no data arrives.

**2. Module Registry: the module is installed**

<p align="center">
  <img src="docs/images/vrcft-paired-registry.png" alt="VRCFT Module Registry: PICO Space Pro by Dmao233 is marked Installed in the list, with its version and description on the right" width="760" />
</p>

- **PICO Space Pro** by `Dmao233` says **Installed**.
- **Virtual Desktop**, just above it, is a separate module by Virtual Desktop, Inc. It is not part of this project, and the modules here do not need it.

---

## No Signal? Check These Three

If the outgoing number stays at 0, or your avatar's face does not move, check these in order:

1. **Streaming app and start order**: you have to stream with **PICO Connect**. Virtual Desktop and other apps do not work. Connect the headset in PICO Connect first, then start SteamVR, and open VRCFT last.
2. **The switch in the headset**: put on the headset and turn on eye and lip tracking under **Lab** in its settings.
3. **Two numbers in PICO Connect**: in its `settings.json`, these two entries under `lab` should be:

   ```json
   "faceTrackingMode": 1,
   "faceTrackingTransferProtocol": 2
   ```

   - **Quit PICO Connect completely** first, including its system tray icon. Then edit the file and open it again. It reads the settings only when it starts, and may write the old values back when it quits.
   - Do not set `faceTrackingMode` to `2`: PICO Connect TMP 20.6.7 resets it to `0`.
   - The file is in `%APPDATA%\PICO Connect\`. If your PICO Space Pro uses the TMP build, look in `%APPDATA%\PICO Connect TMP\`.
   - With Studio there is nothing to edit. One click in **Modules** does it.

Still no signal? Make sure only one PICO module is installed. Then close VRCFT and open **Diagnostics** in Studio. It names the reason: the port is in use, PICO Connect is not running, it is running but sends nothing, it is connected but sends no face data, every value is 0, the data looks like another headset, or the data is not recognized.

---

## Two Headsets, Two Modules

Both modules are built from the same source. Each one is a standalone DLL with its own identity, settings and defaults. They share UDP `29765`, so **install only the one for your headset**.

| | PICO Space Pro | PICO 4 Pro |
| :--- | :--- | :--- |
| System and streaming | PICO OS 6, PICO Connect 20.x | PICO OS 5, PICO Connect 10.6.x |
| Module | `PicoSpaceProModule.dll` | `Pico4ProModule.dll` |
| Settings | `PicoSpaceProConfig.json` | `Pico4ProConfig.json` |
| Eyes | One combined signal for both eyes: strong alignment, and smoothing of its 30 Hz steps | One camera per eye: separate blinks and gaze, natural convergence, quicker eye movement |
| Winks | The firmware can report both eyes as half closed, so the module holds the wink | The closed eye follows the open one. Two eyes that really are half closed stay that way |
| Smiles | Strong smile-blink guard | Gentle guard, so a big smile does not look wide-eyed |
| Face | Same curves as v1.4.1 | Softer curves for speech, smile, funnel, pucker, cheeks and tongue |
| Highest resting jaw that Auto accepts | `0.28` | `0.32` |

**PICO Space Pro users can update safely.** The tests compare its output with v1.4.1 frame by frame. Only one thing has changed since: the resting jaw that Auto accepts went from `0.24` to `0.28`.

<details>
<summary><strong>What the PICO 4 Pro defaults change (simulated signal)</strong></summary>

The same **simulated** PICO 4 Pro signal (90 Hz), sent through the module in three ways:

| What is compared | Straight mapping | Space Pro defaults | PICO 4 Pro defaults |
| :--- | ---: | ---: | ---: |
| Strongest mouth or jaw channel at rest (0 is best) | 0.306 | 0.000 | **0.000** |
| Wink: openness of the open eye | 0.85 | 1.00 | **1.00** |
| Wink: how far the open eye is pulled off target (0 is best) | 0.000 | 0.603 | **0.000** |
| Natural convergence kept | 101% | 25% | **87%** |
| Both eyes half closed after a wink, left / right | 0.48 / 0.47 | 0.00 / 1.00 | **0.45 / 0.47** |
| Eye openness during a big smile | 0.60 | 1.00 | **0.72** |
| Sideways mouth: frames showing both sides (of 270) | 270 | 0 | **0** |
| Flickering tongue: largest jump between two frames | 1.00 | 0.18 | **0.24** |

*These are design checks, not measurements from a real headset. Recordings from PICO 4 Pro users are what will refine the values, so please [send one](#community-calibration-submissions).*

</details>

---

## Studio

An optional Windows app that installs, calibrates, tunes and finds problems in one window. The modules track exactly the same without it.

<div align="center">
  <img src="docs/images/studio-showcase-en.png" alt="The four pages of Studio: Modules says Ready for VRChat, Calibration is recording a smile, Tuning lists the gaze, face and tongue switches, and Diagnostics points at the tracking stream" width="100%" />
  <br />
  <sub>The four pages: Modules, Calibration, Tuning and Diagnostics. Shown with sample data.</sub>
</div>

<br />

- **Modules**: pick your headset and install or update in one click. Studio finds your VRCFT and its version (Steam, Microsoft Store or a folder of your own). Other PICO modules are backed up first and can be rolled back, and the Virtual Desktop module is left alone. It contacts GitHub only when you click **Check for updates**, and can also update Studio itself in-app with SHA-256 verification and automatic rollback.
- **Calibration**: copy ten expressions from a 3D avatar in about 54 seconds. Tones tell you when to act and when to relax, so you do not have to watch the window. If you were not looking straight ahead in the first step, it records that step again once. Apply the result as your Personal profile, or export an anonymous ZIP.
- **Tuning**: stand at a VRChat mirror and flip a switch. You see it in about 200 ms, without restarting VRCFT. If your gaze is off, click **Recenter now**: it counts down 3 seconds and learns again. When it looks right, click **Save and lock**.
- **Diagnostics**: four read-only checks for PICO Connect settings, the tracking stream, host and module, and the live configuration. When there is no signal, it names the reason and what to do next. The report you can copy leaves out paths, account names and network addresses.
- **Quick guide and release notes**: four steps take you to the mirror on first launch, and after an upgrade you see what changed. Both can be reopened from the title bar.

---

## Three Calibration Modes

| Mode | What it does | Best for |
| :--- | :--- | :--- |
| **Auto** (default) | Takes 2–3 seconds each session to learn your relaxed eyelids, gaze center, jaw and mouth | Most people, and headsets that are shared |
| **Personal** | Uses fixed values and stops learning. Comes from Save and lock or from guided calibration | A headset only you wear |
| **Raw** | Passes the headset signal straight through | Comparing at a mirror |

- **When it learns again**: Auto starts over after 5 seconds without a signal, or when you click **Recenter now**. Eyes and face can be switched off separately (`AutoEye`, `AutoFace`).
- **Saving does not change the look**: what Auto has learned goes into your settings only when you save and lock. To go back, switch to Auto or click **Restore**.
- **High resting jaw**: if yours is above [the limit for your headset](#two-headsets-two-modules), the face baseline may never lock. Studio tells you, and guided calibration solves it.
- **Editing by hand**: the settings files are in `%APPDATA%\VRCFaceTracking\`. Changes apply as soon as you save, without a restart.
- **Older settings**: PICO Space Pro settings from v1.3.0 or earlier switch to Auto if you never changed them. If you did, they are kept as they are (`Legacy`) and never silently replaced.

---

## Cross-User Zero-Config Benchmark

Two people each made a recording with a PICO Space Pro (PICO Connect 20.6.7 TMP, 90 Hz), which was then played back through the compiled module. Their relaxed faces read very differently: `EyeBlink` was `0.124` for User A and `0.314` for User B; `MouthRollLower` was `0.190` and `0.516`. Fixed values that suit one person leave the other with half-closed eyes, a downward gaze and a twitching mouth. That is why Auto learns every wearer anew.

<div align="center">
  <img src="docs/images/universal-benchmark-en.png" alt="Chart comparing 90 Hz replays of User A and User B. The numbers are in the table below" width="100%" />
</div>

<br />

| Measured | Before | Auto |
| :--- | :--- | :--- |
| Eye openness at rest (User B) | `0.665` | **`1.000`**, and a closed eye is still `0.000` |
| Vertical gaze error at rest (User A / B) | `0.092` / `0.356` | **`0.000`** / **`0.033`** |
| Frames with a false mouth trigger at rest (User B) | `316 / 316` | **`0 / 176`** |
| Eye openness during a big smile (User A / B) | `0.729` / `0.518` | **`0.997`** / **`0.842`**, and a real blink is still `0` |
| Frames with both sides of the mouth active | `3,133` | **`0`** |

*Measured with v1.4.0. "Before" is v1.1.1; for the smile row it is the smile-blink guard switched off, and for the last row the raw signal. The learned baseline did not drift during a 10-second smile. Since v1.4.0 only one thing has changed in Auto: it accepts a higher resting jaw.*

---

## Signal Processing Architecture

<div align="center">
  <img src="docs/images/pipeline-architecture.png" alt="Diagram of the signal path in four steps: PICO Connect data, session fit, headset profile, VRCFaceTracking. Described in the text below" width="100%" />
  <br />
  <sub>Left to right: receive data from PICO Connect → learn how your face rests this time → apply the headset profile → write to VRCFaceTracking.</sub>
</div>

<br />

- **No memory allocated while processing**: from decoding to output, a frame allocates no managed memory. A test checks this.
- **One core, two standalone DLLs**: shared source is compiled into each module, so there is no copied code and no shared assembly for the host to resolve. Tests load both side by side with VRCFT 5.2's own loader.
- **Two packet formats**: `StreamingHeader16` (UDP `29765`, 912 bytes) and `StreamingBodyOnly` (UDP `29763`, 892 bytes). By default the module listens on this PC only, and answers PICO Connect's `MARCO` heartbeat with `POLO`. The PICO 4 Pro module also accepts packets with only the 72 weights (288 bytes) and works without a timestamp.
- **Writes only its own channels**: the module fills in the channels VRCFT assigned to it and nothing else. Without a measured pupil it writes `0` on 6.0+ and a neutral `3.5` on 5.x.
- **External tongue direction**: it can receive `TJR1` / `TJR2` data (UDP `127.0.0.1:45682`). Off by default.
- **More than 300 automated tests**: they cover both modules, Space Pro against v1.4.1, both .NET runtimes, different wearers, long-held expressions, live reload and reconnects.

---

## Community Calibration Submissions

Eyes, faces and headset fit differ from person to person. Your recording helps the defaults suit more people, and PICO 4 Pro data is especially welcome.

1. Open **Calibration** in Studio. If VRCFT is running, click **Stop VRCFT** first to free the tracking ports.
2. Copy ten expressions from the 3D avatar, about 54 seconds.
3. Click **Export anonymous ZIP** and send `psp_calibration_<timestamp>.zip` or `p4p_calibration_<timestamp>.zip` to:

> **Submission email**: `gucenfang@icloud.com`<br />
> **Suggested subject**: `[PSP Calibration]` or `[P4P Calibration]`, plus a nickname if you like

**Privacy**: the ZIP holds only face tracking numbers, timing data, step labels, the headset model and the app version. It has **no** video, audio, user name, computer name or IP address, and is used only to improve this project's calibration values.

---

## FAQ

<details>
<summary><strong>1. VRCFT shows <code>No Modules Loaded</code>, and the log mentions <code>System.Runtime, Version=10.0.0.0</code></strong></summary>

Your VRCFT is **5.2.x (`.NET 7`)**, but the module you installed is the `net10.0` one. Install the **`net7.0`** ZIP for the same headset instead, or let Studio reinstall it, which picks the right version.

</details>

<details>
<summary><strong>2. Studio does not open</strong></summary>

- **Windows blocks it**: right-click `PspCalibrationStudio.exe` → **Properties** → tick **Unblock** at the bottom, or allow it in your antivirus.
- **It says WebView2 is missing**: follow the prompt to install Microsoft Edge WebView2, then retry.
- **No window at all**: your Windows 10 is probably missing updates, and Event Viewer shows `0x80131506`. Download the latest Studio, or install all Windows updates first. VRCFT 6.0 also runs on .NET 10, so if it does not open either, update Windows.

</details>

<details>
<summary><strong>3. My gaze is off, or my face moves while I relax</strong></summary>

- **Gaze is off**: click **Recenter now** in Studio under **Tuning**, then relax and look straight ahead during the countdown. Without Studio, restart VRCFT and it learns again.
- **Face moves while relaxed**: stay relaxed for a few seconds so the face baseline can finish learning. If it never locks, your resting jaw may read high. Make a Personal profile with **guided calibration**.

</details>

<details>
<summary><strong>4. I own both headsets, or switched from one to the other</strong></summary>

With Studio, pick the headset in **Modules** and install. The other module moves to a backup, your settings for both are kept, and the **Back to** button undoes the switch. If you installed both by hand, Studio warns you and can keep just one with a click.

Without Studio, uninstall the other module in VRCFT's Module Registry, restart VRCFT, then import the ZIP for the headset you use now.

</details>

<details>
<summary><strong>5. I had an internal 2.0.0 test build, and Studio does not offer an update</strong></summary>

Public version numbers are lower than the test number `2.0.0`, so no update is offered. Click **Reinstall** once in **Modules** to move to the public version.

</details>

<details>
<summary><strong>6. Release history</strong></summary>

Full notes are on the [Releases](https://github.com/Dmao233/VRCFT-PicoSpacePro/releases) page.

- **`v1.5.3`**: Native in-app Studio self-update with progress, SHA-256 and Windows 10 non-CET verification, atomic replacement with automatic rollback, `SHA256SUMS.txt` release checksums, and manual ZIP fallback.
- **`v1.5.2`**: Redesigned dark Studio interface with a blurred room backdrop, finer UDP no-signal diagnostics and safe PICO Connect repair, CET compatibility fix for older Windows 10, guided neutral gaze checks with median/MAD fitting, and Space Pro Auto resting jaw limit raised from `0.24` to `0.28`.
- **`v1.5.1`**: A GitHub Star button in Studio's title bar, a clear message and log when startup fails, and automatic detection of standard and Microsoft Store VRCFT folders.
- **`v1.5.0`**: A dedicated PICO 4 Pro module with separate eyes and face tuning for its lower camera. Studio switches between both headsets and backs up automatically.
- **`v1.4.1`**: Separate switches for automatic eye and face calibration, save and lock, a quick guide and release notes.
- **`v1.4.0`**: Automatic session calibration in 2–3 seconds. Studio brings modules, 3D guided calibration, live tuning and diagnostics together.
- **`v1.3.0`**: The standalone `.NET 10` single-file recorder `PspCalibrationStudio.exe`.
- **`v1.2.0`**: A graphical Windows recorder that needs no Python.
- **`v1.1.1`**: Separate update addresses for `net7.0` and `net10.0`. The installer finds custom folders and Microsoft Store installs.
- **`v1.1.0`**: Critically damped gaze smoothing, conjugate gaze, the wink latch and left/right mouth separation.
- **`v1.0.1`**: First public release for `net10.0` / `net7.0`, with a Windows one-click installer and rollback.

</details>

<details>
<summary><strong>7. Building and packaging from source</strong></summary>

You need the `.NET 10 SDK`, `Python 3` and `Node.js 20.19+` (for the Studio interface). The VRCFT reference assemblies are not in the repository. [AGENTS.md](AGENTS.md) explains where to put them.

```bash
# 1. Build, and run all tests (more than 300)
dotnet build VRCFT-PicoSpacePro.sln -c Release
dotnet test VRCFT-PicoSpacePro.sln -c Release

# 2. Build the Studio interface and create all 6 release archives
./tools/package.sh
```

The results are in `artifacts/`:

- `PspCalibrationStudio-win-x64.zip`: the Studio desktop app (optional)
- `VRCFT-PicoSpacePro-Windows-OneClick.zip`: batch installer and rollback for PICO Space Pro
- `VRCFT-PicoSpacePro-net10.0.zip`, `VRCFT-Pico4Pro-net10.0.zip`: modules for VRCFT 6.0 / 5.4.5+
- `VRCFT-PicoSpacePro-net7.0.zip`, `VRCFT-Pico4Pro-net7.0.zip`: modules for VRCFT 5.2.x

</details>

---

## License & Attribution

- **Author**: [Dmao233](https://github.com/Dmao233)
- **License**: Licensed under [**MITNC-1.0** (`LicenseRef-MITNC-1.0`, MIT + NO CLAUDE)](LICENSE).
- **Independent project**: This is an independent community module. It is not an official VRCFaceTracking or PICO project, and has no affiliation with either team or with ByteDance.
- **VRCFaceTracking icon**: The icon shown in this README comes from [benaclejames/VRCFaceTracking](https://github.com/benaclejames/VRCFaceTracking) (Apache-2.0, Copyright 2024 benaclejames) and is used only to identify the host application. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- **Headset pictures and trademarks**: The headsets in the module icons and in the pictures on this page are official PICO product pictures. The PICO Space Pro picture comes from local PICO Connect client assets, and the PICO 4 Pro picture is the one known from the community's 2023 VRCFT module. PICO trademarks and product designs belong to their respective owners.
