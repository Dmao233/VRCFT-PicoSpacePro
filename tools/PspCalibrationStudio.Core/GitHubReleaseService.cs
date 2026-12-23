using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record ReleaseAssetMeta(Uri Url, long? Size, string? Sha256);

public sealed record GitHubRelease(
    string ModuleVersion,
    string StudioVersion,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    IReadOnlyDictionary<string, Uri> Assets,
    IReadOnlyDictionary<string, ReleaseAssetMeta>? AssetMetadata = null)
{
    public Uri? For(string tfm, HeadsetProfile? headset = null) => Assets.GetValueOrDefault(GitHubReleaseService.AssetName(tfm, headset));
    public ReleaseAssetMeta? MetaFor(string assetName) => AssetMetadata?.GetValueOrDefault(assetName);
}

public sealed class GitHubReleaseService(HttpClient client)
{
    public const string Repo = "https://github.com/Dmao233/VRCFT-PicoSpacePro";
    public const string Latest = "https://api.github.com/repos/Dmao233/VRCFT-PicoSpacePro/releases/latest";
    public const string StudioAsset = "PspCalibrationStudio-win-x64.zip";
    public const string ChecksumsAsset = "SHA256SUMS.txt";
    private const int MaxChecksumsBytes = 64 * 1024;

    /// <summary>Strictly validates that an external repository URL targets the official GitHub repo over HTTPS.</summary>
    public static bool IsAllowedRepoUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && string.Equals(uri.AbsolutePath.TrimEnd('/'), "/Dmao233/VRCFT-PicoSpacePro", StringComparison.Ordinal);

    public static Uri ValidateRepoUrl(string? url) =>
        IsAllowedRepoUrl(url) ? new Uri(url!, UriKind.Absolute) : throw new ArgumentException("Disallowed external URL.", nameof(url));

    /// <summary>Validates that an asset download URI targets the official repository release download path over HTTPS.</summary>
    public static bool IsAllowedAssetUrl(Uri? uri) =>
        uri != null
        && uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.AbsolutePath.StartsWith("/Dmao233/VRCFT-PicoSpacePro/releases/download/", StringComparison.Ordinal);

    public static readonly string[] Runtimes = ["net7.0", "net10.0"];
    public static string AssetName(string tfm, HeadsetProfile? headset = null) => Runtimes.Contains(tfm)
        ? $"{(headset ?? HeadsetProfile.PicoSpacePro).PackageName}-{tfm}.zip" : throw new ArgumentException(nameof(tfm));
    private static readonly HashSet<string> KnownAssets =
        [StudioAsset, ChecksumsAsset, .. HeadsetProfile.All.SelectMany(p => Runtimes.Select(tfm => AssetName(tfm, p)))];

    private static readonly Regex SemVer = new(
        @"^[vV]?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*))?(?:\+[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Hex64 = new(@"^[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool ValidVersion(string text) => SemVer.Match(text) is { Success: true } m &&
        !m.Groups[4].Value.Split('.').Any(id => id.Length > 1 && id[0] == '0' && id.All(char.IsAsciiDigit));

    public static bool IsValidSha256(string? hex) => !string.IsNullOrEmpty(hex) && Hex64.IsMatch(hex);

    public static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        string trimmed = digest.Trim();
        if (!trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
        string hex = trimmed["sha256:".Length..].Trim();
        return IsValidSha256(hex) ? hex.ToLowerInvariant() : null;
    }

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(content)) return map;
        foreach (string rawLine in content.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int split = line.IndexOfAny([' ', '\t']);
            if (split <= 0) continue;
            string hash = line[..split].Trim();
            if (!IsValidSha256(hash)) continue;
            string name = line[split..].TrimStart(' ', '\t');
            if (name.StartsWith('*')) name = name[1..];
            if (name.StartsWith("./", StringComparison.Ordinal)) name = name[2..];
            if (name.Length == 0 || name.Contains('/') || name.Contains('\\')) continue;
            map[name] = hash.ToLowerInvariant();
        }
        return map;
    }

    public static int Compare(string left, string right)
    {
        if (!ValidVersion(left) || !ValidVersion(right)) throw new FormatException();
        var a = SemVer.Match(left).Groups;
        var b = SemVer.Match(right).Groups;
        static int Numeric(string x, string y) => x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
        for (int i = 1; i <= 3; i++)
        {
            int n = Numeric(a[i].Value, b[i].Value);
            if (n != 0) return n;
        }
        if (!a[4].Success || !b[4].Success) return b[4].Success.CompareTo(a[4].Success);
        var preA = a[4].Value.Split('.');
        var preB = b[4].Value.Split('.');
        foreach (var (x, y) in preA.Zip(preB))
        {
            bool nx = x.All(char.IsAsciiDigit), ny = y.All(char.IsAsciiDigit);
            int diff = nx && ny ? Numeric(x, y) : nx != ny ? ny.CompareTo(nx) : string.CompareOrdinal(x, y);
            if (diff != 0) return diff;
        }
        return preA.Length.CompareTo(preB.Length);
    }

