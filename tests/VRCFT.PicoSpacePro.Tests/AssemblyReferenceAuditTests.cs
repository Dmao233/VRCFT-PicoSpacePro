using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class AssemblyReferenceAuditTests
{
    [Theory]
    [InlineData("PicoSpacePro")]
    [InlineData("Pico4Pro")]
    public void Net7Build_ReferencesOnlyNet7SystemAssemblies_AndVrcft52Host(string project)
    {
        string dllPath = ResolveModuleAssemblyPath(project, "net7.0");
        Assert.True(File.Exists(dllPath), $"Expected built net7.0 assembly at '{dllPath}'. Build the solution before running tests.");

        var (tfm, refs) = ReadAssemblyMetadata(dllPath);

        Assert.Equal(".NETCoreApp,Version=v7.0", tfm);

        Assert.True(refs.TryGetValue("System.Runtime", out Version? systemRuntime), "net7.0 assembly must reference System.Runtime.");
        Assert.Equal(new Version(7, 0, 0, 0), systemRuntime);

        foreach (var (name, version) in refs)
        {
            if (name.StartsWith("System.", StringComparison.Ordinal))
            {
                Assert.True(
                    version.Major <= 7,
                    $"net7.0 assembly leaked high-version framework reference '{name}, Version={version}' (must be <= 7.x).");
            }
            else if (name.StartsWith("Microsoft.", StringComparison.Ordinal))
            {
                if (name == "Microsoft.Extensions.Logging.Abstractions")
                {
                    // VRCFT 5.2.3.0 host ships Microsoft.Extensions.Logging.Abstractions 8.0.0.0
                    Assert.True(
                        version.Major <= 8,
                        $"net7.0 assembly leaked '{name}, Version={version}' (VRCFT 5.2.x host supports <= 8.0.0.0).");
                }
                else
                {
                    Assert.True(
                        version.Major <= 7,
                        $"net7.0 assembly leaked high-version Microsoft reference '{name}, Version={version}' (must be <= 7.x).");
                }
            }
        }

        Assert.True(refs.TryGetValue("VRCFaceTracking.Core", out Version? coreVer), "net7.0 assembly must reference VRCFaceTracking.Core.");
        Assert.Equal(5, coreVer!.Major);

        Assert.True(refs.TryGetValue("VRCFaceTracking.SDK", out Version? sdkVer), "net7.0 assembly must reference VRCFaceTracking.SDK.");
        Assert.Equal(1, sdkVer!.Major);
    }

    [Theory]
    [InlineData("PicoSpacePro")]
    [InlineData("Pico4Pro")]
    public void Net10Build_TargetsNet10_AndVrcft6Host(string project)
    {
        string dllPath = ResolveModuleAssemblyPath(project, "net10.0");
        Assert.True(File.Exists(dllPath), $"Expected built net10.0 assembly at '{dllPath}'. Build the solution before running tests.");

        var (tfm, refs) = ReadAssemblyMetadata(dllPath);

        Assert.Equal(".NETCoreApp,Version=v10.0", tfm);

        Assert.True(refs.TryGetValue("System.Runtime", out Version? systemRuntime), "net10.0 assembly must reference System.Runtime.");
        Assert.Equal(new Version(10, 0, 0, 0), systemRuntime);

        Assert.True(refs.TryGetValue("VRCFaceTracking.Core", out Version? coreVer), "net10.0 assembly must reference VRCFaceTracking.Core.");
        Assert.Equal(6, coreVer!.Major);

        Assert.True(refs.TryGetValue("VRCFaceTracking.SDK", out Version? sdkVer), "net10.0 assembly must reference VRCFaceTracking.SDK.");
        Assert.Equal(6, sdkVer!.Major);
    }

    internal static string ResolveModuleAssemblyPath(string project, string tfm)
    {
        string repoRoot = FindRepoRoot();
        string preferredConfig =
#if DEBUG
            "Debug";
#else
            "Release";
#endif
        string fallbackConfig = preferredConfig == "Release" ? "Debug" : "Release";

        string preferred = Path.Combine(repoRoot, "src", "VRCFT." + project, "bin", preferredConfig, tfm, project + "Module.dll");
        if (File.Exists(preferred))
        {
            return preferred;
        }

        string fallback = Path.Combine(repoRoot, "src", "VRCFT." + project, "bin", fallbackConfig, tfm, project + "Module.dll");
        return File.Exists(fallback) ? fallback : preferred;
    }

    internal static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VRCFT-PicoSpacePro.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate VRCFT-PicoSpacePro.sln above '{AppContext.BaseDirectory}'.");
    }

    private static (string? TargetFramework, Dictionary<string, Version> AssemblyRefs) ReadAssemblyMetadata(string dllPath)
    {
        using FileStream fs = File.OpenRead(dllPath);
        using var peReader = new PEReader(fs);
        MetadataReader reader = peReader.GetMetadataReader();

        var refs = new Dictionary<string, Version>(StringComparer.Ordinal);
        foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
        {
            AssemblyReference ar = reader.GetAssemblyReference(handle);
            string name = reader.GetString(ar.Name);
            refs[name] = ar.Version;
        }

        string? targetFramework = null;
        foreach (CustomAttributeHandle caHandle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute ca = reader.GetCustomAttribute(caHandle);
            string? attrTypeName = GetCustomAttributeTypeName(reader, ca);
            if (attrTypeName == "System.Runtime.Versioning.TargetFrameworkAttribute")
            {
                BlobReader blob = reader.GetBlobReader(ca.Value);
                if (blob.ReadUInt16() == 0x0001)
                {
                    targetFramework = blob.ReadSerializedString();
                }

                break;
            }
        }

        return (targetFramework, refs);
    }

    private static string? GetCustomAttributeTypeName(MetadataReader reader, CustomAttribute ca)
    {
        if (ca.Constructor.Kind == HandleKind.MemberReference)
        {
            MemberReference mr = reader.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference)
            {
                TypeReference tr = reader.GetTypeReference((TypeReferenceHandle)mr.Parent);
                return $"{reader.GetString(tr.Namespace)}.{reader.GetString(tr.Name)}";
            }
        }
        else if (ca.Constructor.Kind == HandleKind.MethodDefinition)
        {
            MethodDefinition md = reader.GetMethodDefinition((MethodDefinitionHandle)ca.Constructor);
            TypeDefinition td = reader.GetTypeDefinition(md.GetDeclaringType());
            return $"{reader.GetString(td.Namespace)}.{reader.GetString(td.Name)}";
        }

        return null;
    }
}
