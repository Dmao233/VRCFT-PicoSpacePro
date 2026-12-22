#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PROJECT_PATH="${REPO_ROOT}/src/VRCFT.PicoSpacePro/VRCFT.PicoSpacePro.csproj"
STUDIO_PROJECT_PATH="${REPO_ROOT}/tools/PspCalibrationStudio/PspCalibrationStudio.csproj"
TESTS_PROJECT_PATH="${REPO_ROOT}/tests/VRCFT.PicoSpacePro.Tests/VRCFT.PicoSpacePro.Tests.csproj"
ARTIFACTS_DIR="${REPO_ROOT}/artifacts"
MODULE_JSON="${REPO_ROOT}/module.json"
LICENSE_FILE="${REPO_ROOT}/LICENSE"
EXAMPLE_CONFIG="${REPO_ROOT}/config/PicoSpaceProConfig.example.json"
INSTALLER_DIR="${REPO_ROOT}/tools/installer"
RELEASE_BASE_URL="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download"

echo "[package] Building VRCFT.PicoSpacePro (Release, net10.0 + net7.0)..."
dotnet build "${PROJECT_PATH}" -c Release --nologo

echo "[package] Auditing net7.0 & net10.0 AssemblyReferences (zero System.Runtime 10.0.0.0 leak in net7.0)..."
dotnet test "${TESTS_PROJECT_PATH}" -c Release --filter "FullyQualifiedName~AssemblyReferenceAuditTests" --nologo --verbosity minimal

rm -rf "${ARTIFACTS_DIR}"
mkdir -p "${ARTIFACTS_DIR}"

write_tfm_module_json() {
  local tfm="$1"
  local dest_path="$2"
  local expected_url="${RELEASE_BASE_URL}/VRCFT-PicoSpacePro-${tfm}.zip"

  python3 - "${MODULE_JSON}" "${dest_path}" "${expected_url}" <<'PY'
import json, sys
src, dest, url = sys.argv[1], sys.argv[2], sys.argv[3]
with open(src, "r", encoding="utf-8") as f:
    data = json.load(f)
data["DownloadUrl"] = url
with open(dest, "w", encoding="utf-8", newline="\n") as f:
    json.dump(data, f, ensure_ascii=False, indent=2)
    f.write("\n")
PY
}

verify_staged_tfm() {
  local tfm="$1"
  local stage_dir="$2"
  local built_dll="${REPO_ROOT}/src/VRCFT.PicoSpacePro/bin/Release/${tfm}/PicoSpaceProModule.dll"
  local staged_dll="${stage_dir}/PicoSpaceProModule.dll"
  local staged_json="${stage_dir}/module.json"
  local staged_license="${stage_dir}/LICENSE"
  local expected_url="${RELEASE_BASE_URL}/VRCFT-PicoSpacePro-${tfm}.zip"

  python3 - "${tfm}" "${built_dll}" "${staged_dll}" "${staged_json}" "${staged_license}" "${expected_url}" <<'PY'
import hashlib, json, os, sys

tfm, built_dll, staged_dll, staged_json, staged_license, expected_url = sys.argv[1:7]

if not os.path.isfile(staged_license) or os.path.getsize(staged_license) == 0:
    raise SystemExit(f"[package] ERROR: Missing or empty LICENSE in {os.path.dirname(staged_license)}")

with open(staged_json, "r", encoding="utf-8") as f:
    meta = json.load(f)

if meta.get("Version") != "1.4.1":
    raise SystemExit("[package] ERROR: Expected module version 1.4.1")
if meta.get("DownloadUrl") != expected_url:
    raise SystemExit(f"[package] ERROR: {tfm} module.json DownloadUrl mismatch: got {meta.get('DownloadUrl')!r}, expected {expected_url!r}")
if meta.get("AuthorName") != "Dmao233":
    raise SystemExit(f"[package] ERROR: Unexpected AuthorName: {meta.get('AuthorName')!r}")
if meta.get("DllFileName") != "PicoSpaceProModule.dll":
    raise SystemExit(f"[package] ERROR: Unexpected DllFileName: {meta.get('DllFileName')!r}")

with open(built_dll, "rb") as f:
    built_bytes = f.read()
with open(staged_dll, "rb") as f:
    staged_bytes = f.read()

if hashlib.sha256(built_bytes).digest() != hashlib.sha256(staged_bytes).digest():
    raise SystemExit(f"[package] ERROR: Staged {tfm} DLL does not match audited build output!")

expected_tfm_marker = b".NETCoreApp,Version=v7.0" if tfm == "net7.0" else b".NETCoreApp,Version=v10.0"
forbidden_tfm_marker = b".NETCoreApp,Version=v10.0" if tfm == "net7.0" else b".NETCoreApp,Version=v7.0"
if expected_tfm_marker not in staged_bytes or forbidden_tfm_marker in staged_bytes:
    raise SystemExit(f"[package] ERROR: Staged {tfm} DLL failed TargetFramework marker verification!")
PY
}

