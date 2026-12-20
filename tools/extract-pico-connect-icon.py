#!/usr/bin/env python3
r"""
Optional helper for Windows users who want to replace the bundled MIT silhouette icon
with the local headset artwork from their own PICO Connect TMP / PICO Connect installation.

This script reads the local Electron `app.asar` archive (read-only), extracts the headset PNG,
and copies it to VRCFaceTracking's module override path:
  %APPDATA%\VRCFaceTracking\CustomLibs\6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812\Assets\space-pro-hmd.png

Zero external dependencies are required. If Pillow (`PIL`) is installed, the script can also
optionally center-pad the extracted PNG to a square 256x256 image.
"""

from __future__ import annotations

import argparse
import io
import json
import os
import struct
import sys
from pathlib import Path

MODULE_ID = "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812"

DEFAULT_ASAR_CANDIDATES = [
    Path(r"C:\Program Files\PICO Connect TMP\resources\app.asar"),
    Path(r"C:\Program Files\PICO Connect\resources\app.asar"),
    Path(r"C:\Program Files (x86)\PICO Connect TMP\resources\app.asar"),
    Path(r"C:\Program Files (x86)\PICO Connect\resources\app.asar"),
]

PREFERRED_KEYWORDS = (
    "space",
    "hmd",
    "headset",
    "device",
    "pico",
)


def parse_asar_index(asar_path: Path) -> tuple[dict, int]:
    """Parses Electron ASAR header JSON and returns (files_tree, payload_base_offset)."""
    with asar_path.open("rb") as f:
        header_bytes = f.read(16)
        if len(header_bytes) < 16:
            raise ValueError("Invalid ASAR archive: file too short.")

        # Electron ASAR uses Chromium Pickle framing:
        # [0..4) pickle1 payload size (4)
        # [4..8) header pickle total size
        # [8..12) header pickle payload size
        # [12..16) header JSON string length
        header_size = struct.unpack("<I", header_bytes[4:8])[0]
        json_len = struct.unpack("<I", header_bytes[12:16])[0]
        raw_json = f.read(json_len)
        header_tree = json.loads(raw_json.decode("utf-8"))
        payload_base = 8 + header_size
        return header_tree, payload_base


def iter_asar_files(node: dict, prefix: str = ""):
    files = node.get("files", {})
    for name, entry in files.items():
        rel = f"{prefix}/{name}" if prefix else name
        if "files" in entry:
            yield from iter_asar_files(entry, rel)
        elif "offset" in entry and "size" in entry:
            yield rel, int(entry["offset"]), int(entry["size"])


def score_candidate(rel_path: str, size: int) -> int:
    lower = rel_path.lower()
    if not lower.endswith(".png"):
        return -1
    if size < 4_000 or size > 2_000_000:
        return -1

    score = 0
    for kw in PREFERRED_KEYWORDS:
        if kw in lower:
            score += 20
    if "icon" in lower or "img" in lower or "asset" in lower:
        score += 5
    if "tray" in lower or "cursor" in lower or "bg" in lower:
        score -= 10
    if 10_000 <= size <= 250_000:
        score += 10
    return score


def default_output_path() -> Path:
    appdata = os.environ.get("APPDATA")
    if appdata:
        return Path(appdata) / "VRCFaceTracking" / "CustomLibs" / MODULE_ID / "Assets" / "space-pro-hmd.png"
    return Path.cwd() / "Assets" / "space-pro-hmd.png"


def find_default_asar() -> Path | None:
    for candidate in DEFAULT_ASAR_CANDIDATES:
        if candidate.is_file():
            return candidate
    return None


def maybe_resize_png(png_bytes: bytes, target_size: int) -> bytes:
    if target_size <= 0:
        return png_bytes
    try:
        from PIL import Image
    except ImportError:
        return png_bytes

    with Image.open(io.BytesIO(png_bytes)) as im:
        rgba = im.convert("RGBA")
        rgba.thumbnail((target_size, target_size), Image.Resampling.LANCZOS)
        canvas = Image.new("RGBA", (target_size, target_size), (0, 0, 0, 0))
        ox = (target_size - rgba.width) // 2
        oy = (target_size - rgba.height) // 2
        canvas.paste(rgba, (ox, oy), rgba)
        buf = io.BytesIO()
        canvas.save(buf, format="PNG", optimize=True)
        return buf.getvalue()


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Extract a local PICO Connect headset PNG into the VRCFT-PicoSpacePro Assets override folder."
    )
    parser.add_argument("--asar", type=Path, default=None, help="Path to local PICO Connect app.asar")
    parser.add_argument("--out", type=Path, default=None, help="Destination PNG path")
    parser.add_argument("--match", type=str, default=None, help="Optional substring filter for the PNG path inside app.asar")
    parser.add_argument("--list", action="store_true", help="List candidate PNG entries inside app.asar without writing")
    parser.add_argument("--size", type=int, default=256, help="Optional square resize (requires Pillow; 0 keeps raw PNG)")
    args = parser.parse_args()

    asar_path = args.asar or find_default_asar()
    if asar_path is None or not asar_path.is_file():
        print("Error: Could not find PICO Connect app.asar. Pass --asar <path-to-app.asar>.", file=sys.stderr)
        return 1

    header_tree, payload_base = parse_asar_index(asar_path)
    candidates = []
    for rel, offset, size in iter_asar_files(header_tree):
        if args.match and args.match.lower() not in rel.lower():
            continue
        score = score_candidate(rel, size)
        if score >= 0:
            candidates.append((score, rel, offset, size))

    candidates.sort(key=lambda item: (-item[0], -item[3], item[1]))
    if not candidates:
        print("Error: No matching PNG assets found in app.asar.", file=sys.stderr)
        return 1

    if args.list:
        for score, rel, _, size in candidates[:25]:
            print(f"[score={score:3d}] {size:8d} B  {rel}")
        return 0

    best_score, best_rel, best_offset, best_size = candidates[0]
    with asar_path.open("rb") as f:
        f.seek(payload_base + best_offset)
        raw_png = f.read(best_size)

    if not raw_png.startswith(b"\x89PNG\r\n\x1a\n"):
        print(f"Error: Extracted entry '{best_rel}' is not a valid PNG.", file=sys.stderr)
        return 1

    final_png = maybe_resize_png(raw_png, args.size)
    out_path = args.out or default_output_path()
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_bytes(final_png)

    print(f"Extracted '{best_rel}' (score={best_score}, {len(final_png)} bytes) -> {out_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