    public static GitHubRelease Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!ValidVersion(tag)) throw new FormatException();
        string? Text(string name) => root.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() : null;
        string notes = Text("body") ?? "";
        string VersionFor(string component)
        {
            string version = Regex.Match(notes, $@"(?im)^\s*{component}\s*[:=]\s*[vV]?([\w.+-]+)\s*$").Groups[1].Value;
            return ValidVersion(version) ? version : tag.TrimStart('v', 'V');
        }
        var assets = new Dictionary<string, Uri>();
        var metadata = new Dictionary<string, ReleaseAssetMeta>();
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString() ?? "";
            if (!KnownAssets.Contains(name)) continue;
            string url = item.GetProperty("browser_download_url").GetString() ?? "";
            if (url != $"{Repo}/releases/download/{tag}/{name}") continue;
            var uri = new Uri(url);
            assets.Add(name, uri);
            long? size = item.TryGetProperty("size", out var sizeNode) && sizeNode.ValueKind == JsonValueKind.Number
                && sizeNode.TryGetInt64(out long bytes) && bytes > 0 ? bytes : null;
            string? digest = item.TryGetProperty("digest", out var digestNode) && digestNode.ValueKind == JsonValueKind.String
                ? ParseSha256Digest(digestNode.GetString()) : null;
            metadata.Add(name, new ReleaseAssetMeta(uri, size, digest));
        }
        DateTimeOffset? published = DateTimeOffset.TryParse(Text("published_at"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date : null;
        return new(VersionFor("Module"), VersionFor("Studio"), CleanNotes(notes), published, assets, metadata);
    }

    private const int MaxNotes = 24_000;

    /// <summary>
    /// Bounds the published text and drops what a plain-text reader cannot show: HTML comments and tags,
    /// control characters and bidirectional overrides. Studio still renders the result as text only.
    /// </summary>
    public static string CleanNotes(string markdown)
    {
        string text = markdown.Length > MaxNotes * 2 ? markdown[..(MaxNotes * 2)] : markdown;
        text = text.ReplaceLineEndings("\n");
        text = Regex.Replace(text, @"<!--.*?(?:-->|\z)", "", RegexOptions.Singleline);
        text = Regex.Replace(text, @"</?(?:a|b|br|center|code|details|div|em|h[1-6]|hr|i|iframe|img|kbd|li|ol|p|script|span|strong|style|sub|summary|sup|svg|table|tbody|td|th|thead|tr|ul|video)\b[^<>\n]*>",
            "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[\p{Cc}\u200E\u200F\u202A-\u202E\u2066-\u2069-[\n\t]]", "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        if (text.Length <= MaxNotes) return text;
        int end = text.LastIndexOf('\n', MaxNotes);
        return text[..(end > 0 ? end : MaxNotes)].TrimEnd() + "\n\n…";
    }

    private static HttpRequestMessage Request(Uri uri)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PspCalibrationStudio", CalibrationConstants.StudioVersion));
        return request;
    }

    public async Task<GitHubRelease?> CheckAsync(CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var request = Request(new Uri(Latest));
        try
        {
            using var response = await client.SendAsync(request, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or FormatException
            or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    /// <summary>
    /// Resolves the expected SHA-256 hex digest for a release asset. Prefers GitHub API's asset digest,
    /// falling back to the release's SHA256SUMS.txt when present.
    /// </summary>
    public async Task<string?> ResolveAssetSha256Async(GitHubRelease release, string assetName, CancellationToken token = default)
    {
        string? fromMeta = release.MetaFor(assetName)?.Sha256;
        if (IsValidSha256(fromMeta)) return fromMeta;
        if (!release.Assets.TryGetValue(ChecksumsAsset, out var sumsUri) || !IsAllowedAssetUrl(sumsUri)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var request = Request(sumsUri);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxChecksumsBytes) throw new InvalidDataException("checksum");
            buffer.Write(chunk, 0, read);
        }
        string text = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
        return ParseSha256Sums(text).GetValueOrDefault(assetName);
    }

    public async Task<MemoryStream> DownloadAsync(GitHubRelease release, string tfm, IProgress<int> progress,
        HeadsetProfile? headset = null, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var request = Request(release.For(tfm, headset) ?? throw new InvalidOperationException());
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var output = new MemoryStream();
        var length = response.Content.Headers.ContentLength;
        var buffer = new byte[65536];
        progress.Report(0);
        int count;
        while ((count = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (output.Length + count > 32_000_000) throw new InvalidDataException();
            output.Write(buffer, 0, count);
            if (length > 0) progress.Report((int)Math.Min(99, output.Length * 100 / length.Value));
        }
        if (length != null && output.Length != length) throw new InvalidDataException();
        progress.Report(100);
        output.Position = 0;
        return output;
    }

    public async Task DownloadAssetToFileAsync(Uri uri, string destinationPath, long? expectedSize, long maxBytes,
        IProgress<int> progress, CancellationToken token = default)
    {
        if (!IsAllowedAssetUrl(uri)) throw new InvalidDataException("package");
        if (expectedSize.HasValue && (expectedSize.Value <= 0 || expectedSize.Value > maxBytes))
            throw new InvalidDataException("package");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(180));
        using var request = Request(uri);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? headerLength = response.Content.Headers.ContentLength;
        if (headerLength.HasValue && headerLength.Value > maxBytes) throw new InvalidDataException("package");
        if (expectedSize.HasValue && headerLength.HasValue && headerLength.Value != expectedSize.Value)
            throw new InvalidDataException("package");
        long? totalLength = headerLength ?? expectedSize;

        string? parent = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        var buffer = new byte[65536];
        long written = 0;
        int lastReported = -1;
        void Report(int pct)
        {
            if (pct != lastReported)
            {
                lastReported = pct;
                progress.Report(pct);
            }
        }
        Report(0);
        int count;
        while ((count = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (written + count > maxBytes) throw new InvalidDataException("package");
            await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
            written += count;
            if (totalLength > 0) Report((int)Math.Min(95, written * 95 / totalLength.Value));
        }
        if (headerLength.HasValue && written != headerLength.Value) throw new InvalidDataException("package");
        if (expectedSize.HasValue && written != expectedSize.Value) throw new InvalidDataException("package");
        await output.FlushAsync(timeout.Token).ConfigureAwait(false);
        Report(95);
    }
}
