using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record HostInfo(string? Version, string? Tfm, bool Ambiguous, string Source);
public sealed record DataLocation(string Root, bool Msix);

public sealed class VrcftHostDetector
{
    private const string App = "VRCFaceTracking";
    private const string Family = "96ba052f-0948-44d8-86c4-a0212e4ae047_";
    private static readonly Regex LibraryPath = new(@"""path""\s+""([^""]+)""");
    private static readonly string[] Processes = [App, App + ".ModuleProcess"];
    private readonly HashSet<string> _runningRoots = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<DataLocation> DataLocations(string roaming, string local)
    {
        string root = Path.Combine(roaming, App);
        var results = new List<DataLocation> { new(root, false) };
        foreach (var package in Subdirs(Path.Combine(local, "Packages"), Family + "*"))
        {
            string path = Path.Combine(package, "LocalCache", "Roaming", App);
            if (SafeDirectoryExists(path)) results.Add(new(path, true));
        }
        return results;
    }

    /// <summary>
    /// Chooses the most likely active VRCFT data location when both standard (%APPDATA%) and MSIX folders exist:
    /// 1) Matches a running VRCFaceTracking process (WindowsApps/MSIX vs standalone/Steam);
    /// 2) Otherwise picks the folder with the most recent VRCFT log, CustomLibs, or host file activity;
    /// 3) Falls back to index 0 (%APPDATA%) when neither has host activity.
    /// </summary>
    public static int SelectPreferredDataLocationIndex(
        IReadOnlyList<DataLocation> locations,
        IEnumerable<string>? runningProcessPaths = null)
    {
        if (locations.Count <= 1) return 0;

        var processPaths = (runningProcessPaths ?? GetRunningProcessPaths())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToArray();
        if (processPaths.Length > 0)
        {
            bool hasMsixProc = processPaths.Any(IsMsixProcessPath);
            bool hasStandardProc = processPaths.Any(p => !IsMsixProcessPath(p));
            if (hasMsixProc != hasStandardProc)
            {
                for (int i = 0; i < locations.Count; i++)
                    if (locations[i].Msix == hasMsixProc) return i;
            }
        }

        int bestIndex = -1;
        DateTime bestTime = DateTime.MinValue;
        for (int i = 0; i < locations.Count; i++)
        {
            if (LatestHostActivityUtc(locations[i].Root) is { } stamp && stamp > bestTime)
            {
                bestTime = stamp;
                bestIndex = i;
            }
        }
        return bestIndex >= 0 ? bestIndex : 0;
    }

