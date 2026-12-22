using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record GitHubRelease(string ModuleVersion, string StudioVersion, string ReleaseNotes, DateTimeOffset? PublishedAt,
    IReadOnlyDictionary<string, Uri> Assets)
{
    public Uri? For(string tfm, HeadsetProfile? headset = null) => Assets.GetValueOrDefault(GitHubReleaseService.AssetName(tfm, headset));
}

public sealed class GitHubReleaseService(HttpClient client)
{
    public const string Repo = "https://github.com/Dmao233/VRCFT-PicoSpacePro";
    public const string Latest = "https://api.github.com/repos/Dmao233/VRCFT-PicoSpacePro/releases/latest";
    public const string StudioAsset = "PspCalibrationStudio-win-x64.zip";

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

    public static readonly string[] Runtimes = ["net7.0", "net10.0"];
    public static string AssetName(string tfm, HeadsetProfile? headset = null) => Runtimes.Contains(tfm)
        ? $"{(headset ?? HeadsetProfile.PicoSpacePro).PackageName}-{tfm}.zip" : throw new ArgumentException(nameof(tfm));
    private static readonly HashSet<string> KnownAssets =
        [StudioAsset, .. HeadsetProfile.All.SelectMany(p => Runtimes.Select(tfm => AssetName(tfm, p)))];

    private static readonly Regex SemVer = new(
        @"^[vV]?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*))?(?:\+[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    public static bool ValidVersion(string text) => SemVer.Match(text) is { Success: true } m &&
        !m.Groups[4].Value.Split('.').Any(id => id.Length > 1 && id[0] == '0' && id.All(char.IsAsciiDigit));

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
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString() ?? "";
            if (!KnownAssets.Contains(name)) continue;
            string url = item.GetProperty("browser_download_url").GetString() ?? "";
            if (url == $"{Repo}/releases/download/{tag}/{name}") assets.Add(name, new Uri(url));
        }
        DateTimeOffset? published = DateTimeOffset.TryParse(Text("published_at"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date : null;
        return new(VersionFor("Module"), VersionFor("Studio"), CleanNotes(notes), published, assets);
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
}
