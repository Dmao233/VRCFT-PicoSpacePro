"""Audit release ZIPs and read the compressed .NET single-file manifest without executing Windows code."""
from io import BytesIO
from pathlib import Path
import getpass
import hashlib
import json
import re
import socket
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


def cet_compatible(pe):
    """True when the exe asks Windows for hardware shadow stacks, which stops .NET on unpatched Windows 10."""
    nt, = struct.unpack_from("<I", pe, 0x3C)
    sections, = struct.unpack_from("<H", pe, nt + 6)
    optional_size, = struct.unpack_from("<H", pe, nt + 20)
    debug_rva, debug_size = struct.unpack_from("<II", pe, nt + 24 + 112 + 6 * 8)
    for i in range(sections):
        size, start, raw_size, raw = struct.unpack_from("<IIII", pe, nt + 24 + optional_size + i * 40 + 8)
        if start <= debug_rva < start + max(size, raw_size):
            entries = raw + debug_rva - start
            break
    else:
        raise SystemExit("[package] Studio debug directory not found")
    for i in range(debug_size // 28):
        kind, size, _, raw = struct.unpack_from("<IIII", pe, entries + i * 28 + 12)
        if kind == 20 and size >= 4:  # Extended DLL characteristics. Bit 0 is CET compatible.
            return bool(struct.unpack_from("<I", pe, raw)[0] & 1)
    return False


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
    unpacked = {}
    for name, (pos, size, compressed) in entries.items():
        unpacked[name] = zlib.decompress(exe[pos:pos + compressed], -15) if compressed else exe[pos:pos + size]
        check(len(unpacked[name]) == size, "Invalid bundle entry " + name)
    return unpacked, exe[:min(item[0] for item in entries.values())]


# Anything that would tell where or by what a release was built.
home = Path.home()
private = {str(root), str(home), home.as_posix(), "/Users/" + getpass.getuser(), "C:\\Users\\", "/private/var/"}
host = socket.gethostname().split(".")[0]
if len(host) > 4:
    private.add(host)
tools = re.compile(rb"claude-|anthropic|\bopus\b|\bsonnet\b|gpt-\d|gemini|codex", re.I)
address = re.compile(rb"(?<![\d.])(?!127\.|0\.0\.0\.0)(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}(?![\d.])")


def scan_private(name, data):
    for needle in private:
        for encoded in (needle.encode(), needle.encode("utf-16-le")):
            check(encoded not in data, f"Private build information in {name}")


def scan_symbols(name, data):
    """Every CodeView record (RSDS, GUID, age, path) of our assemblies must use the mapped root. Returns the paths."""
    paths = [m[1].decode() for m in re.finditer(rb"RSDS.{20}([^\0]*\.pdb)\0", data, re.S)]
    for path in paths:
        check(path.startswith("/_/"), f"Unmapped symbol path in {name}: {path}")
    return paths


def scan(name, data):
    """Privacy scan of one of our own files. The license names excluded parties, and notices belong to others."""
    scan_private(name, data)
    if name.endswith(("LICENSE", "THIRD-PARTY-NOTICES.txt")):
        return
    check(not tools.search(data), f"Tool identifier in {name}: {tools.search(data)}")
    if not name.endswith((".dll", ".html")):
        found = [m[0] for m in address.finditer(data) if m[0] not in (b"1.0.0.0", b"10.0.0.0", version.encode() + b".0")]
        check(not found, f"Network address in {name}: {found}")


def scan_png(name, data):
    position = 8
    while position < len(data):
        length, = struct.unpack_from(">I", data, position)
        check(data[position + 4:position + 8] in (b"IHDR", b"PLTE", b"tRNS", b"IDAT", b"IEND"), f"Metadata chunk in {name}")
        position += 12 + length


def compare_zip(archive, expected):
    with zipfile.ZipFile(archive) as package:
        check(package.testzip() is None, f"CRC failed for {archive.name}")
        check(len(set(package.namelist())) == len(package.namelist()), "Duplicate ZIP entry")
        for name, payload in expected.items():
            check(package.read(name) == payload, f"Incorrect {name} in {archive.name}")


for source in ["module.json", "src/VRCFT.Pico4Pro/module.json", "tools/PspCalibrationStudio.Web/package.json", "tools/PspCalibrationStudio/PspCalibrationStudio.csproj",
               "tools/PspCalibrationStudio.Core/CalibrationConstants.cs", "README.md", "README_zh.md"]:
    check(version in (root / source).read_text(encoding="utf-8"), "Version mismatch in " + source)
exe = (out / "PspCalibrationStudio-win-x64/PspCalibrationStudio.exe").read_bytes()
check(not cet_compatible(exe), "Studio is marked CET compatible and would not start on older Windows 10")
bundle, native = read_bundle(exe)
image = bundle["PspCalibrationStudio.dll"]
scan_private("PspCalibrationStudio.exe", exe)
for name, data in bundle.items():
    if name in ("PspCalibrationStudio.dll", "PspCalibrationStudio.Core.dll", "PspCalibration.Models.dll"):
        scan(name, data)
        scan_symbols(name, data)
    else:
        scan_private(name, data)  # Framework and WebView2 files, whose own strings are not ours to judge.
# The published copies carry no symbols. The ordinary Release build does, so check the mapping there.
for project, folder in {"PspCalibration.Models": "tools/Shared", "PspCalibrationStudio.Core": "tools/PspCalibrationStudio.Core"}.items():
    for built in (root / folder / "bin/Release").rglob(project + ".dll"):
        scan_private(built.name, built.read_bytes())
        scan_symbols(built.name, built.read_bytes())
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
headsets = {"PicoSpacePro": "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812"}
profile = (root / "src/Shared/Configuration/HeadsetProfile.cs").read_text(encoding="utf-8")
ids = re.findall(r'ModuleId = "([^"]+)"', profile)
check(len(set(ids)) == 2 and ids[0] == headsets["PicoSpacePro"], "Module ids changed or collide")
headsets["Pico4Pro"] = ids[1]
release = "https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/"
for headset, module_id in headsets.items():
    dll = headset + "Module.dll"
    for tfm in ["net10.0", "net7.0"]:
        archive = out / f"VRCFT-{headset}-{tfm}.zip"
        built = (root / f"src/VRCFT.{headset}/bin/Release/{tfm}/{dll}").read_bytes()
        compare_zip(archive, {"LICENSE": license_bytes, dll: built})
        check(archive.read_bytes() in image, f"Missing embedded {headset} {tfm} ZIP")
        with zipfile.ZipFile(archive) as package:
            check(sorted(package.namelist()) == sorted([dll, "LICENSE", "module.json", headset + "Config.example.json"]),
                  f"Unexpected files in {archive.name}")
            # The compressed ZIP inside Studio can hide a local CodeView symbol path.
            check(scan_symbols(dll, built) == [f"/_/obj/Release/{tfm}/{headset}Module.pdb"], f"PathMap missing in {archive.name}")
            check((f".NETCoreApp,Version=v{tfm[3:]}").encode() in built, f"Wrong runtime in {archive.name}")
            icons = {p.name: p.read_bytes() for p in (root / f"src/VRCFT.{headset}/Assets").glob("*.png")}
            check(len(icons) == 1, "Expected one icon per module")
            for name, icon_bytes in icons.items():
                scan_png(name, icon_bytes)
                check(icon_bytes in built, f"Icon missing in {archive.name}")
            meta = json.loads(package.read("module.json"))
            check(meta["Version"] == version and meta["AuthorName"] == "Dmao233", "Module metadata mismatch")
            check(meta["ModuleId"] == module_id and meta["DllFileName"] == dll, "Module identity mismatch")
            check(meta["DownloadUrl"] == release + archive.name, "Cross-headset or cross-runtime URL")
            config = json.loads(package.read(headset + "Config.example.json"))
            check(config["SchemaVersion"] == 2 and config["CalibrationMode"] == "Auto" and not config.get("Channels"),
                  "Expected a neutral schema v2 sample")
            if headset == "PicoSpacePro":
                for name in package.namelist():
                    oneclick[f"payload/{tfm}/{name}"] = package.read(name)
compare_zip(out / "VRCFT-PicoSpacePro-Windows-OneClick.zip", oneclick)
with zipfile.ZipFile(out / "VRCFT-PicoSpacePro-Windows-OneClick.zip") as package:
    check("calibration/psp_face_probe.py" not in package.namelist(), "Developer probe script in the OneClick ZIP")
archives = sorted(out.glob("*.zip"))
check(len(archives) == 6, f"Expected six archives, found {len(archives)}")
files = 0
for archive in archives:
    with zipfile.ZipFile(archive) as package:
        for entry in package.infolist():
            check(not entry.comment and not package.comment, "Archive comment")
            if entry.is_dir() or entry.filename.endswith(".exe"):
                continue  # The executable was unpacked and scanned above.
            scan(entry.filename, package.read(entry))
            files += 1
sums_path = out / "SHA256SUMS.txt"
check(sums_path.is_file(), "Missing SHA256SUMS.txt")
sums_bytes = sums_path.read_bytes()
scan("SHA256SUMS.txt", sums_bytes)
sums_entries = {}
for raw_line in sums_bytes.decode("utf-8").splitlines():
    if not raw_line.strip():
        continue
    parts = raw_line.split("  ", 1)
    check(len(parts) == 2 and re.fullmatch(r"[0-9a-f]{64}", parts[0]), f"Invalid SHA256SUMS line: {raw_line!r}")
    sums_entries[parts[1]] = parts[0]
check(sorted(sums_entries) == [a.name for a in archives], "SHA256SUMS.txt archive list mismatch")
for archive in archives:
    actual_sha = hashlib.sha256(archive.read_bytes()).hexdigest()
    check(sums_entries[archive.name] == actual_sha, f"SHA256SUMS.txt digest mismatch for {archive.name}")
for picture in (root / "docs/images").glob("*.png"):
    scan_png(picture.name, picture.read_bytes())
print(f"[package] Verified {len(archives)} archives, SHA256SUMS.txt, {files} files, {len(bundle)} unpacked EXE entries, {frames} Win32 icon frames, both headsets on both runtimes, "
      "HTML, PNG, XAML and WebView2 loader. No private paths, addresses or metadata.")