make_zip() {
  local src_dir="$1"
  local zip_path="$2"
  (
    cd "${src_dir}"
    if command -v zip >/dev/null 2>&1; then
      zip -q -r "${zip_path}" .
    else
      python3 - "${zip_path}" <<'PY'
import os, sys, zipfile
zip_path = sys.argv[1]
with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in os.walk("."):
        for f in sorted(files):
            full = os.path.join(root, f)
            rel = os.path.relpath(full, ".")
            zf.write(full, rel)
PY
    fi
  )
}

package_tfm() {
  local tfm="$1"
  local label="$2"
  local bin_dir="${REPO_ROOT}/src/VRCFT.PicoSpacePro/bin/Release/${tfm}"
  local dll_path="${bin_dir}/PicoSpaceProModule.dll"
  local stage_dir="${ARTIFACTS_DIR}/stage-${tfm}"
  local zip_path="${ARTIFACTS_DIR}/VRCFT-PicoSpacePro-${tfm}.zip"

  if [[ ! -f "${dll_path}" ]]; then
    echo "[package] ERROR: Missing built assembly at ${dll_path}" >&2
    exit 1
  fi

  rm -rf "${stage_dir}"
  mkdir -p "${stage_dir}"
  cp "${dll_path}" "${stage_dir}/PicoSpaceProModule.dll"
  write_tfm_module_json "${tfm}" "${stage_dir}/module.json"
  cp "${EXAMPLE_CONFIG}" "${stage_dir}/PicoSpaceProConfig.example.json"
  cp "${LICENSE_FILE}" "${stage_dir}/LICENSE"

  verify_staged_tfm "${tfm}" "${stage_dir}"

  make_zip "${stage_dir}" "${zip_path}"
  rm -rf "${stage_dir}"
  echo "[package] Created ${zip_path} (${label})"
}

