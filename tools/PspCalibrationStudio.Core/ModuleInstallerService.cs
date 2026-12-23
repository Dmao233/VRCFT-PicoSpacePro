using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

/// <param name="Running">This PICO Connect client is running now.</param>
/// <param name="NeedsRestart">The file is right, but the running client started before Studio repaired it.</param>
/// <param name="Reverted">
/// Whether a repair made by this Studio was undone: true once the settings are wrong again, false once a restarted
/// client has kept them, null while that is not known.
/// </param>
public sealed record ConnectStatus(bool Tmp, int? Mode, int? Protocol, bool Invalid = false,
    bool Running = false, bool NeedsRestart = false, bool? Reverted = null)
{
    /// <summary>The settings file is right. A running client may still use what it read before.</summary>
    public bool Configured => Mode == 1 && Protocol == 2;
    public bool Ready => Configured && !NeedsRestart;
}

public sealed record InstalledModule(string Version, string Tfm);

/// <summary>
/// Installs the module of one headset. Every other PICO module, including the one for the other headset, is moved
/// to a backup in the same transaction, because all of them listen on UDP 29765.
/// </summary>
public sealed class ModuleInstallerService(string dataRoot, HeadsetProfile? headset = null)
{
    private readonly HeadsetProfile _headset = headset ?? HeadsetProfile.PicoSpacePro;
    private const string Marker = "installed";
    private const string Metadata = "module.json";
    private static readonly string[] LegacyIds = ["4d885bd8-e97f-4e0d-be40-55c8503e0620", "8322e16d-c38b-42f0-8d35-68f27227b442"];
    private static readonly string[] LegacyDlls = ["Pico4SAFTExtTrackingModule.dll", "UnifiedPicoModule.dll"];
    private readonly string _libs = Path.Combine(dataRoot, "CustomLibs");
    private readonly string _backup = Path.Combine(dataRoot, "Backup");
    private string Folder(HeadsetProfile profile) => Path.Combine(_libs, profile.ModuleId);
    private string Target => Folder(_headset);
    private string? Latest => Directory.Exists(_backup) ? Directory.EnumerateDirectories(_backup, "Studio_*")
        .Where(d => File.Exists(Path.Combine(d, Marker))).OrderDescending(StringComparer.Ordinal).FirstOrDefault() : null;
    public bool CanRollback => Latest != null;

    /// <summary>Installed modules of the other headsets.</summary>
    public IEnumerable<HeadsetProfile> Others => HeadsetProfile.All.Where(p => p != _headset && Directory.Exists(Folder(p)));

    /// <summary>Which headset's module the next rollback brings back, or null when it only removes the current one.</summary>
    public Headset? RollbackHeadset
    {
        get
        {
            if (Latest is not { } backup) return null;
            string previous = Path.Combine(backup, "previous");
            var back = HeadsetProfile.All.Where(p => Directory.Exists(Path.Combine(previous, p.ModuleId))).ToArray();
            // Two came back together only if they were installed together. The current one then stays the point of view.
            return (back.Contains(_headset) ? _headset : back.FirstOrDefault())?.Headset;
        }
    }

    /// <summary>
    /// The marker of an install holds the version. PICO 4 Pro adds its module id on a second line. Space Pro keeps
    /// the v1.4 form, so an older Studio can still roll it back.
    /// </summary>
    private static (string Version, HeadsetProfile Headset) ReadMarker(string backup)
    {
        string[] lines = File.ReadAllLines(Path.Combine(backup, Marker));
        if (lines.Length == 0) throw new IOException("protected");
        if (lines.Length == 1) return (lines[0], HeadsetProfile.PicoSpacePro);
        return (lines[0], HeadsetProfile.All.FirstOrDefault(p => p.ModuleId == lines[1]) ?? throw new IOException("protected"));
    }

    private string MarkerFor(string version) =>
        _headset == HeadsetProfile.PicoSpacePro ? version : version + "\n" + _headset.ModuleId;

    public InstalledModule? Installed()
    {
        if (!Directory.Exists(Target)) return null;
        var doc = AtomicJson.Read(Path.Combine(Target, Metadata));
        using var dll = File.OpenRead(Path.Combine(Target, _headset.DllFileName));
        return Validate(doc, dll);
    }

