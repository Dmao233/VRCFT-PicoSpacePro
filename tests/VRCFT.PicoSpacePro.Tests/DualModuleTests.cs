extern alias P4pModule;
extern alias StudioModels;
using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Sdk;
using Xunit;
using P4pLoader = P4pModule::VRCFT.PicoSpacePro.Sdk.ModuleIconLoader;
using P4pProfile = P4pModule::VRCFT.PicoSpacePro.Configuration.HeadsetProfile;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>Two modules from one source tree: separate identities, files and assemblies, and unchanged Space Pro output.</summary>
public sealed class DualModuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dual-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);
    private static string Repo => AssemblyReferenceAuditTests.FindRepoRoot();
    private static string Dll(string project, string tfm) => AssemblyReferenceAuditTests.ResolveModuleAssemblyPath(project, tfm);

    [Fact]
    public void EveryIdentityOfTheTwoModulesDiffers()
    {
        var (psp, p4p) = (HeadsetProfile.PicoSpacePro, HeadsetProfile.Pico4Pro);
        Assert.Equal("6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812", psp.ModuleId);
        Assert.True(Guid.TryParse(p4p.ModuleId, out _));
        foreach (var name in new Func<HeadsetProfile, string>[] { p => p.ModuleId, p => p.AssemblyName, p => p.ConfigFileName,
            p => p.SnapshotFileName, p => p.PackageName, p => p.IconResourceName, p => p.DefaultPreset, p => p.PersonalPreset, p => p.CapturePrefix })
            Assert.NotEqual(name(psp), name(p4p), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(("PicoSpaceProConfig.json", "PicoSpaceProSessionSnapshot.json"), (psp.ConfigFileName, psp.SnapshotFileName));
        Assert.Equal(("Pico4ProConfig.json", "Pico4ProSessionSnapshot.json"), (p4p.ConfigFileName, p4p.SnapshotFileName));
    }

    [Theory]
    [InlineData("PicoSpacePro", "module.json")]
    [InlineData("Pico4Pro", "src/VRCFT.Pico4Pro/module.json")]
    public void ManifestMatchesTheProfile(string id, string path)
    {
        var profile = HeadsetProfile.All.Single(p => p.Id == id);
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo, path)))!;
        string Text(string key) => json[key]!.GetValue<string>();
        Assert.Equal((profile.ModuleId, profile.DisplayName, profile.DllFileName, "Dmao233"),
            (Text("ModuleId"), Text("ModuleName"), Text("DllFileName"), Text("AuthorName")));
        Assert.Equal($"https://github.com/Dmao233/VRCFT-PicoSpacePro/releases/latest/download/{profile.PackageName}-net10.0.zip", Text("DownloadUrl"));
        Assert.Equal(Regex.Match(File.ReadAllText(Path.Combine(Repo, "Directory.Build.props")), "<Version>([^<]+)").Groups[1].Value, Text("Version"));
        foreach (string key in new[] { "ModuleDescription", "UsageInstructions" })
        {
            Assert.Matches("[A-Za-z]{4,}", Text(key));
            Assert.Matches(@"\p{IsCJKUnifiedIdeographs}{4,}", Text(key));
        }
        Assert.Contains(profile.ConfigFileName, Text("UsageInstructions"));
    }

    [Fact]
    public void EachModuleEmbedsOnlyItsOwnCleanIcon()
    {
        static byte[] Bytes(Stream? stream)
        {
            using var memory = new MemoryStream();
            using (stream) stream!.CopyTo(memory);
            return memory.ToArray();
        }
        byte[] psp = Bytes(ModuleIconLoader.LoadIconStream(HeadsetProfile.PicoSpacePro));
        byte[] p4p = Bytes(P4pLoader.LoadIconStream(P4pProfile.Pico4Pro));
        Assert.NotEqual(psp, p4p);
        Assert.Null(P4pLoader.LoadIconStream(P4pProfile.PicoSpacePro));
        Assert.Null(ModuleIconLoader.LoadIconStream(HeadsetProfile.Pico4Pro));
        foreach (byte[] png in new[] { psp, p4p })
        {
            int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            Assert.InRange(width, 256, 512);
            Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
            // Only image data: no text, EXIF, XMP or color profile chunks.
            for (int i = 8; i < png.Length; i += 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i)))
                Assert.Contains(Encoding.ASCII.GetString(png, i + 4, 4), new[] { "IHDR", "PLTE", "tRNS", "IDAT", "IEND" });
        }
    }

    [Theory]
    [InlineData("PicoSpacePro", "net10.0")]
    [InlineData("PicoSpacePro", "net7.0")]
    [InlineData("Pico4Pro", "net10.0")]
    [InlineData("Pico4Pro", "net7.0")]
    public void ModuleDllsHoldNoLocalPath(string project, string tfm)
    {
        string path = Dll(project, tfm);
        if (!path.Contains("Release")) return; // Debug builds keep real paths for the debugger.
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        Assert.Contains($"/_/obj/Release/{tfm}/{project}Module.pdb", text.Replace('\\', '/'));
        Assert.DoesNotContain(Repo, text);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text);
    }

    [Fact]
    public void StudioAssembliesMapTheirSymbolPaths()
    {
        foreach (var assembly in new[] { typeof(CalibrationStudio.Core.CalibrationConstants).Assembly,
            typeof(StudioModels::VRCFT.PicoSpacePro.Configuration.HeadsetProfile).Assembly })
        {
            if (assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration != "Release") continue;
            using var pe = new PEReader(File.OpenRead(assembly.Location));
            foreach (var entry in pe.ReadDebugDirectory().Where(e => e.Type == DebugDirectoryEntryType.CodeView))
                Assert.StartsWith("/_/tools/", pe.ReadCodeViewDebugDirectoryData(entry).Path);
            Assert.DoesNotContain(Repo, Encoding.Latin1.GetString(File.ReadAllBytes(assembly.Location)));
        }
    }

    [Fact]
    public void BothModulesKeepSeparateFilesInOneFolder()
    {
        foreach (var profile in HeadsetProfile.All)
        {
            using var live = new LiveConfigManager(Path.Combine(_root, profile.ConfigFileName), headset: profile);
            live.LoadOrInitialize(createDefaultIfMissing: true);
            Assert.True(live.TryReloadNow());
            Assert.Equal((CalibrationMode.Auto, profile.DefaultPreset), (live.Current.CalibrationMode, live.Current.Preset));
            Assert.Equal(profile.CreateDefault().Eye.Conjugate.ConjugateWeightX, live.Current.Eye.Conjugate.ConjugateWeightX);
            new SessionSnapshotWriter(_root, profile).Observe(new SessionCalibration(profile.Session), CalibrationMode.Auto, 0);
        }
        Assert.Equal(["Pico4ProConfig.json", "Pico4ProSessionSnapshot.json", "PicoSpaceProConfig.json", "PicoSpaceProSessionSnapshot.json"],
            Directory.GetFiles(_root).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Pico4ProHasNoLegacySchema()
    {
        var p4p = HeadsetProfile.Pico4Pro;
        Assert.Equal(CalibrationMode.Auto, ConfigPresets.Load("{}", p4p).CalibrationMode);
        Assert.Equal(0.12f, ConfigPresets.Load("""{"Eye":{"GazeGainX":1.5}}""", p4p).Eye.Conjugate.ConjugateWeightX);
        Assert.Equal("P4pDefault", ConfigPresets.Load("""{"SchemaVersion":2,"Preset":"PspDefault"}""", p4p).Preset);
        Assert.Equal("P4pCalibrated", ConfigPresets.Load("""{"SchemaVersion":2,"CalibrationMode":"Personal"}""", p4p).Preset);
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ConfigPresets.Load("""{"SchemaVersion":1}""", p4p));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ConfigPresets.Load("""{"SchemaVersion":2,"CalibrationMode":"Legacy"}""", p4p));
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("Personal")]
    [InlineData("Legacy")]
    public void SpaceProOutputMatchesTheReleasedModule(string preset)
    {
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "space-pro-v1.4.1.json")))!;
        Assert.Equal("PicoSpaceProModule 1.4.1", expected["Source"]!.GetValue<string>());
        var rows = expected[preset]!.AsArray();
        Assert.Equal(SpaceProTrace.Frames / SpaceProTrace.SampleEvery, rows.Count);
        var pipeline = new PspSignalPipeline(ConfigPresets.CreatePreset(preset));
        var o = new ProcessedTrackingResult();
        for (int f = 0; f < SpaceProTrace.Frames; f++)
        {
            pipeline.ProcessInto(SpaceProTrace.Shapes(f), SpaceProTrace.Dt, 6, null, o);
            if (f % SpaceProTrace.SampleEvery != SpaceProTrace.SampleEvery - 1) continue;
            float[] actual = [o.LeftEye.GazeX, o.LeftEye.GazeY, o.LeftEye.Openness, o.RightEye.GazeX, o.RightEye.GazeY, o.RightEye.Openness,
                .. o.ProcessedPicoShapes];
            var row = rows[f / SpaceProTrace.SampleEvery]!.AsArray();
            for (int i = 0; i < actual.Length; i++) Assert.Equal(row[i]!.GetValue<float>(), actual[i], 2e-5f);
        }
    }

    // ---- Loading by the host ----

    private sealed class HostContext(string directory) : AssemblyLoadContext("host")
    {
        public Assembly? Find(string? name)
        {
            string path = Path.Combine(directory, name + ".dll");
            if (!File.Exists(path)) return null;
            if (Assemblies.FirstOrDefault(a => a.GetName().Name == name) is { } loaded) return loaded;
            // The host core is built for x64 but holds only IL. Relabel the copy in memory so an ARM development machine can run it.
            byte[] image = File.ReadAllBytes(path);
            int machine = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(0x3C)) + 4;
            if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 && BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(machine)) == 0x8664)
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(machine), 0xAA64);
            return LoadFromStream(new MemoryStream(image));
        }
        protected override Assembly? Load(AssemblyName name) => Find(name.Name);
    }

    [Theory]
    [InlineData("v5.2", "net7.0")]
    [InlineData("v6.0", "net10.0")]
    public void TheHostsOwnLoaderAcceptsBothModulesSideBySide(string sdk, string tfm)
    {
        string root = typeof(DualModuleTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "VrcftSdkRoot").Value!;
        var host = new HostContext(Path.Combine(root, sdk));
        // VRCFT loads each module into its own context, where its own assemblies come from the application.
        ResolveEventHandler resolve = (_, e) => host.Find(new AssemblyName(e.Name).Name);
        AppDomain.CurrentDomain.AssemblyResolve += resolve;
        try
        {
            string[] paths = [Dll("PicoSpacePro", tfm), Dll("Pico4Pro", tfm)];
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var manager = host.Find("VRCFaceTracking.Core")!.GetType("VRCFaceTracking.Core.Library.UnifiedLibManager", true)!;
            var entry = host.Find("VRCFaceTracking.SDK")!.GetType("VRCFaceTracking.ExtTrackingModule", true)!;
            Assembly[] loaded;
            Func<Assembly, object?> create;
            if (manager.GetMethod("LoadAssembliesFromPath", any) is { } load)
            {
                // 5.2: run the shipped code. Its constructor wants the whole application, and the loader only needs a logger.
                object instance = RuntimeHelpers.GetUninitializedObject(manager);
                var logger = typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>).MakeGenericType(manager);
                manager.GetField("_logger", any)!.SetValue(instance, logger.GetField("Instance")!.GetValue(null));
                loaded = [.. ((System.Collections.IEnumerable)load.Invoke(instance, [paths])!).Cast<Assembly>()];
                create = a => manager.GetMethod("LoadExternalModule", any)!.Invoke(instance, [a]);
            }
            else
            {
                // 6.0 does the same in a separate process per module, which is not part of the reference assemblies.
                loaded = [.. paths.Select(p => new AssemblyLoadContext(p, isCollectible: true).LoadFromAssemblyPath(p))
                    .Where(a => a.GetExportedTypes().Any(t => t.BaseType == entry))];
                create = a => Activator.CreateInstance(a.GetTypes().First(t => t.IsSubclassOf(entry)));
            }

            // One hit per module. A second exported entry type would load the module twice.
            Assert.Equal(["PicoSpaceProModule", "Pico4ProModule"], loaded.Select(a => a.GetName().Name));
            foreach (var assembly in loaded)
            {
                Assert.Single(assembly.GetTypes(), t => t.IsSubclassOf(entry));
                object module = create(assembly)!;
                Assert.NotNull(module);
                Assert.Equal((true, true), ((bool, bool))entry.GetProperty("Supported")!.GetValue(module)!);
                Assert.DoesNotContain(assembly.GetReferencedAssemblies(), r => r.Name!.EndsWith("Module", StringComparison.Ordinal));
            }
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolve;
        }
    }
}
