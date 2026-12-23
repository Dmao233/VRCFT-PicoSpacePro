using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record StagedStudioUpdate(
    string StagingDirectory,
    string StagedExePath,
    string ExpectedExeSha256,
    string TargetExePath,
    string Version);

public sealed record ApplyUpdateArgs(
    string TargetExePath,
    int ParentPid,
    string ExpectedExeSha256,
    string StagingDirectory);

public sealed record CleanupUpdateArgs(
    string? StagingDirectory,
    string? BackupExePath);

public sealed record ApplyUpdateResult(
    bool Succeeded,
    bool RolledBack,
    string? ErrorMessage,
    string BackupExePath);

/// <summary>
/// Native in-app self-update engine for PspCalibrationStudio.exe.
/// Downloads and verifies release archives by SHA-256 + PE32+ x64 + non-CET header checks,
/// then swaps the executable via the verified staging binary itself (zero .bat/.ps1 helper scripts)
/// with automatic rollback on failure.
/// </summary>
public static class StudioSelfUpdateService
{
    public const string ExeFileName = "PspCalibrationStudio.exe";
    public const string ApplyFlag = "--apply-update";
    public const string TargetFlag = "--target";
    public const string ParentPidFlag = "--parent-pid";
    public const string ExpectedSha256Flag = "--expected-sha256";
    public const string CleanupDirFlag = "--cleanup-dir";
    public const string CleanupUpdateFlag = "--cleanup-update";
    public const string CleanupBackupFlag = "--cleanup-backup";

    public const long DefaultMinExeBytes = 10_000_000;
    public const long MaxPackageBytes = 256_000_000;
    private const int MaxZipEntries = 32;
    private const long MaxExtractedBytes = 256_000_000;
    private static readonly string[] SiblingDocFiles = ["LICENSE", "THIRD-PARTY-NOTICES.txt", "README_Calibrator.txt"];

    public static string DefaultUpdatesDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PspCalibrationStudio", "updates");