package_oneclick() {
  local stage_dir="${ARTIFACTS_DIR}/stage-oneclick"
  local zip_path="${ARTIFACTS_DIR}/VRCFT-PicoSpacePro-Windows-OneClick.zip"

  rm -rf "${stage_dir}"
  mkdir -p "${stage_dir}/payload/net10.0" "${stage_dir}/payload/net7.0" "${stage_dir}/calibration"

  cp "${INSTALLER_DIR}/Install_OneClick.bat" "${stage_dir}/"
  cp "${INSTALLER_DIR}/Uninstall_Rollback.bat" "${stage_dir}/"
  cp "${INSTALLER_DIR}/install.ps1" "${stage_dir}/"
  cp "${INSTALLER_DIR}/uninstall.ps1" "${stage_dir}/"
  cp "${EXAMPLE_CONFIG}" "${stage_dir}/PicoSpaceProConfig.example.json"
  cp "${LICENSE_FILE}" "${stage_dir}/LICENSE"
  cp "${INSTALLER_DIR}/Sample_For_Calibration.bat" "${stage_dir}/calibration/"
  cp "${REPO_ROOT}/tools/calibration/Sample_For_Calibration.ps1" "${stage_dir}/calibration/"
  cp "${REPO_ROOT}/tools/psp_face_probe.py" "${stage_dir}/calibration/"

  for tfm in net10.0 net7.0; do
    local dll_path="${REPO_ROOT}/src/VRCFT.PicoSpacePro/bin/Release/${tfm}/PicoSpaceProModule.dll"
    if [[ ! -f "${dll_path}" ]]; then
      echo "[package] ERROR: Missing built assembly at ${dll_path}" >&2
      exit 1
    fi
    cp "${dll_path}" "${stage_dir}/payload/${tfm}/PicoSpaceProModule.dll"
    write_tfm_module_json "${tfm}" "${stage_dir}/payload/${tfm}/module.json"
    cp "${EXAMPLE_CONFIG}" "${stage_dir}/payload/${tfm}/PicoSpaceProConfig.example.json"
    cp "${LICENSE_FILE}" "${stage_dir}/payload/${tfm}/LICENSE"

    verify_staged_tfm "${tfm}" "${stage_dir}/payload/${tfm}"
  done

  cat > "${stage_dir}/QUICKSTART.txt" <<'EOF'
================================================================
  VRCFT-PicoSpacePro v1.4.1 - Windows One-Click Quickstart
  PICO Space Pro 眼动与面捕模块 · Windows 一键安装快速指南
================================================================

[简体中文]
1. 请先将整个压缩包完整解压到一个普通文件夹（不要在压缩软件内直接双击运行）。
2. 双击运行 Install_OneClick.bat：
   - 自动检测并提示关闭正在运行的 VRCFaceTracking（关闭前记录其安装路径以精准识别版本）；
   - 自动识别 VRCFT 6.0 / 5.4.5+ (net10.0) 或 VRCFT 5.2.x (net7.0)（支持自定义安装路径与日志版本识别）；
   - 安全备份旧版 PICO 模块（Pico4SAFT / UnifiedPicoModule，绝不删除，且不影响 VirtualDesktop）；
   - 自动写入默认实时热重载配置，并检查 PICO Connect 面捕协议 (mode=1, protocol=2)。
3. 连接 PICO Space Pro -> 启动 SteamVR -> 打开 VRCFaceTracking，确认 PICO Space Pro 卡片亮绿灯。
4. 若 VRCFT 5.2.x 提示 "No Modules Loaded" 或日志出现 "System.Runtime, Version=10.0.0.0"，说明误装了 net10.0 版本，请重新运行 Install_OneClick.bat 并选择 [2] VRCFT 5.2.x (net7.0)。
5. 如需卸载并恢复旧 PICO 模块，双击 Uninstall_Rollback.bat 即可。
6. 实时调参配置文件：%APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json（保存即热重载）。
7. 可选社区校准数据贡献（零 Python 图形化采样器）：双击 calibration\Sample_For_Calibration.bat 打开可视化界面，按 10 步引导录制约 1 分钟表情，完成后自动打包为 captures\psp_calibration_<时间>.zip（仅含纯数值权重，无图像/音频/IP），可直接发送至 gucenfang@icloud.com。

[English]
1. Extract this entire ZIP to a regular folder first (do not run directly inside a ZIP viewer).
2. Double-click Install_OneClick.bat:
   - Detects running VRCFaceTracking processes (recording executable path before stopping them cleanly);
   - Auto-detects VRCFT 6.0 / 5.4.5+ (net10.0) vs VRCFT 5.2.x (net7.0), including custom install paths and VRCFT log version detection;
   - Safely moves conflicting legacy PICO modules (Pico4SAFT / UnifiedPicoModule) to Backup (never deletes, never touches VirtualDesktop);
   - Installs the module (with built-in PICO Space Pro headset icon), seeds live JSON config, and ensures PICO Connect settings (faceTrackingMode=1, faceTrackingTransferProtocol=2).
3. Connect PICO Space Pro via PICO Connect -> Launch SteamVR -> Open VRCFaceTracking and verify Eye & Face are active.
4. If VRCFT 5.2.x shows "No Modules Loaded" or logs "System.Runtime, Version=10.0.0.0", the net10.0 bundle was installed by mistake — re-run Install_OneClick.bat and pick [2] VRCFT 5.2.x (net7.0).
5. To uninstall and optionally restore your previous PICO module, double-click Uninstall_Rollback.bat.
6. Live hot-reload config: %APPDATA%\VRCFaceTracking\PicoSpaceProConfig.json (no restart required).
7. Optional calibration contribution (Zero-Python GUI Collector): double-click calibration\Sample_For_Calibration.bat for the visual live-preview + 10-stage guided recorder; it auto-packs captures\psp_calibration_<timestamp>.zip (numeric weights only, no images/audio/IP) ready to email to gucenfang@icloud.com.

License: MIT + NO CLAUDE License (MITNC-1.0, SPDX: LicenseRef-MITNC-1.0) — see LICENSE.
EOF

  make_zip "${stage_dir}" "${zip_path}"
  rm -rf "${stage_dir}"
  echo "[package] Created ${zip_path} (Windows One-Click Bundle)"
}

