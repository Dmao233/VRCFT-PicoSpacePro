#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
STUDIO_PROJECT_PATH="${REPO_ROOT}/tools/PspCalibrationStudio/PspCalibrationStudio.csproj"
TESTS_PROJECT_PATH="${REPO_ROOT}/tests/VRCFT.PicoSpacePro.Tests/VRCFT.PicoSpacePro.Tests.csproj"
ARTIFACTS_DIR="${REPO_ROOT}/artifacts"
LICENSE_FILE="${REPO_ROOT}/LICENSE"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "${REPO_ROOT}/Directory.Build.props")"
# Both modules follow one naming pattern: VRCFT.<id>, <id>Module.dll, <id>Config.example.json, VRCFT-<id>-<tfm>.zip
HEADSETS=(PicoSpacePro Pico4Pro)
RELEASE_BASE_URL="https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download"

module_json() {
  if [[ "$1" == "PicoSpacePro" ]]; then echo "${REPO_ROOT}/module.json"; else echo "${REPO_ROOT}/src/VRCFT.$1/module.json"; fi
}

# Compile everything from scratch, one project at a time. An incremental build can keep an assembly that was
# compiled with other path or symbol settings, and parallel nodes can write the same output twice.
for id in "${HEADSETS[@]}"; do
  echo "[package] Building VRCFT.${id} (Release, net10.0 + net7.0)..."
  dotnet build "${REPO_ROOT}/src/VRCFT.${id}/VRCFT.${id}.csproj" -c Release --no-incremental -m:1 --nologo
done

echo "[package] Auditing AssemblyReferences of both modules (zero System.Runtime 10.0.0.0 leak in net7.0)..."
dotnet test "${TESTS_PROJECT_PATH}" -c Release -m:1 --filter "FullyQualifiedName~AssemblyReferenceAuditTests|FullyQualifiedName~DualModuleTests" --nologo --verbosity minimal

rm -rf "${ARTIFACTS_DIR}"
mkdir -p "${ARTIFACTS_DIR}"

