using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class StudioSelfUpdateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("studio-self-update-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine([_root, .. parts])).FullName;

    /// <summary>Builds a minimal valid PE32+ x64 image with an optional Extended DLL Characteristics debug entry.</summary>
    private static byte[] BuildSyntheticPe32Plus(bool cetCompatible, int totalLength = 2048, ushort machine = 0x8664, ushort optMagic = 0x020B)
    {
        byte[] data = new byte[Math.Max(totalLength, 1024)];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        const uint peOffset = 0x80;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x3C, 4), peOffset);

        data[peOffset] = (byte)'P';
        data[peOffset + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan((int)peOffset + 4, 2), machine);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan((int)peOffset + 6, 2), 1); // NumberOfSections
        const ushort optSize = 240;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan((int)peOffset + 20, 2), optSize);

        int optOffset = (int)peOffset + 24;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(optOffset, 2), optMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(optOffset + 108, 4), 16); // NumberOfRvaAndSizes

        // DataDirectory[6] = Debug Directory at RVA 0x2000, size 28
        const uint debugRva = 0x2000;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(optOffset + 112 + 6 * 8, 4), debugRva);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(optOffset + 112 + 6 * 8 + 4, 4), 28);

        // Single section covering RVA 0x2000 -> file offset 0x300
        int secOffset = optOffset + optSize;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(secOffset + 8, 4), 0x200);   // VirtualSize
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(secOffset + 12, 4), debugRva); // VirtualAddress
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(secOffset + 16, 4), 0x200);  // SizeOfRawData
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(secOffset + 20, 4), 0x300);  // PointerToRawData

        // IMAGE_DEBUG_DIRECTORY at 0x300: Type = 20 (EX_DLLCHARACTERISTICS), Size = 4, PointerToRawData = 0x340
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x300 + 12, 4), 20);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x300 + 16, 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x300 + 24, 4), 0x340);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x340, 4), cetCompatible ? 1u : 0u);
        return data;
    }

    private static byte[] BuildStudioZip(byte[]? exeBytes, string? extraEntryName = null, string? license = "MITNC-1.0")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (exeBytes != null)
            {
                using var s = zip.CreateEntry(StudioSelfUpdateService.ExeFileName).Open();
                s.Write(exeBytes, 0, exeBytes.Length);
            }
            if (license != null)
            {
                using var sw = new StreamWriter(zip.CreateEntry("LICENSE").Open());
                sw.Write(license);
            }
            if (extraEntryName != null)
            {
                using var sw = new StreamWriter(zip.CreateEntry(extraEntryName).Open());
                sw.Write("payload");
            }
        }
        return ms.ToArray();
    }

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }

    [Fact]
    public void Parse_ExtractsAssetDigestSizeAndChecksumsAsset()
    {
        string expectedHash = new string('a', 64);
        string sumsHash = new string('b', 64);
        string json = JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "Release notes",
            assets = new object[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    size = 65000000L,
                    digest = "sha256:" + expectedHash.ToUpperInvariant()
                },
                new
                {
                    name = GitHubReleaseService.ChecksumsAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.ChecksumsAsset}",
                    size = 512L,
                    digest = "sha256:" + sumsHash
                },
                new
                {
                    name = "VRCFT-PicoSpacePro-net10.0.zip",
                    browser_download_url = "https://evil.invalid/releases/download/v1.5.3/VRCFT-PicoSpacePro-net10.0.zip",
                    size = 100L,
                    digest = "sha256:" + expectedHash
                }
            }
        });

        var release = GitHubReleaseService.Parse(json);
        Assert.Equal("1.5.3", release.StudioVersion);
        Assert.True(release.Assets.ContainsKey(GitHubReleaseService.StudioAsset));
        Assert.True(release.Assets.ContainsKey(GitHubReleaseService.ChecksumsAsset));
        Assert.False(release.Assets.ContainsKey("VRCFT-PicoSpacePro-net10.0.zip"));
        var meta = release.MetaFor(GitHubReleaseService.StudioAsset);
        Assert.NotNull(meta);
        Assert.Equal(65000000L, meta.Size);
        Assert.Equal(expectedHash, meta.Sha256);
    }

    [Fact]
    public void ParseSha256Sums_AcceptsStandardFormatsAndIgnoresMalformedOrTraversalEntries()
    {
        string h1 = new string('1', 64);
        string h2 = new string('2', 64);
        string h3 = new string('3', 64);
        string content = $"""
            # comment
            {h1.ToUpperInvariant()}  PspCalibrationStudio-win-x64.zip
            {h2} *./VRCFT-PicoSpacePro-net10.0.zip
            {h3}  ../escape.zip
            notahash  bad.zip
            {h3}  nested/file.zip
            """;

        var parsed = GitHubReleaseService.ParseSha256Sums(content);
        Assert.Equal(2, parsed.Count);
        Assert.Equal(h1, parsed["PspCalibrationStudio-win-x64.zip"]);
        Assert.Equal(h2, parsed["VRCFT-PicoSpacePro-net10.0.zip"]);
    }

    [Fact]
    public async Task ResolveAssetSha256_PrefersApiDigestAndFallsBackToChecksumsAsset()
    {
        string digestHash = new string('c', 64);
        string fallbackHash = new string('d', 64);
        var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith(GitHubReleaseService.ChecksumsAsset, StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{fallbackHash}  {GitHubReleaseService.StudioAsset}\n", Encoding.UTF8)
                };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new GitHubReleaseService(http);

        string withDigestJson = JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new object[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    digest = "sha256:" + digestHash
                },
                new
                {
                    name = GitHubReleaseService.ChecksumsAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.ChecksumsAsset}"
                }
            }
        });
        var withDigest = GitHubReleaseService.Parse(withDigestJson);
        Assert.Equal(digestHash, await service.ResolveAssetSha256Async(withDigest, GitHubReleaseService.StudioAsset));
        Assert.Equal(0, handler.CallCount);

        string fallbackJson = JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new object[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}"
                },
                new
                {
                    name = GitHubReleaseService.ChecksumsAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.ChecksumsAsset}"
                }
            }
        });
        var withoutDigest = GitHubReleaseService.Parse(fallbackJson);
        Assert.Equal(fallbackHash, await service.ResolveAssetSha256Async(withoutDigest, GitHubReleaseService.StudioAsset));
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public void ValidateWindowsExecutable_AcceptsValidNonCetAndRejectsCetOrInvalidPe()
    {
        string goodPath = Path.Combine(_root, "good.exe");
        File.WriteAllBytes(goodPath, BuildSyntheticPe32Plus(cetCompatible: false));
        StudioSelfUpdateService.ValidateWindowsExecutable(goodPath, minBytes: 512);

        string cetPath = Path.Combine(_root, "cet.exe");
        File.WriteAllBytes(cetPath, BuildSyntheticPe32Plus(cetCompatible: true));
        Assert.Equal("cet", Assert.Throws<InvalidDataException>(() => StudioSelfUpdateService.ValidateWindowsExecutable(cetPath, minBytes: 512)).Message);

        string x86Path = Path.Combine(_root, "x86.exe");
        File.WriteAllBytes(x86Path, BuildSyntheticPe32Plus(cetCompatible: false, machine: 0x014C));
        Assert.Equal("package", Assert.Throws<InvalidDataException>(() => StudioSelfUpdateService.ValidateWindowsExecutable(x86Path, minBytes: 512)).Message);

        string junkPath = Path.Combine(_root, "junk.exe");
        File.WriteAllText(junkPath, "not a windows binary at all");
        Assert.Equal("package", Assert.Throws<InvalidDataException>(() => StudioSelfUpdateService.ValidateWindowsExecutable(junkPath, minBytes: 10)).Message);
    }

    [Fact]
    public async Task DownloadAndStageAsync_SucceedsAndBuildsRoundTripApplyArgs()
    {
        string appDir = Dir("app");
        string targetExe = Path.Combine(appDir, StudioSelfUpdateService.ExeFileName);
        File.WriteAllBytes(targetExe, BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 1500));

        byte[] newExe = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 2048);
        byte[] zipBytes = BuildStudioZip(newExe, license: "MITNC-1.0-new");
        string zipHash = Sha256Hex(zipBytes);
        string exeHash = Sha256Hex(newExe);

        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(zipBytes)
        });
        using var http = new HttpClient(handler);
        var releases = new GitHubReleaseService(http);
        var release = GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    size = (long)zipBytes.Length,
                    digest = "sha256:" + zipHash
                }
            }
        }));

        var reports = new List<int>();
        string updatesRoot = Dir("updates");
        var staged = await StudioSelfUpdateService.DownloadAndStageAsync(
            releases,
            release,
            targetExe,
            updatesRoot,
            new Progress<int>(p => reports.Add(p)),
            minExeBytes: 512);

        Assert.True(File.Exists(staged.StagedExePath));
        Assert.False(File.Exists(Path.Combine(staged.StagingDirectory, "package.zip")));
        Assert.Equal(exeHash, staged.ExpectedExeSha256);
        Assert.Equal(Path.GetFullPath(targetExe), staged.TargetExePath);

        var applyArgs = StudioSelfUpdateService.TryParseApplyArgs(StudioSelfUpdateService.BuildApplyArguments(staged, 4321));
        Assert.NotNull(applyArgs);
        Assert.Equal(Path.GetFullPath(targetExe), applyArgs.TargetExePath);
        Assert.Equal(4321, applyArgs.ParentPid);
        Assert.Equal(exeHash, applyArgs.ExpectedExeSha256);
        Assert.Equal(staged.StagingDirectory, applyArgs.StagingDirectory);
    }

    [Fact]
    public async Task DownloadAndStageAsync_FailsClosedOnBadChecksumZipSlipCetAndInvalidTarget()
    {
        string appDir = Dir("app");
        string targetExe = Path.Combine(appDir, StudioSelfUpdateService.ExeFileName);
        File.WriteAllBytes(targetExe, BuildSyntheticPe32Plus(cetCompatible: false));
        string updatesRoot = Dir("updates");

        // 1. Invalid target name fails BEFORE any HTTP call.
        var noCallHandler = new StubHandler(_ => throw new InvalidOperationException("Should not hit network"));
        using var noCallHttp = new HttpClient(noCallHandler);
        var dummyRelease = GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    digest = "sha256:" + new string('a', 64)
                }
            }
        }));
        string wrongExe = Path.Combine(appDir, "dotnet.exe");
        File.WriteAllBytes(wrongExe, [1, 2, 3]);
        var targetEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StudioSelfUpdateService.DownloadAndStageAsync(new GitHubReleaseService(noCallHttp), dummyRelease, wrongExe, updatesRoot, new Progress<int>(), minExeBytes: 512));
        Assert.Equal("readonly", targetEx.Message);
        Assert.Equal(0, noCallHandler.CallCount);

        // 2. Checksum mismatch fails closed and removes staging directory.
        byte[] validZip = BuildStudioZip(BuildSyntheticPe32Plus(cetCompatible: false));
        using var mismatchHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) }));
        var badDigestRelease = GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    size = (long)validZip.Length,
                    digest = "sha256:" + new string('f', 64)
                }
            }
        }));
        var csEx = await Assert.ThrowsAsync<InvalidDataException>(() =>
            StudioSelfUpdateService.DownloadAndStageAsync(new GitHubReleaseService(mismatchHttp), badDigestRelease, targetExe, updatesRoot, new Progress<int>(), minExeBytes: 512));
        Assert.Equal("checksum", csEx.Message);
        Assert.Empty(Directory.GetDirectories(updatesRoot));

        // 3. Zip-Slip entry fails closed even if ZIP SHA-256 matches.
        byte[] slipZip = BuildStudioZip(BuildSyntheticPe32Plus(cetCompatible: false), extraEntryName: "../escape.dll");
        using var slipHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(slipZip) }));
        var slipRelease = GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    size = (long)slipZip.Length,
                    digest = "sha256:" + Sha256Hex(slipZip)
                }
            }
        }));
        var slipEx = await Assert.ThrowsAsync<InvalidDataException>(() =>
            StudioSelfUpdateService.DownloadAndStageAsync(new GitHubReleaseService(slipHttp), slipRelease, targetExe, updatesRoot, new Progress<int>(), minExeBytes: 512));
        Assert.Equal("package", slipEx.Message);
        Assert.Empty(Directory.GetDirectories(updatesRoot));

        // 4. CET-enabled executable fails closed with "cet".
        byte[] cetZip = BuildStudioZip(BuildSyntheticPe32Plus(cetCompatible: true));
        using var cetHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(cetZip) }));
        var cetRelease = GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.3",
            body = "",
            assets = new[]
            {
                new
                {
                    name = GitHubReleaseService.StudioAsset,
                    browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.3/{GitHubReleaseService.StudioAsset}",
                    size = (long)cetZip.Length,
                    digest = "sha256:" + Sha256Hex(cetZip)
                }
            }
        }));
        var cetEx = await Assert.ThrowsAsync<InvalidDataException>(() =>
            StudioSelfUpdateService.DownloadAndStageAsync(new GitHubReleaseService(cetHttp), cetRelease, targetExe, updatesRoot, new Progress<int>(), minExeBytes: 512));
        Assert.Equal("cet", cetEx.Message);
        Assert.Empty(Directory.GetDirectories(updatesRoot));
    }

    [Fact]
    public void ApplyUpdate_RetriesTransientLockSwapsAtomicallyAndUpdatesSiblingDocs()
    {
        string targetDir = Dir("install");
        string stagingDir = Dir("updates", "1.5.3-a1b2c3d4");
        string extractedDir = Dir("updates", "1.5.3-a1b2c3d4", "extracted");

        string targetExe = Path.Combine(targetDir, StudioSelfUpdateService.ExeFileName);
        string stagedExe = Path.Combine(extractedDir, StudioSelfUpdateService.ExeFileName);
        byte[] oldBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 1400);
        byte[] newBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 2200);
        newBytes[^1] = 0x7F;
        File.WriteAllBytes(targetExe, oldBytes);
        File.WriteAllBytes(stagedExe, newBytes);
        File.WriteAllText(Path.Combine(extractedDir, "LICENSE"), "MITNC-1.0 updated");

        var args = new ApplyUpdateArgs(targetExe, 99999, Sha256Hex(newBytes), stagingDir);
        int moveAttempts = 0;
        var result = StudioSelfUpdateService.ApplyUpdate(
            args,
            stagedExe,
            waitForParent: (_, _) => { },
            moveFile: (src, dst) =>
            {
                moveAttempts++;
                if (moveAttempts <= 2 && src == targetExe) throw new IOException("Transient lock");
                File.Move(src, dst, overwrite: true);
            },
            maxLockRetries: 5,
            retryDelayMs: 0);

        Assert.True(result.Succeeded);
        Assert.False(result.RolledBack);
        Assert.Equal(newBytes, File.ReadAllBytes(targetExe));
        Assert.Equal(oldBytes, File.ReadAllBytes(result.BackupExePath));
        Assert.Equal("MITNC-1.0 updated", File.ReadAllText(Path.Combine(targetDir, "LICENSE")));
    }

    [Fact]
    public void ApplyUpdate_RollsBackAutomaticallyWhenReplacementFails()
    {
        string targetDir = Dir("install-rb");
        string stagingDir = Dir("updates", "1.5.3-rollback");
        string targetExe = Path.Combine(targetDir, StudioSelfUpdateService.ExeFileName);
        string stagedExe = Path.Combine(stagingDir, StudioSelfUpdateService.ExeFileName);
        byte[] oldBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 1500);
        byte[] newBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 2100);
        newBytes[^1] = 0x55;
        File.WriteAllBytes(targetExe, oldBytes);
        File.WriteAllBytes(stagedExe, newBytes);

        var args = new ApplyUpdateArgs(targetExe, 99999, Sha256Hex(newBytes), stagingDir);
        var result = StudioSelfUpdateService.ApplyUpdate(
            args,
            stagedExe,
            waitForParent: (_, _) => { },
            moveFile: (src, dst) =>
            {
                if (src.EndsWith(".new", StringComparison.Ordinal)) throw new IOException("Simulated swap failure");
                File.Move(src, dst, overwrite: true);
            },
            maxLockRetries: 2,
            retryDelayMs: 0);

        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal(oldBytes, File.ReadAllBytes(targetExe));
        Assert.False(File.Exists(targetExe + ".new"));
        Assert.False(File.Exists(targetExe + ".old"));
    }

    [Fact]
    public void ApplyUpdate_PreservesTargetUntouchedWhenCopiedBinaryFailsHashCheck()
    {
        string targetDir = Dir("install-corrupt");
        string stagingDir = Dir("updates", "1.5.3-corrupt");
        string targetExe = Path.Combine(targetDir, StudioSelfUpdateService.ExeFileName);
        string stagedExe = Path.Combine(stagingDir, StudioSelfUpdateService.ExeFileName);
        byte[] oldBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 1500);
        byte[] newBytes = BuildSyntheticPe32Plus(cetCompatible: false, totalLength: 2100);
        File.WriteAllBytes(targetExe, oldBytes);
        File.WriteAllBytes(stagedExe, newBytes);

        var args = new ApplyUpdateArgs(targetExe, 99999, Sha256Hex(newBytes), stagingDir);
        var result = StudioSelfUpdateService.ApplyUpdate(
            args,
            stagedExe,
            waitForParent: (_, _) => { },
            copyFile: (_, dst) => File.WriteAllBytes(dst, [0xDE, 0xAD, 0xBE, 0xEF]),
            maxLockRetries: 2,
            retryDelayMs: 0);

        Assert.False(result.Succeeded);
        Assert.Equal(oldBytes, File.ReadAllBytes(targetExe));
        Assert.False(File.Exists(targetExe + ".new"));
        Assert.False(File.Exists(targetExe + ".old"));
    }

    [Fact]
    public void CleanupAfterUpdate_DeletesBackupStagingAndStaleFoldersWithoutEscapingUpdatesRoot()
    {
        string installDir = Dir("install-clean");
        string updatesRoot = Dir("updates");
        string stagingDir = Dir("updates", "1.5.3-active");
        string staleDir = Dir("updates", "1.5.2-stale");
        string freshDir = Dir("updates", "1.5.3-fresh");
        string outsideDir = Dir("outside-keep");

        string currentExe = Path.Combine(installDir, StudioSelfUpdateService.ExeFileName);
        string backupExe = currentExe + ".old";
        File.WriteAllText(currentExe, "current");
        File.WriteAllText(backupExe, "old");
        File.WriteAllText(Path.Combine(stagingDir, "tmp.bin"), "staged");
        File.WriteAllText(Path.Combine(staleDir, "old.bin"), "stale");
        File.WriteAllText(Path.Combine(freshDir, "fresh.bin"), "fresh");
        File.WriteAllText(Path.Combine(outsideDir, "important.txt"), "keep");
        Directory.SetLastWriteTimeUtc(staleDir, DateTime.UtcNow.AddMinutes(-30));

        // 1. Refuse deleting directory outside updatesRoot even if passed in args.
        var unsafeArgs = new CleanupUpdateArgs(outsideDir, backupExe);
        StudioSelfUpdateService.CleanupAfterUpdate(unsafeArgs, currentExe, updatesRoot, retries: 1, delayMs: 0);
        Assert.True(Directory.Exists(outsideDir));
        Assert.False(File.Exists(backupExe));

        // 2. Clean stagingDir + staleDir while preserving freshDir and currentExe.
        var safeArgs = StudioSelfUpdateService.TryParseCleanupArgs(StudioSelfUpdateService.BuildCleanupArguments(stagingDir, backupExe));
        Assert.NotNull(safeArgs);
        StudioSelfUpdateService.CleanupAfterUpdate(safeArgs, currentExe, updatesRoot, retries: 1, delayMs: 0);
        Assert.False(Directory.Exists(stagingDir));
        Assert.False(Directory.Exists(staleDir));
        Assert.True(Directory.Exists(freshDir));
        Assert.True(File.Exists(currentExe));
    }
}
