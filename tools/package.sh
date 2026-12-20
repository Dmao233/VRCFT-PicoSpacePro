#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PROJECT_PATH="${REPO_ROOT}/src/VRCFT.PicoSpacePro/VRCFT.PicoSpacePro.csproj"
ARTIFACTS_DIR="${REPO_ROOT}/artifacts"
MODULE_JSON="${REPO_ROOT}/module.json"
EXAMPLE_CONFIG="${REPO_ROOT}/config/PicoSpaceProConfig.example.json"

echo "[package] Building VRCFT.PicoSpacePro (Release, net10.0 + net7.0)..."
dotnet build "${PROJECT_PATH}" -c Release --nologo

rm -rf "${ARTIFACTS_DIR}"
mkdir -p "${ARTIFACTS_DIR}"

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
  cp "${MODULE_JSON}" "${stage_dir}/module.json"
  cp "${EXAMPLE_CONFIG}" "${stage_dir}/PicoSpaceProConfig.example.json"

  (
    cd "${stage_dir}"
    if command -v zip >/dev/null 2>&1; then
      zip -q -r "${zip_path}" PicoSpaceProModule.dll module.json PicoSpaceProConfig.example.json
    else
      python3 -c "import zipfile, sys; z = zipfile.ZipFile(sys.argv[1], 'w', zipfile.ZIP_DEFLATED); [z.write(f) for f in sys.argv[2:]]; z.close()" \
        "${zip_path}" PicoSpaceProModule.dll module.json PicoSpaceProConfig.example.json
    fi
  )

  rm -rf "${stage_dir}"
  echo "[package] Created ${zip_path} (${label})"
}

package_tfm "net10.0" "VRCFT 6.0 / 5.4.5+"
package_tfm "net7.0" "VRCFT 5.2.x"

echo "[package] Done:"
ls -lh "${ARTIFACTS_DIR}"/*.zip