write_tfm_module_json() {
  local id="$1" tfm="$2" dest_path="$3"
  python3 - "$(module_json "${id}")" "${dest_path}" "${RELEASE_BASE_URL}/VRCFT-${id}-${tfm}.zip" <<'PY'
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

# Fill one folder with the module of one headset and runtime.
stage_module() {
  local id="$1" tfm="$2" stage_dir="$3"
  local dll_path="${REPO_ROOT}/src/VRCFT.${id}/bin/Release/${tfm}/${id}Module.dll"
  if [[ ! -f "${dll_path}" ]]; then
    echo "[package] ERROR: Missing built assembly at ${dll_path}" >&2
    exit 1
  fi
  mkdir -p "${stage_dir}"
  cp "${dll_path}" "${stage_dir}/"
  write_tfm_module_json "${id}" "${tfm}" "${stage_dir}/module.json"
  cp "${REPO_ROOT}/config/${id}Config.example.json" "${stage_dir}/"
  cp "${LICENSE_FILE}" "${stage_dir}/LICENSE"
  verify_staged_tfm "${id}" "${tfm}" "${stage_dir}"
}

verify_staged_tfm() {
  local id="$1" tfm="$2" stage_dir="$3"
  local built_dll="${REPO_ROOT}/src/VRCFT.${id}/bin/Release/${tfm}/${id}Module.dll"
  local staged_dll="${stage_dir}/${id}Module.dll"
  local staged_json="${stage_dir}/module.json"
  local staged_license="${stage_dir}/LICENSE"
  local expected_url="${RELEASE_BASE_URL}/VRCFT-${id}-${tfm}.zip"

  python3 - "${tfm}" "${built_dll}" "${staged_dll}" "${staged_json}" "${staged_license}" "${expected_url}" "${VERSION}" <<'PY'
import hashlib, json, os, sys

tfm, built_dll, staged_dll, staged_json, staged_license, expected_url, version = sys.argv[1:8]

if not os.path.isfile(staged_license) or os.path.getsize(staged_license) == 0:
    raise SystemExit(f"[package] ERROR: Missing or empty LICENSE in {os.path.dirname(staged_license)}")

with open(staged_json, "r", encoding="utf-8") as f:
    meta = json.load(f)

if meta.get("Version") != version:
    raise SystemExit(f"[package] ERROR: Expected module version {version}")
if meta.get("DownloadUrl") != expected_url:
    raise SystemExit(f"[package] ERROR: {tfm} module.json DownloadUrl mismatch: got {meta.get('DownloadUrl')!r}, expected {expected_url!r}")
if meta.get("AuthorName") != "Dmao233":
    raise SystemExit(f"[package] ERROR: Unexpected AuthorName: {meta.get('AuthorName')!r}")
if meta.get("DllFileName") != os.path.basename(staged_dll):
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

package_module() {
  local id="$1" tfm="$2" label="$3"
  local stage_dir="${ARTIFACTS_DIR}/stage-${id}-${tfm}"
  local zip_path="${ARTIFACTS_DIR}/VRCFT-${id}-${tfm}.zip"
  stage_module "${id}" "${tfm}" "${stage_dir}"
  make_zip "${stage_dir}" "${zip_path}"
  rm -rf "${stage_dir}"
  echo "[package] Created ${zip_path} (${label})"
}

package_calibration_studio() {
  local publish_dir="${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64"
  local exe_path="${publish_dir}/PspCalibrationStudio.exe"
  local stage_dir="${ARTIFACTS_DIR}/stage-studio"
  local zip_path="${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64.zip"

  echo "[package] Publishing standalone PspCalibrationStudio.exe (net10.0-windows, win-x64 single-file)..."
  rm -rf "${publish_dir}" "${stage_dir}"
  (cd "${REPO_ROOT}/tools/PspCalibrationStudio.Web" && npm ci --no-audit --no-fund && npm run build)
  dotnet clean "${STUDIO_PROJECT_PATH}" -c Release -r win-x64 -m:1 --nologo --verbosity quiet
  dotnet publish "${STUDIO_PROJECT_PATH}" \
    -m:1 \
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
  Studio v1.5.3 for PICO Space Pro and PICO 4 Pro  ·  Windows x64
================================================================

[简体中文]
1. 运行 PspCalibrationStudio.exe。无需安装 .NET、Node 或 Python。若缺少 Edge WebView2，请按提示安装。
2. 在模块管理中选择你的头显（PICO Space Pro 或 PICO 4 Pro），核对 VRCFT 版本后安装内置模块，或主动检查 GitHub 更新。两款头显的模块共用 UDP 29765，切换时会自动备份另一个，可一键回滚。
3. 默认使用自动通用模式。只有自己戴时，可在镜前调参一键固化当前校准。需要更贴合的个人精校时，连接 PICO Connect 和 SteamVR，关闭 VRCFT 后按十步引导采集并应用。
4. 切到镜前调参再启动 VRCFT。放松并直视前方，如有偏移可在自动通用模式下一键直视居中。
5. 首次启动会显示新手指引，升级后会显示更新公告。社区投稿完全自愿。导出文件存放于 %LOCALAPPDATA%\PspCalibrationStudio\captures。

[English]
1. Run PspCalibrationStudio.exe. No .NET, Node or Python installation is needed. Install Edge WebView2 if prompted.
2. In Modules, pick your headset (PICO Space Pro or PICO 4 Pro), check the VRCFT version, then install the bundled module or ask GitHub for updates. Both modules share UDP 29765, so switching backs up the other one. Roll back restores it.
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

for id in "${HEADSETS[@]}"; do
  package_module "${id}" "net10.0" "VRCFT 6.0 / 5.4.5+"
  package_module "${id}" "net7.0" "VRCFT 5.2.x"
done
package_calibration_studio
python3 "${SCRIPT_DIR}/verify-studio-package.py"

echo "[package] Done:"
ls -lh "${ARTIFACTS_DIR}"/*.zip "${ARTIFACTS_DIR}/PspCalibrationStudio-win-x64/PspCalibrationStudio.exe"
