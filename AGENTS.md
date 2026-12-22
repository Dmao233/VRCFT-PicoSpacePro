# Contributor Guide (AGENTS.md)

## Project Scope
- Two standalone VRCFaceTracking eye and face tracking modules: **PICO Space Pro** (PICO OS 6 / PICO Connect 20.x, `src/VRCFT.PicoSpacePro`) and **PICO 4 Pro** (PICO OS 5 / PICO Connect 10.6.x, `src/VRCFT.Pico4Pro`).
- Both compile the same sources from `src/Shared` into one self-contained DLL each. Everything that differs lives in `HeadsetProfile`, `SessionTuning` and `ConfigPresets`.
- Includes the desktop Studio (`tools/PspCalibrationStudio*`), an offline `.jsonl` capture replay and calibration CLI (`tools/PspReplayCalibrator`), a read-only UDP capture probe (`tools/psp_face_probe.py`), and an xUnit test suite (`tests/VRCFT.PicoSpacePro.Tests`).

## SDK & Build Convention
- Host reference assemblies (`VRCFaceTracking.Core.dll`, `VRCFaceTracking.SDK.dll`) are never committed to git.
- `Directory.Build.props` resolves `$(VrcftSdkRoot)` in priority order:
  1. Explicit MSBuild/environment property `VrcftSdkRoot`
  2. Repository-local `.sdk/` folder (gitignored)
  3. User cache: `$(HOME)/Library/Caches/VRCFT-SDK` (macOS/Linux) or `%LOCALAPPDATA%\VRCFT-SDK` (Windows)
- Expected layout under `$(VrcftSdkRoot)`:
  - `v6.0/VRCFaceTracking.Core.dll` and `v6.0/VRCFaceTracking.SDK.dll` (for `net10.0` / VRCFT 6.0 & 5.4.5+)
  - `v5.2/VRCFaceTracking.Core.dll` and `v5.2/VRCFaceTracking.SDK.dll` (for `net7.0` / VRCFT 5.2.x)
- Keep both `net10.0` and `net7.0` building cleanly with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.

## Engineering Invariants
- **One entry type per module**: the exported module class derives directly from `ExtTrackingModule` and delegates to `TrackingModuleHost`. VRCFT 5.2 rejects an intermediate base class.
- **Space Pro output is frozen** against `tests/VRCFT.PicoSpacePro.Tests/Fixtures/space-pro-v1.4.1.json`. Tune PICO 4 Pro through its own profile.
- **VRCFT 6 pupil convention**: write `0f` when no real pupil diameter is measured on VRCFT `>= 6.0`, and neutral `3.5f` (configurable) on VRCFT `5.x`.
- **Strict ownership boundary**: never overwrite or zero SDK eye or expression channels outside `(ownsEye, ownsFace)` and active external tongue ownership.
- **License cleanliness (`MITNC-1.0` / `LicenseRef-MITNC-1.0`)**: keep all committed code, assets, documentation, and commit messages original, technical, and free of third-party proprietary assets or private environment details.