    /// <summary>Validates that the running executable can be replaced in place before downloading an update.</summary>
    public static void ValidateTargetExecutable(string? currentExePath, bool requireCanonicalName = true)
    {
        if (string.IsNullOrWhiteSpace(currentExePath) || !Path.IsPathRooted(currentExePath))
            throw new InvalidOperationException("readonly");
        string full = Path.GetFullPath(currentExePath);
        string fileName = Path.GetFileName(full);
        if (requireCanonicalName)
        {
            if (!string.Equals(fileName, ExeFileName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("readonly");
        }
        else if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("readonly");
        }
        if (!File.Exists(full))
            throw new InvalidOperationException("readonly");
        string? dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            throw new InvalidOperationException("readonly");

        ProbeDirectoryWritable(dir);
    }

    public static void ProbeDirectoryWritable(string directory)
    {
        string probe = Path.Combine(directory, $".studio-write-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
            }
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            TryDeleteFile(probe);
            throw new InvalidOperationException("readonly", ex);
        }
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Verifies that the candidate executable is a valid Windows PE32+ x64 binary and does not opt into
    /// hardware shadow-stack CET compatibility (which crashes .NET 10 on unpatched Windows 10).
    /// </summary>
    public static void ValidateWindowsExecutable(string exePath, long minBytes = DefaultMinExeBytes)
    {
        if (!File.Exists(exePath)) throw new InvalidDataException("package");
        long length = new FileInfo(exePath).Length;
        if (length < minBytes || length < 128) throw new InvalidDataException("package");

        using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] dosHeader = ReadExact(stream, 0, 64);
        if (dosHeader[0] != (byte)'M' || dosHeader[1] != (byte)'Z')
            throw new InvalidDataException("package");

        uint peOffset = BinaryPrimitives.ReadUInt32LittleEndian(dosHeader.AsSpan(0x3C, 4));
        if (peOffset < 64 || peOffset + 24L > length)
            throw new InvalidDataException("package");

        byte[] coff = ReadExact(stream, peOffset, 24);
        if (coff[0] != (byte)'P' || coff[1] != (byte)'E' || coff[2] != 0 || coff[3] != 0)
            throw new InvalidDataException("package");

        ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(4, 2));
        ushort sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(6, 2));
        ushort optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(20, 2));
        if (machine != 0x8664 || optionalSize < 112 + 7 * 8)
            throw new InvalidDataException("package");

        long optOffset = peOffset + 24L;
        if (optOffset + optionalSize + sectionCount * 40L > length)
            throw new InvalidDataException("package");

        byte[] optional = ReadExact(stream, optOffset, optionalSize);
        ushort optMagic = BinaryPrimitives.ReadUInt16LittleEndian(optional.AsSpan(0, 2));
        if (optMagic != 0x020B)
            throw new InvalidDataException("package");

        uint numDataDirs = BinaryPrimitives.ReadUInt32LittleEndian(optional.AsSpan(108, 4));
        if (numDataDirs <= 6) return;

        uint debugRva = BinaryPrimitives.ReadUInt32LittleEndian(optional.AsSpan(112 + 6 * 8, 4));
        uint debugSize = BinaryPrimitives.ReadUInt32LittleEndian(optional.AsSpan(112 + 6 * 8 + 4, 4));
        if (debugRva == 0 || debugSize < 28) return;

        long sectionsOffset = optOffset + optionalSize;
        long? debugFileOffset = null;
        for (int i = 0; i < sectionCount; i++)
        {
            byte[] sec = ReadExact(stream, sectionsOffset + i * 40L, 40);
            uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(8, 4));
            uint virtualAddr = BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(12, 4));
            uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(16, 4));
            uint rawPtr = BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(20, 4));
            uint span = Math.Max(virtualSize, rawSize);
            if (debugRva >= virtualAddr && debugRva < virtualAddr + span)
            {
                debugFileOffset = rawPtr + (debugRva - virtualAddr);
                break;
            }
        }
        if (debugFileOffset == null || debugFileOffset.Value + debugSize > length)
            throw new InvalidDataException("package");

        int entryCount = (int)(debugSize / 28);
        for (int i = 0; i < entryCount; i++)
        {
            byte[] entry = ReadExact(stream, debugFileOffset.Value + i * 28L, 28);
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(12, 4));
            uint dataSize = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(16, 4));
            uint rawDataPtr = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(24, 4));
            if (kind == 20 && dataSize >= 4) // IMAGE_DEBUG_TYPE_EX_DLLCHARACTERISTICS
            {
                if (rawDataPtr + 4L > length) throw new InvalidDataException("package");
                byte[] flagsBytes = ReadExact(stream, rawDataPtr, 4);
                uint exFlags = BinaryPrimitives.ReadUInt32LittleEndian(flagsBytes);
                if ((exFlags & 1) != 0)
                    throw new InvalidDataException("cet");
            }
        }
    }

    private static byte[] ReadExact(Stream stream, long offset, int count)
    {
        if (offset < 0 || offset + count > stream.Length) throw new InvalidDataException("package");
        stream.Position = offset;
        byte[] buffer = new byte[count];
        int total = 0;
        while (total < count)
        {
            int n = stream.Read(buffer, total, count - total);
            if (n <= 0) throw new InvalidDataException("package");
            total += n;
        }
        return buffer;
    }

    /// <summary>
    /// Verifies a downloaded ZIP archive by SHA-256 and size, extracts PspCalibrationStudio.exe safely
    /// with Zip-Slip guards, validates its PE32+ x64 non-CET binary headers, and returns staging details.
    /// </summary>
    public static StagedStudioUpdate PrepareFromArchive(
        string archivePath,
        string expectedZipSha256,
        string targetExePath,
        string version,
        string stagingDirectory,
        long? expectedZipSize = null,
        long minExeBytes = DefaultMinExeBytes)
    {
        if (!GitHubReleaseService.IsValidSha256(expectedZipSha256))
            throw new InvalidDataException("checksum");
        if (!File.Exists(archivePath))
            throw new InvalidDataException("package");

        long actualSize = new FileInfo(archivePath).Length;
        if (actualSize <= 0 || actualSize > MaxPackageBytes)
            throw new InvalidDataException("package");
        if (expectedZipSize.HasValue && actualSize != expectedZipSize.Value)
            throw new InvalidDataException("package");

        string actualZipSha256 = ComputeFileSha256(archivePath);
        if (!string.Equals(actualZipSha256, expectedZipSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("checksum");

        string extractRoot = Path.Combine(stagingDirectory, "extracted");
        Directory.CreateDirectory(extractRoot);
        string normalizedRoot = Path.GetFullPath(extractRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        long totalExtracted = 0;
        using (var zip = ZipFile.OpenRead(archivePath))
        {
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxZipEntries)
                throw new InvalidDataException("package");

            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                if (entry.FullName.Contains('\\') && Path.DirectorySeparatorChar == '/')
                {
                    // Normalize Windows-style separators for traversal checks on non-Windows test hosts.
                    string normalizedEntry = entry.FullName.Replace('\\', '/');
                    if (normalizedEntry.StartsWith('/') || normalizedEntry.Split('/').Any(seg => seg == ".."))
                        throw new InvalidDataException("package");
                }
                string relative = entry.FullName.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(relative)) throw new InvalidDataException("package");
                string destination = Path.GetFullPath(Path.Combine(extractRoot, relative));
                if (!destination.StartsWith(normalizedRoot, StringComparison.Ordinal))
                    throw new InvalidDataException("package");

                // Only extract top-level expected Studio release files.
                string topName = Path.GetRelativePath(extractRoot, destination);
                bool wanted = string.Equals(topName, ExeFileName, StringComparison.OrdinalIgnoreCase)
                    || SiblingDocFiles.Any(doc => string.Equals(topName, doc, StringComparison.OrdinalIgnoreCase));
                if (!wanted) continue;

                using var src = entry.Open();
                using var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
                byte[] buf = new byte[65536];
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    totalExtracted += n;
                    if (totalExtracted > MaxExtractedBytes) throw new InvalidDataException("package");
                    dst.Write(buf, 0, n);
                }
            }
        }

        string stagedExe = Path.Combine(extractRoot, ExeFileName);
        ValidateWindowsExecutable(stagedExe, minExeBytes);
        string exeSha256 = ComputeFileSha256(stagedExe);
        TryDeleteFile(archivePath);

        return new StagedStudioUpdate(
            Path.GetFullPath(stagingDirectory),
            Path.GetFullPath(stagedExe),
            exeSha256,
            Path.GetFullPath(targetExePath),
            version);
    }

    public static async Task<StagedStudioUpdate> DownloadAndStageAsync(
        GitHubReleaseService releases,
        GitHubRelease release,
        string currentExePath,
        string updatesRoot,
        IProgress<int> progress,
        CancellationToken token = default,
        long minExeBytes = DefaultMinExeBytes,
        bool requireCanonicalName = true)
    {
        ValidateTargetExecutable(currentExePath, requireCanonicalName);
        if (!release.Assets.TryGetValue(GitHubReleaseService.StudioAsset, out var assetUri))
            throw new InvalidOperationException("package");

        string? expectedZipSha256 = await releases.ResolveAssetSha256Async(release, GitHubReleaseService.StudioAsset, token).ConfigureAwait(false);
        if (!GitHubReleaseService.IsValidSha256(expectedZipSha256))
            throw new InvalidDataException("checksum");

        long? expectedSize = release.MetaFor(GitHubReleaseService.StudioAsset)?.Size;
        string safeVersion = new string(release.StudioVersion.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-').ToArray());
        if (string.IsNullOrEmpty(safeVersion)) safeVersion = "update";
        string stagingDir = Path.Combine(updatesRoot, $"{safeVersion}-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(stagingDir);
        string zipPath = Path.Combine(stagingDir, "package.zip");
        try
        {
            await releases.DownloadAssetToFileAsync(assetUri, zipPath, expectedSize, MaxPackageBytes, progress, token).ConfigureAwait(false);
            var staged = await Task.Run(
                () => PrepareFromArchive(zipPath, expectedZipSha256!, currentExePath, release.StudioVersion, stagingDir, expectedSize, minExeBytes),
                token).ConfigureAwait(false);
            progress.Report(100);
            return staged;
        }
        catch
        {
            TryDeleteDirectory(stagingDir);
            throw;
        }
    }

    public static string[] BuildApplyArguments(StagedStudioUpdate staged, int parentPid) =>
    [
        ApplyFlag,
        TargetFlag, staged.TargetExePath,
        ParentPidFlag, parentPid.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ExpectedSha256Flag, staged.ExpectedExeSha256,
        CleanupDirFlag, staged.StagingDirectory
    ];

    public static ApplyUpdateArgs? TryParseApplyArgs(string[] args)
    {
        if (args.Length == 0 || !args.Contains(ApplyFlag, StringComparer.Ordinal)) return null;
        string? target = ReadArg(args, TargetFlag);
        string? pidText = ReadArg(args, ParentPidFlag);
        string? sha = ReadArg(args, ExpectedSha256Flag);
        string? staging = ReadArg(args, CleanupDirFlag);
        if (string.IsNullOrWhiteSpace(target) || !Path.IsPathRooted(target)) return null;
        if (!int.TryParse(pidText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pid) || pid <= 0) return null;
        if (!GitHubReleaseService.IsValidSha256(sha)) return null;
        if (string.IsNullOrWhiteSpace(staging) || !Path.IsPathRooted(staging)) return null;
        return new ApplyUpdateArgs(Path.GetFullPath(target), pid, sha!.ToLowerInvariant(), Path.GetFullPath(staging));
    }

    public static string[] BuildCleanupArguments(string stagingDirectory, string backupExePath) =>
    [
        CleanupUpdateFlag, stagingDirectory,
        CleanupBackupFlag, backupExePath
    ];

    public static CleanupUpdateArgs? TryParseCleanupArgs(string[] args)
    {
        string? staging = ReadArg(args, CleanupUpdateFlag);
        string? backup = ReadArg(args, CleanupBackupFlag);
        if (string.IsNullOrWhiteSpace(staging) && string.IsNullOrWhiteSpace(backup)) return null;
        return new CleanupUpdateArgs(
            string.IsNullOrWhiteSpace(staging) ? null : Path.GetFullPath(staging),
            string.IsNullOrWhiteSpace(backup) ? null : Path.GetFullPath(backup));
    }

    private static string? ReadArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
                return args[i + 1];
        }
        return null;
    }

    /// <summary>
    /// Executes the atomic executable swap: verifies source hash, copies & verifies to target.new on the target volume,
    /// swaps target -> target.old and target.new -> target with bounded lock retries, and rolls back automatically on failure.
    /// </summary>
    public static ApplyUpdateResult ApplyUpdate(
        ApplyUpdateArgs args,
        string sourceExePath,
        Action<int, TimeSpan>? waitForParent = null,
        Action<string, string>? copyFile = null,
        Action<string, string>? moveFile = null,
        int maxLockRetries = 40,
        int retryDelayMs = 250)
    {
        string targetPath = Path.GetFullPath(args.TargetExePath);
        string backupPath = targetPath + ".old";
        string tempNewPath = targetPath + ".new";
        bool movedOriginalToBackup = false;

        try
        {
            if (string.IsNullOrWhiteSpace(sourceExePath) || !File.Exists(sourceExePath))
                throw new FileNotFoundException("Staged update executable is missing.", sourceExePath);

            string fullSource = Path.GetFullPath(sourceExePath);
            if (string.Equals(fullSource, targetPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Staging executable matches target path.");

            (waitForParent ?? DefaultWaitForParent)(args.ParentPid, TimeSpan.FromSeconds(20));

            string sourceHash = ComputeFileSha256(fullSource);
            if (!string.Equals(sourceHash, args.ExpectedExeSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Staged executable checksum mismatch.");

            string targetDir = Path.GetDirectoryName(targetPath)
                ?? throw new InvalidOperationException("Target executable directory is unavailable.");
            Directory.CreateDirectory(targetDir);

            // Stage & verify the new binary on the target volume BEFORE touching the existing executable.
            RetryIo(() => TryDeleteFileThrow(tempNewPath), maxLockRetries, retryDelayMs);
            (copyFile ?? DefaultCopyFile)(fullSource, tempNewPath);
            string copiedHash = ComputeFileSha256(tempNewPath);
            if (!string.Equals(copiedHash, args.ExpectedExeSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Copied executable failed SHA-256 verification.");

            var move = moveFile ?? DefaultMoveFile;
            RetryIo(() => TryDeleteFileThrow(backupPath), maxLockRetries, retryDelayMs);

            if (File.Exists(targetPath))
            {
                RetryIo(() => move(targetPath, backupPath), maxLockRetries, retryDelayMs);
                movedOriginalToBackup = true;
            }

            RetryIo(() => move(tempNewPath, targetPath), maxLockRetries, retryDelayMs);

            // Best-effort update sibling text docs alongside the executable.
            string? sourceDir = Path.GetDirectoryName(fullSource);
            if (!string.IsNullOrEmpty(sourceDir))
            {
                foreach (string doc in SiblingDocFiles)
                {
                    string srcDoc = Path.Combine(sourceDir, doc);
                    if (!File.Exists(srcDoc)) continue;
                    try { File.Copy(srcDoc, Path.Combine(targetDir, doc), overwrite: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }

            return new ApplyUpdateResult(true, false, null, backupPath);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempNewPath);
            bool rolledBack = false;
            if (movedOriginalToBackup && File.Exists(backupPath))
            {
                try
                {
                    if (File.Exists(targetPath)) File.Delete(targetPath);
                    File.Move(backupPath, targetPath);
                    rolledBack = true;
                }
                catch (Exception rbEx) when (rbEx is IOException or UnauthorizedAccessException)
                {
                    rolledBack = false;
                }
            }
            return new ApplyUpdateResult(false, rolledBack, ex.Message, backupPath);
        }
    }

    public static void CleanupAfterUpdate(
        CleanupUpdateArgs? args,
        string? currentExePath,
        string? updatesRoot,
        int retries = 10,
        int delayMs = 250)
    {
        string? fullCurrent = string.IsNullOrWhiteSpace(currentExePath) ? null : Path.GetFullPath(currentExePath);

        if (!string.IsNullOrWhiteSpace(args?.BackupExePath))
            TryDeleteFileWithRetry(args.BackupExePath, retries, delayMs);

        if (!string.IsNullOrEmpty(fullCurrent))
        {
            TryDeleteFileWithRetry(fullCurrent + ".old", retries, delayMs);
            TryDeleteFileWithRetry(fullCurrent + ".new", retries, delayMs);
        }

        if (!string.IsNullOrWhiteSpace(args?.StagingDirectory) && IsSafeChildDirectory(updatesRoot, args.StagingDirectory, fullCurrent))
            TryDeleteDirectoryWithRetry(args.StagingDirectory, retries, delayMs);

        // Opportunistically sweep abandoned update staging folders older than 10 minutes.
        if (!string.IsNullOrWhiteSpace(updatesRoot) && Directory.Exists(updatesRoot))
        {
            try
            {
                DateTime cutoff = DateTime.UtcNow.AddMinutes(-10);
                foreach (string dir in Directory.GetDirectories(updatesRoot))
                {
                    if (!IsSafeChildDirectory(updatesRoot, dir, fullCurrent)) continue;
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                        TryDeleteDirectory(dir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsSafeChildDirectory(string? updatesRoot, string candidate, string? currentExePath)
    {
        if (string.IsNullOrWhiteSpace(updatesRoot)) return false;
        string rootFull = Path.GetFullPath(updatesRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string candFull = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!candFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(currentExePath) && currentExePath.StartsWith(candFull, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    private static void DefaultWaitForParent(int parentPid, TimeSpan timeout)
    {
        try
        {
            using var proc = Process.GetProcessById(parentPid);
            proc.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Parent process already exited.
        }
    }

    private static void DefaultCopyFile(string source, string destination) => File.Copy(source, destination, overwrite: true);
    private static void DefaultMoveFile(string source, string destination) => File.Move(source, destination, overwrite: true);

    private static void RetryIo(Action action, int maxRetries, int delayMs)
    {
        int attempts = Math.Max(1, maxRetries);
        for (int i = 0; i < attempts; i++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < attempts - 1)
            {
                if (delayMs > 0) Thread.Sleep(delayMs);
            }
        }
    }

    private static void TryDeleteFileThrow(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void CleanupStagingDirectory(string? stagingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(stagingDirectory))
            TryDeleteDirectory(stagingDirectory);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteFileWithRetry(string path, int retries, int delayMs)
    {
        for (int i = 0; i < Math.Max(1, retries); i++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < retries - 1)
            {
                if (delayMs > 0) Thread.Sleep(delayMs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }

    private static void TryDeleteDirectoryWithRetry(string path, int retries, int delayMs)
    {
        for (int i = 0; i < Math.Max(1, retries); i++)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < retries - 1)
            {
                if (delayMs > 0) Thread.Sleep(delayMs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
