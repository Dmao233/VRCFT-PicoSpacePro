using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record ConnectStatus(bool Tmp, int? Mode, int? Protocol, bool Invalid = false)
{
    public bool Ready => Mode == 1 && Protocol == 2;
}

public sealed record InstalledModule(string Version, string Tfm);

public sealed class ModuleInstallerService(string dataRoot)
{
    public const string ModuleId = "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812";
    private const string Dll = "PicoSpaceProModule.dll";
    private const string Metadata = "module.json";
    private static readonly string[] LegacyIds = ["4d885bd8-e97f-4e0d-be40-55c8503e0620", "8322e16d-c38b-42f0-8d35-68f27227b442"];
    private static readonly string[] LegacyDlls = ["Pico4SAFTExtTrackingModule.dll", "UnifiedPicoModule.dll"];
    private readonly string _libs = Path.Combine(dataRoot, "CustomLibs");
    private readonly string _backup = Path.Combine(dataRoot, "Backup");
    private string Target => Path.Combine(_libs, ModuleId);
    private string? Latest => Directory.Exists(_backup) ? Directory.EnumerateDirectories(_backup, "Studio_*")
        .Where(d => File.Exists(Path.Combine(d, "installed"))).OrderDescending(StringComparer.Ordinal).FirstOrDefault() : null;
    public bool CanRollback => Latest != null;

    public InstalledModule? Installed()
    {
        if (!Directory.Exists(Target)) return null;
        var doc = AtomicJson.Read(Path.Combine(Target, Metadata));
        using var dll = File.OpenRead(Path.Combine(Target, Dll));
        return Validate(doc, dll);
    }

    private static InstalledModule Validate(JsonObject meta, Stream stream)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var reader = pe.GetMetadataReader();
        if (reader.GetString(reader.GetAssemblyDefinition().Name) != Path.GetFileNameWithoutExtension(Dll))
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
        if (tfm == null || meta["ModuleId"]?.ToString() != ModuleId || meta["AuthorName"]?.ToString() != "Dmao233"
            || meta["DllFileName"]?.ToString() != Dll || !GitHubReleaseService.ValidVersion(version)
            || meta["DownloadUrl"]?.ToString() != $"{GitHubReleaseService.Repo}/releases/latest/download/{GitHubReleaseService.AssetName(tfm)}")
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
        return name.Equals(ModuleId, ignore) || LegacyIds.Contains(name, StringComparer.OrdinalIgnoreCase) ||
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
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 4 || zip.Entries.Select(e => e.FullName).Distinct().Count() != zip.Entries.Count ||
            zip.Entries.Any(e => e.Length > 16_000_000 ||
            e.FullName is not (Dll or Metadata or "LICENSE" or "PicoSpaceProConfig.example.json")))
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
        foreach (var entry in entries.Values) entry.ExtractToFile(Path.Combine(stage, entry.Name));
        new LiveConfigService(dataRoot).EnsureCreated();
        MoveAll(conflicts.Select(dir => (dir, Path.Combine(previous, Path.GetFileName(dir)))).Append((stage, Target)),
            () => File.WriteAllText(Path.Combine(backup, "installed"), module.Version));
        return module;
    }

    public void Rollback()
    {
        string backup = Latest ?? throw new InvalidOperationException();
        string previous = Path.Combine(backup, "previous");
        Guard(_libs);
        Guard(_backup);
        Guard(backup);
        Guard(previous);
        var dirs = Directory.GetDirectories(previous);
        if (!Directory.Exists(Target) || !IsPico(Target) || dirs.Any(dir => !IsPico(dir)))
            throw new IOException("protected");
        // An unrelated upgrade after this transaction must not be replaced by a stale rollback.
        if (Installed()?.Version != File.ReadAllText(Path.Combine(backup, "installed")))
            throw new IOException("changed");
        var moves = dirs.Select(dir => (dir, Path.Combine(_libs, Path.GetFileName(dir))));
        MoveAll(moves.Prepend((Target, Path.Combine(backup, "removed"))),
            () => File.Move(Path.Combine(backup, "installed"), Path.Combine(backup, "restored")));
    }

    public static IReadOnlyList<ConnectStatus> InspectConnect(string roaming, bool repair = false)
    {
        var result = new List<ConnectStatus>();
        foreach (bool tmp in new[] { false, true })
        {
            string path = Path.Combine(roaming, tmp ? "PICO Connect TMP" : "PICO Connect", "settings.json");
            if (!File.Exists(path)) continue;
            try
            {
                var settings = AtomicJson.Read(path);
                var lab = settings["lab"]?.AsObject();
                static int? Value(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out int i) ? i : null;
                var status = new ConnectStatus(tmp, Value(lab?["faceTrackingMode"]), Value(lab?["faceTrackingTransferProtocol"]));
                if (repair && !status.Ready)
                {
                    if (lab == null) settings["lab"] = lab = new JsonObject();
                    lab["faceTrackingMode"] = 1;
                    lab["faceTrackingTransferProtocol"] = 2;
                    AtomicJson.Write(path, settings, true);
                    status = new(tmp, 1, 2);
                }
                result.Add(status);
            }
            catch (Exception ex) when (!repair && ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                result.Add(new(tmp, null, null, true));
            }
        }
        return result;
    }
}