    internal static bool IsMsixProcessPath(string path) =>
        path.Contains(Family, StringComparison.OrdinalIgnoreCase)
        || path.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase);

    private static string[] GetRunningProcessPaths()
    {
        var paths = new List<string>();
        try
        {
            foreach (var process in Process.GetProcessesByName(App))
            {
                using (process)
                {
                    try
                    {
                        if (process.MainModule?.FileName is { Length: > 0 } file) paths.Add(file);
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return [.. paths];
    }

    /// <summary>Returns the newest UTC write time of actual VRCFT files (excluding Studio's own state file).</summary>
    public static DateTime? LatestHostActivityUtc(string root)
    {
        if (!SafeDirectoryExists(root)) return null;
        DateTime? latest = null;
        void Consider(DateTime stamp)
        {
            if (latest == null || stamp > latest.Value) latest = stamp;
        }
        void ScanFiles(string dir, string? excludeFileName = null)
        {
            foreach (string file in SafeFiles(dir))
            {
                if (excludeFileName != null && string.Equals(Path.GetFileName(file), excludeFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (SafeLastWriteUtc(file) is { } ts) Consider(ts);
            }
        }

        ScanFiles(Path.Combine(root, "Logs"));
        string libs = Path.Combine(root, "CustomLibs");
        if (SafeDirectoryExists(libs))
        {
            ScanFiles(libs);
            foreach (string sub in Subdirs(libs, "*"))
            {
                if (SafeLastWriteUtc(sub) is { } dirTs) Consider(dirTs);
                ScanFiles(sub);
            }
        }
        ScanFiles(root, excludeFileName: StudioStateService.FileName);
        return latest;
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return Directory.Exists(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { return false; }
    }

    private static DateTime? SafeLastWriteUtc(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { return null; }
    }

    private static string[] SafeFiles(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { return []; }
    }

    private static string[] Subdirs(string root, string pattern)
    {
        try { return Directory.Exists(root) ? Directory.GetDirectories(root, pattern) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { return []; }
    }

    public static string? Infer(Version v) => v switch
    {
        { Major: 5, Minor: 2 or 3 } => "net7.0",
        { Major: 5, Minor: 4, Build: >= 5 } or { Major: 5, Minor: > 4 } or { Major: >= 6 } => "net10.0",
        _ => null
    };

    public static HostInfo Detect(IEnumerable<string> roots, string dataRoot)
    {
        var matches = new List<HostInfo>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string path = Path.Combine(root, App + ".runtimeconfig.json");
            string exe = Path.Combine(root, App + ".exe");
            string? tfm = null;
            string? version = null;
            try
            {
                if (File.Exists(path))
                {
                    var opts = AtomicJson.Read(path)["runtimeOptions"];
                    string? runtime = opts?["tfm"]?.ToString() ?? opts?["framework"]?["version"]?.ToString()
                        ?? (opts?["includedFrameworks"] as JsonArray)?.FirstOrDefault()?["version"]?.ToString()
                        ?? (opts?["frameworks"] as JsonArray)?.FirstOrDefault()?["version"]?.ToString();
                    tfm = runtime?.Split('.')[0] switch
                    {
                        "net7" or "7" => "net7.0",
                        "net8" or "8" or "net9" or "9" or "net10" or "10" => "net10.0",
                        _ => null
                    };
                }
                if (File.Exists(exe))
                {
                    var raw = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
                    if (Version.TryParse(raw.Split('+', '-')[0], out var v) && Infer(v) is { } known)
                    {
                        if (tfm != null && known != tfm) return new(null, null, true, "conflict");
                        version = v.ToString();
                        tfm = known;
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* Ignore unreadable candidates. */ }
            if (tfm != null) matches.Add(new(version, tfm, false, "runtime"));
        }
        if (matches.Select(m => m.Tfm).Distinct().Count() > 1) return new(null, null, true, "conflict");
        var best = matches.FirstOrDefault();
        var logged = FromLogs(dataRoot);
        if (best is null) return logged ?? new(null, null, false, "unknown");
        if (logged is not null && logged.Tfm != best.Tfm) return new(null, null, true, "conflict");
        return best with { Version = best.Version ?? logged?.Version };
    }

    private static HostInfo? FromLogs(string root)
    {
        try
        {
            foreach (var log in new DirectoryInfo(Path.Combine(root, "Logs")).GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
            {
                try
                {
                    using var stream = log.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    for (int n = 0; n < 120 && reader.ReadLine() is { } line; n++)
                    {
                        var match = Regex.Match(line, @"VRCFT Version\s+(\d+\.\d+(?:\.\d+){0,2})", RegexOptions.IgnoreCase);
                        if (Version.TryParse(match.Groups[1].Value, out var v)) return new(v.ToString(), Infer(v), false, "log");
                    }
                }
                catch (IOException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { }
        return null;
    }

    public static IEnumerable<string> SteamRoots(IEnumerable<string> steam)
    {
        foreach (string path in steam.Where(Directory.Exists))
        {
            yield return path;
            string text;
            try { text = File.ReadAllText(Path.Combine(path, "steamapps", "libraryfolders.vdf")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (Match match in LibraryPath.Matches(text))
                yield return match.Groups[1].Value.Replace(@"\\", @"\");
        }
    }

    public static IEnumerable<string> SteamCandidates(IEnumerable<string> steam)
    {
        foreach (string lib in SteamRoots(steam))
        {
            yield return Path.Combine(lib, "steamapps", "common", App);
            JsonArray? paths;
            try { paths = AtomicJson.Read(Path.Combine(lib, "config", "appconfig.json"))["manifest_paths"] as JsonArray; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { continue; }
            if (paths is null) continue;
            foreach (var item in paths)
                if (item?.ToString() is string manifest && manifest.Contains(App, StringComparison.OrdinalIgnoreCase)
                    && Path.GetDirectoryName(manifest) is { } dir) yield return dir;
        }
    }

    public HostInfo Discover(DataLocation location)
    {
        var roots = new List<string>();
        foreach (var process in Process.GetProcessesByName(App))
        {
            using (process)
                try
                {
                    if (Path.GetDirectoryName(process.MainModule?.FileName) is { } dir) _runningRoots.Add(dir);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        roots.AddRange(_runningRoots.Where(root => root.Contains(Family, StringComparison.OrdinalIgnoreCase) == location.Msix));
        if (OperatingSystem.IsWindows()) WindowsRoots(roots, location.Msix);
        return Detect(roots, location.Root);
    }

    [SupportedOSPlatform("windows")]
    private static void WindowsRoots(List<string> roots, bool msix)
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string program = Folder(Environment.SpecialFolder.ProgramFiles);
        if (msix)
        {
            roots.AddRange(Subdirs(Path.Combine(program, "WindowsApps"), Family + "*"));
            return;
        }
        var steam = new List<string>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            string root = drive.RootDirectory.FullName;
            foreach (string sub in new[] { App, "VRCFT", @"Apps\VRCFaceTracking", @"Tools\VRCFaceTracking" })
                roots.Add(Path.Combine(root, sub));
            steam.Add(Path.Combine(root, "SteamLibrary"));
        }
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steamPath)
            steam.Add(steamPath);
        foreach (string pf in new[] { program, Folder(Environment.SpecialFolder.ProgramFilesX86) })
        {
            steam.Add(Path.Combine(pf, "Steam"));
            roots.Add(Path.Combine(pf, App));
        }
        roots.AddRange(SteamCandidates(steam));
        string local = Folder(Environment.SpecialFolder.LocalApplicationData);
        roots.Add(Path.Combine(local, App));
        roots.Add(Path.Combine(local, "Programs", App));
        roots.Add(Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads", App));
        roots.Add(Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), App));
        try
        {
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (var place in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
                                          Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                string folder = Folder(place);
                if (!Directory.Exists(folder)) continue;
                foreach (var link in Directory.EnumerateFiles(folder, "*VRCFaceTracking*.lnk", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    string target = shell.CreateShortcut(link).TargetPath;
                    if (Path.GetDirectoryName(target) is { } dir) roots.Add(dir);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* WSH can be disabled. */ }
    }

    public static bool IsRunning()
    {
        bool running = false;
        foreach (var p in Processes.SelectMany(Process.GetProcessesByName))
            using (p) running = true;
        return running;
    }

    public static async Task StopAsync()
    {
        var processes = Processes.SelectMany(Process.GetProcessesByName).ToArray();
        try
        {
            foreach (var p in processes) if (!p.HasExited) p.CloseMainWindow();
            await Task.Delay(700).ConfigureAwait(false);
            foreach (var p in processes) if (!p.HasExited) p.Kill();
            await Task.Delay(250).ConfigureAwait(false);
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }
}