package_calibration_studio() {
  local publish_dir="${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64"
  local exe_path="${publish_dir}/PspCalibrationStudio.exe"
  local stage_dir="${ARTIFACTS_DIR}/stage-studio"
  local zip_path="${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64.zip"

  echo "[package] Publishing standalone PspCalibrationStudio.exe (net10.0-windows, win-x64 single-file)..."
  rm -rf "${publish_dir}" "${stage_dir}"
  (cd "${REPO_ROOT}/tools/PspCalibrationStudio.Web" && npm ci --no-audit --no-fund && npm run build)
  dotnet publish "${STUDIO_PROJECT_PATH}" \
    -c Release \
    -r win-x64 \
    --self-contained true \
    -p:SkipWebBuild=true \
    -p:ModuleBundles="${ARTIFACTS_DIR}" \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -o "${publish_dir}" \
    --nologo

  if [[ ! -f "${exe_path}" ]]; then
    echo "[package] ERROR: Missing published executable at ${exe_path}" >&2
    exit 1
  fi

  python3 - "${exe_path}" <<'PY'
import os, struct, sys

exe_path = sys.argv[1]
size = os.path.getsize(exe_path)
if size < 10_000_000:
    raise SystemExit(f"[package] ERROR: Unexpectedly small single-file exe ({size} bytes): {exe_path}")

with open(exe_path, "rb") as f:
    header = f.read(64)
    if header[:2] != b"MZ":
        raise SystemExit(f"[package] ERROR: Invalid DOS MZ header in {exe_path}")
    pe_offset = struct.unpack_from("<I", header, 0x3C)[0]
    f.seek(pe_offset)
    pe_sig = f.read(4)
    if pe_sig != b"PE\x00\x00":
        raise SystemExit(f"[package] ERROR: Invalid PE signature in {exe_path}")
    machine, = struct.unpack("<H", f.read(2))
    if machine != 0x8664:
        raise SystemExit(f"[package] ERROR: Expected x86-64 PE32+ (0x8664), got {hex(machine)}")
    f.seek(pe_offset + 24)
    opt_magic, = struct.unpack("<H", f.read(2))
    if opt_magic != 0x20B:
        raise SystemExit(f"[package] ERROR: Expected PE32+ optional header (0x20B), got {hex(opt_magic)}")

print(f"[package] Verified valid Windows PE32+ x64 executable: {exe_path} ({size / (1024 * 1024):.1f} MB)")
PY

  mkdir -p "${stage_dir}"
  cp "${exe_path}" "${stage_dir}/PspCalibrationStudio.exe"
  cp "${LICENSE_FILE}" "${stage_dir}/LICENSE"

  cat > "${stage_dir}/README_Calibrator.txt" <<'EOF'
================================================================
  PICO Space Pro Studio v1.4.1  ·  Windows x64
================================================================

[简体中文]
1. 运行 PspCalibrationStudio.exe。无需安装 .NET、Node 或 Python。若缺少 Edge WebView2，请按提示安装。
2. 在模块管理中选择正确的 VRCFT 数据目录，核对版本后安装内置模块，或主动检查 GitHub 更新。
3. 默认使用自动通用模式。只有自己戴时，可在镜前调参一键固化当前校准。需要更贴合的个人精校时，连接 PICO Connect 和 SteamVR，关闭 VRCFT 后按十步引导采集并应用。
4. 切到镜前调参再启动 VRCFT。放松并直视前方，如有偏移可在自动通用模式下一键直视居中。
5. 首次启动会显示新手指引，升级后会显示更新公告。社区投稿完全自愿。导出文件存放于 %LOCALAPPDATA%\PspCalibrationStudio\captures。

[English]
1. Run PspCalibrationStudio.exe. No .NET, Node or Python installation is needed. Install Edge WebView2 if prompted.
2. Check the VRCFT data location and version before installing a bundled module or requesting GitHub updates.
3. Auto works without a capture. For a single wearer, select Save and lock in Tuning once it looks right. For a guided Personal fit, connect PICO Connect and SteamVR, stop VRCFT, follow ten prompts and apply the fit.
4. Open Tuning before starting VRCFT. Relax and look ahead. Select Recenter now in Auto to correct a shifted fit.
5. A quick guide opens on first launch and release notes open after an upgrade. Optional anonymous ZIP exports go to %LOCALAPPDATA%\PspCalibrationStudio\captures.

Community calibration / 社区校准投稿  gucenfang@icloud.com
License: MIT + NO CLAUDE License (MITNC-1.0, SPDX: LicenseRef-MITNC-1.0) — see LICENSE.
EOF

  for dep in react react-dom scheduler lucide-react framer-motion motion-dom motion-utils; do
    echo "${dep}" >> "${stage_dir}/THIRD-PARTY-NOTICES.txt"
    cat "${REPO_ROOT}/tools/PspCalibrationStudio.Web/node_modules/${dep}"/LICENSE* >> "${stage_dir}/THIRD-PARTY-NOTICES.txt"
    echo >> "${stage_dir}/THIRD-PARTY-NOTICES.txt"
  done
  make_zip "${stage_dir}" "${zip_path}"
  rm -rf "${stage_dir}"
  echo "[package] Created ${zip_path} (Standalone Windows Desktop App)"
}

package_tfm "net10.0" "VRCFT 6.0 / 5.4.5+"
package_tfm "net7.0" "VRCFT 5.2.x"
package_oneclick
package_calibration_studio
python3 "${SCRIPT_DIR}/verify-studio-package.py"

echo "[package] Done:"
ls -lh "${ARTIFACTS_DIR}"/*.zip "${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64/PspCalibrationStudio.exe"
