using System.Diagnostics;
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
using VRCFT.PicoSpacePro.Configuration;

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
    private HeadsetProfile _headset;
    private DataLocation Location => _locations[_index];
    private HostInfo? _host;
    private TelemetryFrame? _frame;
    private CalibrationPreview? _preview;
    private GitHubRelease? _release;
    private bool _ready;
    private bool _launchRecorded;
    private bool _committing;
    private long _lastSent;
    public HealthSnapshot? Health { get; private set; }

    public StudioBridge()
    {
        _index = VrcftHostDetector.SelectPreferredDataLocationIndex(_locations);
        _headset = HeadsetProfile.For(_state.Read()?.Headset ?? Headset.PicoSpacePro);
        _capture.SelectHeadset(_headset);
    }

    public string Title => _headset.DisplayName + " Studio";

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
        var headset = _headset;
        if (discover || _host == null) _host = await Task.Run(() => _detector.Discover(location));
        return Health = await Task.Run(() => DiagnosticsService.Inspect(location, _host, Roaming, headset));
    }

    public string Report() => DiagnosticsService.Report(Health ?? throw new InvalidOperationException(), _frame?.Ports ?? [],
        _capture.GetPortDiagnostics());

    /// <summary>The checked release from the point of view of the selected headset.</summary>
    private object? ReleaseView()
    {
        if (_release == null) return null;
        var installed = Health?.Module?.Version;
        return new
        {
            _release.ModuleVersion, _release.StudioVersion, _release.ReleaseNotes, _release.PublishedAt,
            net7 = _release.For("net7.0", _headset) != null, net10 = _release.For("net10.0", _headset) != null,
            moduleUpdate = installed == null || GitHubReleaseService.Compare(_release.ModuleVersion, installed) > 0,
            studioUpdate = _release.Assets.ContainsKey(GitHubReleaseService.StudioAsset)
                && GitHubReleaseService.Compare(_release.StudioVersion, CalibrationConstants.StudioVersion) > 0
        };
    }

    private static string? BundledVersion(HeadsetProfile headset)
    {
        var assembly = typeof(StudioBridge).Assembly;
        if (GitHubReleaseService.Runtimes.Any(tfm => assembly.GetManifestResourceInfo($"Studio.{headset.Id}.{tfm}.zip") == null)) return null;
        using var json = StudioController.Resource($"Studio.{headset.Id}.module.json");
        using var meta = JsonDocument.Parse(json);
        return meta.RootElement.GetProperty("Version").GetString();
    }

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
                InvalidOperationException { Message: "stream" or "changed" or "running" or "offline" or "host" or "profile" or "unlocked" or "mode" or "recording" or "connect_running" or "readonly" or "package" } => ex.Message,
                InvalidDataException { Message: "incomplete" or "flat" } => "incomplete",
                InvalidDataException { Message: "checksum" or "cet" } => ex.Message,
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
        var installer = new ModuleInstallerService(Location.Root, _headset);
        var config = new LiveConfigService(Location.Root, _headset);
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
                StudioState? state;
                if (!_launchRecorded)
                {
                    _launchRecorded = true;
                    try { state = await Task.Run(_state.RecordLaunch); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { state = _state.Read(); }
                }
                else state = _state.Read();
                return new
                {
                    studioState = state,
                    welcome = StudioStateService.Welcome(state, StudioStateService.HasInstallation(_locations), CalibrationConstants.StudioVersion),
                    version = CalibrationConstants.StudioVersion, stages = CalibrationConstants.CanonicalStages,
                    email = CalibrationConstants.SubmissionEmail,
                    headsets = HeadsetProfile.All.Select(p => new
                    {
                        id = p.Id, name = p.DisplayName, configFile = p.ConfigFileName, bundled = BundledVersion(p)
                    }),
                    locations = _locations.Select(l => l.Msix), index = _index, health = await RefreshAsync()
                };
            case "headset":
                var next = HeadsetProfile.All.Single(p => p.Id == Value("id"));
                if (_capture.Recording) throw new InvalidOperationException("recording");
                // Remember it first. If that fails, the switch does not happen halfway.
                await Task.Run(() => _state.SelectHeadset(next.Headset));
                _capture.SelectHeadset(next);
                _headset = next;
                _preview = null;
                _window.Title = Title;
                await RefreshAsync(false);
                return new { health = Health, release = ReleaseView() };
            case "completeOnboarding": return await Task.Run(() => _state.CompleteOnboarding(CalibrationConstants.StudioVersion));
            case "acknowledgeRelease": return await Task.Run(() => _state.AcknowledgeRelease(CalibrationConstants.StudioVersion));
            case "dismissStar": return await Task.Run(_state.DismissStarPrompt);
            case "openStar":
                StudioState? starred = null;
                try { starred = await Task.Run(_state.MarkStarClicked); }
                finally { StudioController.OpenRepo(GitHubReleaseService.Repo); }
                return starred;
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
                return ReleaseView();
            case "studio":
                StudioController.Open(_release!.Assets[GitHubReleaseService.StudioAsset].AbsoluteUri);
                break;
            case "updateStudio":
                if (_capture.Recording) throw new InvalidOperationException("recording");
                if (_release == null || !_release.Assets.ContainsKey(GitHubReleaseService.StudioAsset))
                    throw new InvalidOperationException("package");
                var staged = await StudioSelfUpdateService.DownloadAndStageAsync(
                    releases,
                    _release,
                    Environment.ProcessPath ?? "",
                    StudioSelfUpdateService.DefaultUpdatesDirectory,
                    new Progress<int>(n => Notify("progress", n)));
                StartSelfUpdateAndExit(staged);
                break;
            case "repair":
                // Closing PICO Connect interrupts streaming, so only do it when the user chose to.
                bool stopRunning = args.TryGetProperty("stopRunning", out var stop) && stop.GetBoolean();
                await Task.Run(() => ModuleInstallerService.RepairConnect(Roaming, _headset, stopRunning));
                return await RefreshAsync(false);
            case "install":
            case "keepOnly":
            case "rollback":
                if (VrcftHostDetector.IsRunning()) throw new InvalidOperationException("running");
                if (method == "rollback") await CommitAsync(installer.Rollback);
                else if (method == "keepOnly") await CommitAsync(installer.KeepOnly);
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
                        "bundle" => StudioController.Resource($"Studio.{_headset.Id}.{tfm}.zip"),
                        "local" => SelectArchive(),
                        "online" => await releases.DownloadAsync(_release!, tfm, new Progress<int>(n => Notify("progress", n)), _headset),
                        _ => throw new ArgumentException()
                    };
                    if (archive == null) return null;
                    if (VrcftHostDetector.IsRunning()) throw new InvalidOperationException("running");
                    await CommitAsync(() => installer.Install(archive, tfm, source == "online" ? _release!.ModuleVersion : null));
                }
                return await RefreshAsync(false);
            case "start": _capture.Start(); _preview = null; break;
            case "redo": _capture.Redo(); break;
            case "confirmNeutral": _capture.ConfirmNeutral(); break;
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
                var headset = _headset;
                var export = await Task.Run(() => CaptureExporter.Export(_captures, records, headset));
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

    private void StartSelfUpdateAndExit(StagedStudioUpdate staged)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = staged.StagedExePath,
                WorkingDirectory = staged.StagingDirectory,
                UseShellExecute = false
            };
            foreach (string arg in StudioSelfUpdateService.BuildApplyArguments(staged, Environment.ProcessId))
                startInfo.ArgumentList.Add(arg);
            using var helper = Process.Start(startInfo) ?? throw new InvalidOperationException("failed");
            if (helper.WaitForExit(150) && helper.ExitCode != 0)
                throw new InvalidOperationException("failed");
        }
        catch
        {
            StudioSelfUpdateService.CleanupStagingDirectory(staged.StagingDirectory);
            throw;
        }
        _committing = false;
        _ = Task.Delay(250).ContinueWith(_ =>
            _window.Dispatcher.InvokeAsync(() => _window.Close(), DispatcherPriority.Background),
            TaskScheduler.Default);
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