    private InstalledModule Validate(JsonObject meta, Stream stream)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var reader = pe.GetMetadataReader();
        if (reader.GetString(reader.GetAssemblyDefinition().Name) != _headset.AssemblyName)
            throw new InvalidDataException();
        string? tfm = null;
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attr = reader.GetCustomAttribute(handle);
            if (attr.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference ||
                reader.GetString(reader.GetTypeReference((TypeReferenceHandle)parent).Name) != "TargetFrameworkAttribute") continue;
            var blob = reader.GetBlobReader(attr.Value);
            if (blob.ReadUInt16() != 1) throw new InvalidDataException();
            tfm = blob.ReadSerializedString() switch
            {
                ".NETCoreApp,Version=v10.0" => "net10.0",
                ".NETCoreApp,Version=v7.0" => "net7.0",
                _ => null
            };
        }
        string version = meta["Version"]?.ToString() ?? "";
        if (tfm == null || meta["ModuleId"]?.ToString() != _headset.ModuleId || meta["AuthorName"]?.ToString() != "Dmao233"
            || meta["DllFileName"]?.ToString() != _headset.DllFileName || !GitHubReleaseService.ValidVersion(version)
            || meta["DownloadUrl"]?.ToString() != $"{GitHubReleaseService.Repo}/releases/latest/download/{GitHubReleaseService.AssetName(tfm, _headset)}")
            throw new InvalidDataException("metadata");
        return new(version, tfm);
    }

    private static void Guard(string dir)
    {
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("link");
    }

    private static bool IsPico(string dir)
    {
        const StringComparison ignore = StringComparison.OrdinalIgnoreCase;
        string name = Path.GetFileName(dir);
        if (name.Contains("VirtualDesktop", ignore) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
        string[] files = Directory.GetFileSystemEntries(dir);
        if (files.Any(f => Path.GetFileName(f).Contains("VirtualDesktop", ignore))) return false;
        string file = Path.Combine(dir, Metadata);
        string meta = File.Exists(file) ? File.ReadAllText(file) : "";
        if (meta.Contains("VirtualDesktop", ignore)) return false;
        return HeadsetProfile.All.Any(p => name.Equals(p.ModuleId, ignore)) || LegacyIds.Contains(name, StringComparer.OrdinalIgnoreCase) ||
               LegacyDlls.Any(dll => meta.Contains(dll, ignore) || File.Exists(Path.Combine(dir, dll)));
    }

    private static void MoveAll(IEnumerable<(string From, string To)> moves, Action complete)
    {
        var done = new Stack<(string From, string To)>();
        try
        {
            foreach (var move in moves)
            {
                Directory.Move(move.From, move.To);
                done.Push(move);
            }
            complete();
        }
        catch
        {
            foreach (var move in done) Directory.Move(move.To, move.From);
            throw;
        }
    }

    public InstalledModule Install(Stream archive, string tfm, string? expectedVersion = null)
    {
        string Dll = _headset.DllFileName;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 4 || zip.Entries.Select(e => e.FullName).Distinct().Count() != zip.Entries.Count ||
            zip.Entries.Any(e => e.Length > 16_000_000 ||
            (e.FullName != Dll && e.FullName != ExampleConfig && e.FullName is not (Metadata or "LICENSE"))))
            throw new InvalidDataException("archive");
        var entries = zip.Entries.ToDictionary(e => e.FullName);
        if (!entries.ContainsKey(Metadata) || !entries.ContainsKey(Dll) || !entries.ContainsKey("LICENSE"))
            throw new InvalidDataException("missing");
        using var json = entries[Metadata].Open();
        var meta = JsonNode.Parse(json)!.AsObject();
        using var assembly = new MemoryStream();
        using (var dll = entries[Dll].Open()) dll.CopyTo(assembly);
        assembly.Position = 0;
        var module = Validate(meta, assembly);
        if (module.Tfm != tfm || (expectedVersion != null && GitHubReleaseService.Compare(module.Version, expectedVersion) != 0))
            throw new InvalidDataException("mismatch");
        Commit(module, stage =>
        {
            foreach (var entry in entries.Values) entry.ExtractToFile(Path.Combine(stage, entry.Name));
        });
        return module;
    }

    private string ExampleConfig => Path.GetFileNameWithoutExtension(_headset.ConfigFileName) + ".example.json";

    /// <summary>Keeps the installed module of this headset and backs up the others. Rolling back restores both.</summary>
    public void KeepOnly()
    {
        var module = Installed() ?? throw new InvalidOperationException();
        Commit(module, stage =>
        {
            foreach (string file in Directory.GetFiles(Target)) File.Copy(file, Path.Combine(stage, Path.GetFileName(file)));
            foreach (string folder in Directory.GetDirectories(Target))
            {
                Guard(folder);
                string copy = Directory.CreateDirectory(Path.Combine(stage, Path.GetFileName(folder))).FullName;
                foreach (string file in Directory.GetFiles(folder)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
            }
        });
    }

    private void Commit(InstalledModule module, Action<string> fill)
    {
        Directory.CreateDirectory(_libs);
        Directory.CreateDirectory(_backup);
        Guard(_libs);
        Guard(_backup);
        var conflicts = Directory.GetDirectories(_libs).Where(IsPico).ToList();
        if (Directory.Exists(Target) && !conflicts.Contains(Target, StringComparer.OrdinalIgnoreCase))
            throw new IOException("protected");
        string backup = Path.Combine(_backup, $"Studio_{DateTime.UtcNow:yyyyMMddHHmmssfffffff}_{Guid.NewGuid():N}");
        string stage = Directory.CreateDirectory(Path.Combine(backup, "stage")).FullName;
        string previous = Directory.CreateDirectory(Path.Combine(backup, "previous")).FullName;
        fill(stage);
        new LiveConfigService(dataRoot, _headset).EnsureCreated();
        MoveAll(conflicts.Select(dir => (dir, Path.Combine(previous, Path.GetFileName(dir)))).Append((stage, Target)),
            () => File.WriteAllText(Path.Combine(backup, Marker), MarkerFor(module.Version)));
    }

    /// <summary>
    /// Undoes the last install, whichever headset it was for, so switching headsets can be taken back in one step.
    /// </summary>
    public void Rollback()
    {
        string backup = Latest ?? throw new InvalidOperationException();
        string previous = Path.Combine(backup, "previous");
        Guard(_libs);
        Guard(_backup);
        Guard(backup);
        Guard(previous);
        var (version, installed) = ReadMarker(backup);
        string target = Folder(installed);
        var dirs = Directory.GetDirectories(previous);
        if (!Directory.Exists(target) || !IsPico(target) || dirs.Any(dir => !IsPico(dir)))
            throw new IOException("protected");
        // An unrelated upgrade after this transaction must not be replaced by a stale rollback.
        if (new ModuleInstallerService(dataRoot, installed).Installed()?.Version != version)
            throw new IOException("changed");
        var moves = dirs.Select(dir => (dir, Path.Combine(_libs, Path.GetFileName(dir))));
        MoveAll(moves.Prepend((target, Path.Combine(backup, "removed"))),
            () => File.Move(Path.Combine(backup, Marker), Path.Combine(backup, "restored")));
    }

    /// <summary>When Studio last wrote one settings file, and what the client has done since.</summary>
    private sealed record RepairMark(DateTime Utc, bool Stopped, bool Restarted = false);
    private static readonly ConcurrentDictionary<string, RepairMark> Repairs = new(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<(bool Tmp, string Path)> ConnectSettings(string roaming, HeadsetProfile? headset)
    {
        foreach (bool tmp in PicoConnectProcessService.Clients(headset))
        {
            string path = Path.GetFullPath(Path.Combine(roaming, tmp ? "PICO Connect TMP" : "PICO Connect", "settings.json"));
            if (File.Exists(path)) yield return (tmp, path);
        }
    }

    private static (JsonObject Settings, ConnectStatus Status) ReadConnect(bool tmp, string path, PicoConnectProcessState client)
    {
        var settings = AtomicJson.Read(path);
        var lab = settings["lab"]?.AsObject();
        static int? Value(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out int i) ? i : null;
        return (settings, Follow(path, client,
            new(tmp, Value(lab?["faceTrackingMode"]), Value(lab?["faceTrackingTransferProtocol"]), Running: client.Running)));
    }

    /// <summary>PICO Connect reads its settings when it starts, and sometimes writes its own values back.</summary>
    private static ConnectStatus Follow(string path, PicoConnectProcessState client, ConnectStatus status)
    {
        if (!Repairs.TryGetValue(path, out var mark)) return status;
        // Without a start time, a client counts as the old one until it has been seen closed.
        bool old = client.Running && (client.EarliestStartUtc is { } start ? start < mark.Utc : !mark.Stopped);
        var seen = mark with
        {
            Stopped = mark.Stopped || !client.Running,
            Restarted = mark.Restarted || (client.Running && !old)
        };
        if (seen != mark) Repairs.TryUpdate(path, seen, mark);
        return status with
        {
            NeedsRestart = old && status.Configured,
            Reverted = !status.Configured ? true : seen.Restarted ? false : null
        };
    }

    /// <summary>
    /// Reads the settings of the installed PICO Connect clients. With <paramref name="repair"/> it also corrects them,
    /// even while a client is running. <see cref="RepairConnect"/> is the safer way to do that.
    /// </summary>
    public static IReadOnlyList<ConnectStatus> InspectConnect(string roaming, bool repair = false, HeadsetProfile? headset = null,
        IPicoConnectProcessAdapter? processAdapter = null)
    {
        var processes = processAdapter ?? PicoConnectProcessService.Default;
        var result = new List<ConnectStatus>();
        // The TMP build exists for Space Pro only. Its settings say nothing about a PICO 4 Pro.
        foreach (var (tmp, path) in ConnectSettings(roaming, headset))
        {
            var client = processes.Inspect(tmp);
            try
            {
                var (settings, status) = ReadConnect(tmp, path, client);
                if (repair && !status.Configured)
                {
                    if (settings["lab"] is not JsonObject lab) settings["lab"] = lab = new JsonObject();
                    lab["faceTrackingMode"] = 1;
                    lab["faceTrackingTransferProtocol"] = 2;
                    AtomicJson.Write(path, settings, true);
                    Repairs[path] = new(DateTime.UtcNow, Stopped: !client.Running);
                    status = Follow(path, client, new(tmp, 1, 2, Running: client.Running));
                }
                result.Add(status);
            }
            catch (Exception ex) when (!repair && ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                result.Add(new(tmp, null, null, true, client.Running));
            }
        }
        return result;
    }

    /// <summary>
    /// Corrects the PICO Connect settings while the client is closed, because a running one would not notice the change
    /// and may overwrite it. Clients that are already fine are left alone.
    /// </summary>
    /// <param name="stopRunningFirst">Closes a running client before writing. The user has to open it again.</param>
    /// <exception cref="InvalidOperationException">
    /// "connect_running": a client that needs the repair is running, or did not close. Nothing was written.
    /// </exception>
    public static IReadOnlyList<ConnectStatus> RepairConnect(string roaming, HeadsetProfile? headset, bool stopRunningFirst,
        IPicoConnectProcessAdapter? processAdapter = null)
    {
        var processes = processAdapter ?? PicoConnectProcessService.Default;
        // An unreadable file throws here, before anything is closed.
        var running = ConnectSettings(roaming, headset)
            .Select(c => ReadConnect(c.Tmp, c.Path, processes.Inspect(c.Tmp)).Status)
            .Where(s => s.Running && !s.Ready).ToArray();
        if (running.Length > 0 && !stopRunningFirst) throw new InvalidOperationException("connect_running");
        foreach (var client in running)
        {
            processes.StopAsync(client.Tmp).GetAwaiter().GetResult();
            if (processes.Inspect(client.Tmp).Running) throw new InvalidOperationException("connect_running");
        }
        // Read again: a client may save its settings while it closes.
        return InspectConnect(roaming, true, headset, processes);
    }
}
