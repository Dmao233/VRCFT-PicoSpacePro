"""Audit release ZIPs and read the compressed .NET single-file manifest without executing Windows code."""
from io import BytesIO
from pathlib import Path
import json
import re
import struct
import zipfile
import zlib

root = Path(__file__).resolve().parents[1]
studio = root / "tools/PspCalibrationStudio"
out = root / "artifacts"
# One release version. The build props are the reference for every other copy.
version = re.search(r"<Version>([^<]+)", (root / "Directory.Build.props").read_text(encoding="utf-8"))[1]


def check(condition, message):
    if not condition:
        raise SystemExit("[package] " + message)


def read_bundle(exe):
    # .NET bundle header marker. The preceding pointer and manifest integers are little-endian.
    marker = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
    offset = exe.index(marker)
    start, = struct.unpack_from("<Q", exe, offset - 8)
    manifest = BytesIO(exe[start:])

    def read(fmt):
        schema = struct.Struct("<" + fmt)
        return schema.unpack(manifest.read(schema.size))

    def string():
        size = 0
        for shift in range(0, 35, 7):
            byte, = read("B")
            size |= (byte & 127) << shift
            if byte < 128:
                return manifest.read(size).decode()
        raise ValueError("Invalid manifest string")

    major, minor, count = read("III")
    check((major, minor) == (6, 0), "Unsupported bundle manifest")
    string()
    read("QQQQQ")  # deps, runtimeconfig and flags
    entries = {}
    for _ in range(count):
        pos, size, compressed, kind = read("QQQB")
        name = string()
        entries[name] = (pos, size, compressed)
    for name in ["WebView2Loader.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll",
                 "PspCalibrationStudio.Core.dll", "PspCalibration.Models.dll"]:
        check(name in entries, "Missing " + name)
    check(not any("VRCFaceTracking." in name for name in entries), "Host binaries in Studio")
    pos, size, compressed = entries["PspCalibrationStudio.dll"]
    image = zlib.decompress(exe[pos:pos + compressed], -15) if compressed else exe[pos:pos + size]
    check(len(image) == size, "Invalid Studio assembly")
    return image, exe[:min(item[0] for item in entries.values())]


def compare_zip(archive, expected):
    with zipfile.ZipFile(archive) as package:
        check(package.testzip() is None, f"CRC failed for {archive.name}")
        check(len(set(package.namelist())) == len(package.namelist()), "Duplicate ZIP entry")
        for name, payload in expected.items():
            check(package.read(name) == payload, f"Incorrect {name} in {archive.name}")


for source in ["module.json", "tools/PspCalibrationStudio.Web/package.json", "tools/PspCalibrationStudio/PspCalibrationStudio.csproj",
               "tools/PspCalibrationStudio.Core/CalibrationConstants.cs", "README.md", "README_zh.md"]:
    check(version in (root / source).read_text(encoding="utf-8"), "Version mismatch in " + source)
exe = (out / "PspCalibrationStudio-win-x64/PspCalibrationStudio.exe").read_bytes()
image, native = read_bundle(exe)
icon = (studio / "Assets/app_icon.ico").read_bytes()
frames, = struct.unpack_from("<H", icon, 4)
check(frames == 7, "Expected seven icon frames")
for i in range(frames):
    size, start = struct.unpack_from("<II", icon, 14 + i * 16)
    check(icon[start:start + size] in native, "Missing native Win32 icon frame")
for resource in ["Assets/app_icon_512.png", "Assets/app_icon.ico", "wwwroot/index.html", "UI/MainWindow.xaml"]:
    check((studio / resource).read_bytes() in image, "Embedded resource differs from " + resource)
license_bytes = (root / "LICENSE").read_bytes()
compare_zip(out / "PspCalibrationStudio-win-x64.zip", {"PspCalibrationStudio.exe": exe, "LICENSE": license_bytes})
oneclick = {"LICENSE": license_bytes}
for name in ["install.ps1", "uninstall.ps1", "Sample_For_Calibration.bat", "Sample_For_Calibration.ps1"]:
    source = "calibration" if name == "Sample_For_Calibration.ps1" else "installer"
    payload = (root / "tools" / source / name).read_bytes()
    check(f"v{version}".encode() in payload, "Version mismatch in " + name)
    oneclick[("calibration/" if name.startswith("Sample_") else "") + name] = payload
for tfm in ["net10.0", "net7.0"]:
    archive = out / f"VRCFT-PicoSpacePro-{tfm}.zip"
    compare_zip(archive, {"LICENSE": license_bytes, "PicoSpaceProModule.dll":
                         (root / f"src/VRCFT.PicoSpacePro/bin/Release/{tfm}/PicoSpaceProModule.dll").read_bytes()})
    check(archive.read_bytes() in image, f"Missing embedded {tfm} ZIP")
    with zipfile.ZipFile(archive) as package:
        # The compressed ZIP inside Studio can hide a local CodeView symbol path.
        module = package.read("PicoSpaceProModule.dll")
        check(str(root).encode() not in module and root.as_posix().encode() not in module,
              f"Local build path embedded in {tfm} module")
        meta = json.loads(package.read("module.json"))
        check(meta["Version"] == version and meta["AuthorName"] == "Dmao233", "Module metadata mismatch")
        check(meta["DownloadUrl"].endswith("/" + archive.name), "Cross-runtime URL")
        config = json.loads(package.read("PicoSpaceProConfig.example.json"))
        check(config["SchemaVersion"] == 2 and config["CalibrationMode"] == "Auto" and not config.get("Channels"),
              "Expected a neutral schema v2 sample")
        for name in package.namelist():
            oneclick[f"payload/{tfm}/{name}"] = package.read(name)
compare_zip(out / "VRCFT-PicoSpacePro-Windows-OneClick.zip", oneclick)
print(f"[package] Verified 4 archives, {frames} Win32 icon frames, both module ZIPs, HTML, PNG, XAML and WebView2 loader.")
