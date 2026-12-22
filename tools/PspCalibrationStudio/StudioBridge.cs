using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

internal sealed class StudioBridge : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private readonly IReadOnlyList<DataLocation> _locations = VrcftHostDetector.DataLocations(Roaming, Local);
    private readonly VrcftHostDetector _detector = new();
    private readonly CalibrationSessionController _capture = new();
    private readonly HttpClient _http = new();
    private readonly StudioStateService _state = new(Path.Combine(Roaming, "VRCFaceTracking"));
    private readonly SemaphoreSlim _gate = new(1);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly string _captures = Path.Combine(Local, "PspCalibrationStudio", "captures");
    private Window _window = null!;
    private CoreWebView2? _web;
    private int _index;
    private DataLocation Location => _locations[_index];
    private HostInfo? _host;
    private TelemetryFrame? _frame;
    private CalibrationPreview? _preview;
    private GitHubRelease? _release;
    private bool _ready;
    private bool _committing;
    private long _lastSent;
    public HealthSnapshot? Health { get; private set; }

    public void Attach(Window window, CoreWebView2 web)
    {
        _window = window;
        _web = web;
        window.Closing += (_, args) => args.Cancel = _committing;
        _timer.Tick += (_, _) =>
        {
            var frame = _frame = _capture.Tick();
            if (!_ready || window.WindowState == WindowState.Minimized) return;
            if (!frame.Active && !_capture.Recording && !frame.Tick.JustCompleted && Environment.TickCount64 - _lastSent < 200) return;
            _lastSent = Environment.TickCount64;
            Notify("telemetry", frame);
        };
        _timer.Start();
    }

    private void Post(object body) => _web?.PostWebMessageAsJson(JsonSerializer.Serialize(body, Json));
    private void Notify(string method, object data) => Post(new { jsonrpc = "2.0", method, @params = data });

    public async Task<HealthSnapshot> RefreshAsync(bool discover = true)
    {
        var location = Location;
        if (discover || _host == null) _host = await Task.Run(() => _detector.Discover(location));
        return Health = await Task.Run(() => DiagnosticsService.Inspect(location, _host, Roaming));
    }

    public string Report() => DiagnosticsService.Report(Health ?? throw new InvalidOperationException(), _frame?.Ports ?? []);

    private async Task CommitAsync(Action operation)
    {
        _committing = true;
        try { await Task.Run(operation); }
        finally { _committing = false; }
    }

    public async void Receive(string message)
    {
        int id = 0;
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (root.GetProperty("jsonrpc").GetString() != "2.0") return;
            id = root.GetProperty("id").GetInt32();
            string method = root.GetProperty("method").GetString()!;
            if (method == "close") { _window.Close(); return; }
            if (method == "minimize") { _window.WindowState = WindowState.Minimized; return; }
            if (method == "drag")
            {
                ReleaseCapture();
                SendMessage(new WindowInteropHelper(_window).Handle, 0xA1, 2, 0);
                return;
            }
            await _gate.WaitAsync();
            try
            {
                var result = await ExecuteAsync(method, root.GetProperty("params"));
                Post(new { jsonrpc = "2.0", id, result });
            }
            finally { _gate.Release(); }
        }
        catch (Exception ex)
        {
            string code = ex switch
            {
                HttpRequestException or TaskCanceledException => "offline",
                UnauthorizedAccessException => "access",
                InvalidOperationException { Message: "stream" or "changed" or "running" or "offline" or "host" or "profile" or "unlocked" or "mode" } => ex.Message,
                InvalidDataException { Message: "incomplete" or "flat" } => "incomplete",
                InvalidDataException or BadImageFormatException => "package",
                JsonException => "invalid",
                _ => "failed"
            };
            Post(new { jsonrpc = "2.0", id, error = new { code = -32000, message = code } });
        }
    }

    private async Task<object?> ExecuteAsync(string method, JsonElement args)
    {
        string Value(string key) => args.GetProperty(key).GetString()!;
        var releases = new GitHubReleaseService(_http);
        var installer = new ModuleInstallerService(Location.Root);
        var config = new LiveConfigService(Location.Root);
        var locker = new CalibrationLockService(config, Location.Root);
        // The live estimator belongs to this thread. Copy its fit before moving file and process work off it.
        Func<SnapshotChoice> Fit()
        {
            var (fit, live) = (_capture.SessionFit, _capture.Live);
            return () => locker.Choose(fit, live, VrcftHostDetector.IsRunning(), DateTime.UtcNow);
        }
        switch (method)
        {
            case "ready":
                _ready = true;
                using (var json = StudioController.Resource("Studio.module.json"))
                using (var meta = JsonDocument.Parse(json))
                using (var bundle = typeof(StudioBridge).Assembly.GetManifestResourceStream("Studio.net7.0.zip"))
                {
                    var state = _state.Read();
                    return new
                    {
                        studioState = state,
                        welcome = StudioStateService.Welcome(state, StudioStateService.HasInstallation(_locations), CalibrationConstants.StudioVersion),
                        version = CalibrationConstants.StudioVersion, stages = CalibrationConstants.CanonicalStages,
                        email = CalibrationConstants.SubmissionEmail,
                        bundled = bundle == null ? null : meta.RootElement.GetProperty("Version").GetString(),
                        locations = _locations.Select(l => l.Msix), index = _index, health = await RefreshAsync()
                    };
                }
            case "completeOnboarding": return await Task.Run(() => _state.CompleteOnboarding(CalibrationConstants.StudioVersion));
            case "acknowledgeRelease": return await Task.Run(() => _state.AcknowledgeRelease(CalibrationConstants.StudioVersion));
            case "location":
                int index = args.GetProperty("index").GetInt32();
                if (index < 0 || index >= _locations.Count || _capture.Recording) throw new ArgumentException();
                _index = index;
                _preview = null;
                return await RefreshAsync();
            case "status": return await RefreshAsync(args.TryGetProperty("discover", out var scan) && scan.GetBoolean());
            case "listen":
                _capture.Listen(args.GetProperty("enabled").GetBoolean());
                break;
            case "stop":
                await RefreshAsync();
                await VrcftHostDetector.StopAsync();
                _capture.Rebind();
                return await RefreshAsync(false);
            case "check":
                _release = await releases.CheckAsync() ?? throw new InvalidOperationException("offline");
                var installed = Health?.Module?.Version;
                return new
                {
                    _release.ModuleVersion, _release.StudioVersion, _release.ReleaseNotes, _release.PublishedAt,
                    net7 = _release.For("net7.0") != null, net10 = _release.For("net10.0") != null,
                    moduleUpdate = installed == null || GitHubReleaseService.Compare(_release.ModuleVersion, installed) > 0,
                    studioUpdate = _release.Assets.ContainsKey(GitHubReleaseService.StudioAsset)
                        && GitHubReleaseService.Compare(_release.StudioVersion, CalibrationConstants.StudioVersion) > 0
                };
            case "studio":
                StudioController.Open(_release!.Assets[GitHubReleaseService.StudioAsset].AbsoluteUri);
                break;
            case "repair":
                await Task.Run(() => ModuleInstallerService.InspectConnect(Roaming, true));
                return await RefreshAsync(false);
            case "install":
            case "rollback":
                if (VrcftHostDetector.IsRunning()) throw new InvalidOperationException("running");
                if (method == "rollback") await CommitAsync(installer.Rollback);
                else
                {
                    var previous = _host?.Tfm;
                    await RefreshAsync();
                    string tfm = Value("tfm");
                    if (previous != _host?.Tfm) throw new InvalidOperationException("host");
                    if (tfm is not ("net10.0" or "net7.0") || (_host?.Tfm != null && _host.Tfm != tfm))
                        throw new InvalidOperationException("host");
                    string source = Value("source");
                    using Stream? archive = source switch
                    {
                        "bundle" => StudioController.Resource($"Studio.{tfm}.zip"),
                        "local" => SelectArchive(),
                        "online" => await releases.DownloadAsync(_release!, tfm, new Progress<int>(n => Notify("progress", n))),
                        _ => throw new ArgumentException()
                    };
                    if (archive == null) return null;
                    if (VrcftHostDetector.IsRunning()) throw new InvalidOperationException("running");
                    await CommitAsync(() => installer.Install(archive, tfm, source == "online" ? _release!.ModuleVersion : null));
                }
                return await RefreshAsync(false);
            case "start": _capture.Start(); _preview = null; break;
            case "redo": _capture.Redo(); break;
            case "cancel": _capture.Cancel(); _preview = null; break;
            case "preview":
                var stages = _capture.Snapshot();
                return _preview = await Task.Run(() => new PersonalCalibrationService(config).Preview(stages));
            case "apply":
                await CommitAsync(() => new PersonalCalibrationService(config).Apply(_preview ?? throw new InvalidOperationException()));
                _preview = null;
                return await RefreshAsync(false);
            case "export":
                var records = _capture.Snapshot();
                var export = await Task.Run(() => CaptureExporter.Export(_captures, records));
                StudioController.Open(_captures);
                return Path.GetFileName(export.ZipPath);
            case "email": Clipboard.SetText(CalibrationConstants.SubmissionEmail); break;
            case "report": await RefreshAsync(false); Clipboard.SetText(Report()); break;
            case "folder": Directory.CreateDirectory(Location.Root); StudioController.Open(Location.Root); break;
            case "config": return config.Effective();
            case "tune": await CommitAsync(() => config.Tune(Value("path"), args.GetProperty("value"))); break;
            case "preset":
                await CommitAsync(() => config.SelectPreset(Value("name")));
                _capture.ResetSession();
                return config.Effective();
            case "recenter":
                await CommitAsync(config.Recenter);
                _capture.ResetSession(recenter: true);
                return config.Effective();
            case "calibrationStatus": return (await Task.Run(Fit())).Status;
            case "lockCalibration":
                LockResult? saved = null;
                var choose = Fit();
                await CommitAsync(() => saved = locker.Lock(choose()));
                return new { config = config.Effective(), saved!.Eye, saved.Face, saved.Source };
            case "restore": await CommitAsync(config.Restore); return config.Effective();
            default: throw new ArgumentException();
        }
        return true;
    }

    private Stream? SelectArchive()
    {
        var dialog = new OpenFileDialog { Filter = "ZIP (*.zip)|*.zip", CheckFileExists = true };
        return dialog.ShowDialog(_window) == true ? dialog.OpenFile() : null;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    public void Dispose()
    {
        _web = null;
        _timer.Stop();
        _capture.Dispose();
        _http.Dispose();
    }
}
