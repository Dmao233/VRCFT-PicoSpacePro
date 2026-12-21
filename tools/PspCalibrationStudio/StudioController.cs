using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

internal sealed class StudioController
{
    private static readonly string[] VrcftProcessNames = ["VRCFaceTracking", "VRCFaceTracking.ModuleProcess"];

    private static readonly SolidColorBrush BrushSky = CreateFrozenBrush(0x38, 0xBD, 0xF8);
    private static readonly SolidColorBrush BrushEmerald = CreateFrozenBrush(0x34, 0xD3, 0x99);
    private static readonly SolidColorBrush BrushAmber = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush BrushDanger = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush BrushSlate = CreateFrozenBrush(0x33, 0x41, 0x55);

    private readonly Window _window;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private readonly CalibrationEngine _engine = new();
    private readonly UdpTelemetryListener _listener;
    private readonly DispatcherTimer _uiTimer;
    private readonly string _capturesDir;

    private readonly Image _brandLogoImage;
    private readonly TextBlock _versionBadgeText;
    private readonly Button _btnStopVrcft;
    private readonly Border _statusPillBorder;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusPillText;
    private readonly TextBlock _eyeTelemetrySummaryText;
    private readonly TextBlock _portHintText;
    private readonly TextBlock _packetStatsText;

    // 2D Eye Visualizer elements
    private readonly Ellipse _leftIrisGlow;
    private readonly Ellipse _leftPupilDot;
    private readonly Ellipse _leftSpecDot;
    private readonly Rectangle _leftUpperLid;
    private readonly Rectangle _leftLowerLid;
    private readonly Ellipse _rightIrisGlow;
    private readonly Ellipse _rightPupilDot;
    private readonly Ellipse _rightSpecDot;
    private readonly Rectangle _rightUpperLid;
    private readonly Rectangle _rightLowerLid;
    private readonly TextBlock _leftEyeReadoutText;
    private readonly TextBlock _rightEyeReadoutText;

    // 8-Channel Bars
    private readonly ProgressBar _barEyeBlink;
    private readonly TextBlock _valEyeBlink;
    private readonly ProgressBar _barEyeLookUd;
    private readonly TextBlock _valEyeLookUd;
    private readonly ProgressBar _barEyeLookLr;
    private readonly TextBlock _valEyeLookLr;
    private readonly ProgressBar _barJawOpen;
    private readonly TextBlock _valJawOpen;
    private readonly ProgressBar _barMouthSmile;
    private readonly TextBlock _valMouthSmile;
    private readonly ProgressBar _barMouthPucker;
    private readonly TextBlock _valMouthPucker;
    private readonly ProgressBar _barCheekPuff;
    private readonly TextBlock _valCheekPuff;
    private readonly ProgressBar _barTongueOut;
    private readonly TextBlock _valTongueOut;

    // Capture Card & Completion Card
    private readonly Grid _captureCardPanel;
    private readonly Border _phaseBadgeBorder;
    private readonly TextBlock _phaseBadgeText;
    private readonly TextBlock _stepIndicatorText;
    private readonly TextBlock _countdownText;
    private readonly TextBlock _stageTitleText;
    private readonly TextBlock _stageTipText;
    private readonly ProgressBar _stageProgressBar;
    private readonly ProgressBar _overallProgressBar;
    private readonly TextBox _userNoteBox;
    private readonly TextBlock _userNotePlaceholder;
    private readonly Button _btnStartCapture;
    private readonly Button _btnRedoStep;
    private readonly Button _btnCancelCapture;

    private readonly Grid _completionCardPanel;
    private readonly TextBlock _completionStatsText;
    private readonly TextBlock _completionZipPathText;
    private readonly Button _btnOpenFolder;
    private readonly Button _btnCopyEmail;
    private readonly Button _btnRecordAgain;

    private double _lastMaintenanceMono = -10.0;
    private string _lastZipPath = string.Empty;

    public StudioController()
    {
        _window = LoadMainWindow();
        _capturesDir = System.IO.Path.Combine(AppContext.BaseDirectory, "captures");
        _listener = new UdpTelemetryListener(_stopwatch);

        // Bind named controls
        _brandLogoImage = Require<Image>("BrandLogoImage");
        _versionBadgeText = Require<TextBlock>("VersionBadgeText");
        _btnStopVrcft = Require<Button>("BtnStopVrcft");
        _statusPillBorder = Require<Border>("StatusPillBorder");
        _statusDot = Require<Ellipse>("StatusDot");
        _statusPillText = Require<TextBlock>("StatusPillText");
        _eyeTelemetrySummaryText = Require<TextBlock>("EyeTelemetrySummaryText");
        _portHintText = Require<TextBlock>("PortHintText");
        _packetStatsText = Require<TextBlock>("PacketStatsText");

        _leftIrisGlow = Require<Ellipse>("LeftIrisGlow");
        _leftPupilDot = Require<Ellipse>("LeftPupilDot");
        _leftSpecDot = Require<Ellipse>("LeftSpecDot");
        _leftUpperLid = Require<Rectangle>("LeftUpperLid");
        _leftLowerLid = Require<Rectangle>("LeftLowerLid");
        _rightIrisGlow = Require<Ellipse>("RightIrisGlow");
        _rightPupilDot = Require<Ellipse>("RightPupilDot");
        _rightSpecDot = Require<Ellipse>("RightSpecDot");
        _rightUpperLid = Require<Rectangle>("RightUpperLid");
        _rightLowerLid = Require<Rectangle>("RightLowerLid");
        _leftEyeReadoutText = Require<TextBlock>("LeftEyeReadoutText");
        _rightEyeReadoutText = Require<TextBlock>("RightEyeReadoutText");

        _barEyeBlink = Require<ProgressBar>("BarEyeBlink");
        _valEyeBlink = Require<TextBlock>("ValEyeBlink");
        _barEyeLookUd = Require<ProgressBar>("BarEyeLookUD");
        _valEyeLookUd = Require<TextBlock>("ValEyeLookUD");
        _barEyeLookLr = Require<ProgressBar>("BarEyeLookLR");
        _valEyeLookLr = Require<TextBlock>("ValEyeLookLR");
        _barJawOpen = Require<ProgressBar>("BarJawOpen");
        _valJawOpen = Require<TextBlock>("ValJawOpen");
        _barMouthSmile = Require<ProgressBar>("BarMouthSmile");
        _valMouthSmile = Require<TextBlock>("ValMouthSmile");
        _barMouthPucker = Require<ProgressBar>("BarMouthPucker");
        _valMouthPucker = Require<TextBlock>("ValMouthPucker");
        _barCheekPuff = Require<ProgressBar>("BarCheekPuff");
        _valCheekPuff = Require<TextBlock>("ValCheekPuff");
        _barTongueOut = Require<ProgressBar>("BarTongueOut");
        _valTongueOut = Require<TextBlock>("ValTongueOut");

        _captureCardPanel = Require<Grid>("CaptureCardPanel");
        _phaseBadgeBorder = Require<Border>("PhaseBadgeBorder");
        _phaseBadgeText = Require<TextBlock>("PhaseBadgeText");
        _stepIndicatorText = Require<TextBlock>("StepIndicatorText");
        _countdownText = Require<TextBlock>("CountdownText");
        _stageTitleText = Require<TextBlock>("StageTitleText");
        _stageTipText = Require<TextBlock>("StageTipText");
        _stageProgressBar = Require<ProgressBar>("StageProgressBar");
        _overallProgressBar = Require<ProgressBar>("OverallProgressBar");
        _userNoteBox = Require<TextBox>("UserNoteBox");
        _userNotePlaceholder = Require<TextBlock>("UserNotePlaceholder");
        _btnStartCapture = Require<Button>("BtnStartCapture");
        _btnRedoStep = Require<Button>("BtnRedoStep");
        _btnCancelCapture = Require<Button>("BtnCancelCapture");

        _completionCardPanel = Require<Grid>("CompletionCardPanel");
        _completionStatsText = Require<TextBlock>("CompletionStatsText");
        _completionZipPathText = Require<TextBlock>("CompletionZipPathText");
        _btnOpenFolder = Require<Button>("BtnOpenFolder");
        _btnCopyEmail = Require<Button>("BtnCopyEmail");
        _btnRecordAgain = Require<Button>("BtnRecordAgain");

        _versionBadgeText.Text = $"v{CalibrationConstants.StudioVersion}";
        LoadEmbeddedIcons();
        WireEvents();

        _listener.TryBindMissingPorts();

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 Hz smooth UI updates
        };
        _uiTimer.Tick += OnUiTimerTick;
        _uiTimer.Start();
    }

    public Window MainWindow => _window;

    private static Window LoadMainWindow()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        using Stream stream = asm.GetManifestResourceStream("PspCalibrationStudio.UI.MainWindow.xaml")
            ?? throw new InvalidOperationException("Embedded MainWindow.xaml resource not found.");
        using var reader = new StreamReader(stream);
        string xaml = reader.ReadToEnd();
        return (Window)XamlReader.Parse(xaml);
    }

    private T Require<T>(string name) where T : class
    {
        return _window.FindName(name) as T
            ?? throw new InvalidOperationException($"WPF control '{name}' not found in MainWindow.xaml.");
    }

    private void LoadEmbeddedIcons()
    {
        try
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using Stream? pngStream = asm.GetManifestResourceStream("PspCalibrationStudio.Assets.app_icon_512.png");
            if (pngStream is not null)
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = pngStream;
                bmp.EndInit();
                bmp.Freeze();
                _brandLogoImage.Source = bmp;
                _window.Icon = bmp;
            }
        }
        catch
        {
            // Non-fatal: Win32 ApplicationIcon still provides taskbar/exe icon
        }
    }

    private void WireEvents()
    {
        _window.Closed += (_, _) =>
        {
            _uiTimer.Stop();
            _listener.Dispose();
        };

        _userNoteBox.TextChanged += (_, _) =>
        {
            _userNotePlaceholder.Visibility = string.IsNullOrEmpty(_userNoteBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        _btnStopVrcft.Click += (_, _) => StopVrcftProcessesAndRebind();

        _btnStartCapture.Click += (_, _) =>
        {
            double now = _stopwatch.Elapsed.TotalSeconds;
            if (!_engine.IsStreamActive(now))
            {
                MessageBoxResult res = MessageBox.Show(
                    _window,
                    "当前尚未收到 PICO Connect 面捕数据包。\n请确认已连接 PICO Space Pro 并启动 SteamVR（若 VRCFT 正在运行，请先点击右上角“关闭 VRCFT”）。\n\nNo live UDP stream detected yet. Start anyway?",
                    "PICO Space Pro Calibration Studio",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (res != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            _completionCardPanel.Visibility = Visibility.Collapsed;
            _captureCardPanel.Visibility = Visibility.Visible;
            _engine.StartCapture(now);
            UpdateCaptureControlsState();
        };

        _btnRedoStep.Click += (_, _) =>
        {
            _engine.RedoCurrentStage(_stopwatch.Elapsed.TotalSeconds);
            UpdateCaptureControlsState();
        };

        _btnCancelCapture.Click += (_, _) =>
        {
            _engine.CancelCapture();
            ResetCaptureUiToIdle();
        };

        _btnOpenFolder.Click += (_, _) =>
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastZipPath) && File.Exists(_lastZipPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{_lastZipPath}\"",
                        UseShellExecute = true
                    });
                }
                else if (Directory.Exists(_capturesDir))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{_capturesDir}\"",
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, $"无法打开文件夹 / Failed to open folder:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        _btnCopyEmail.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(CalibrationConstants.SubmissionEmail);
                _btnCopyEmail.Content = "已复制邮箱 / Copied!";
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, $"复制失败 / Copy failed:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        _btnRecordAgain.Click += (_, _) =>
        {
            _engine.ResetToIdle();
            _completionCardPanel.Visibility = Visibility.Collapsed;
            _captureCardPanel.Visibility = Visibility.Visible;
            _btnCopyEmail.Content = $"复制投稿邮箱 / Copy {CalibrationConstants.SubmissionEmail}";
            ResetCaptureUiToIdle();
        };
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        double now = _stopwatch.Elapsed.TotalSeconds;

        // 1. Drain all queued UDP packets
        while (_listener.TryDequeue(out CalibrationPacketRecord? rec))
        {
            if (rec is not null)
            {
                _engine.IngestLivePacket(rec);
            }
        }

        // 2. Every 1.0s: check VRCFT processes + auto-rebind UDP 29765 if freed
        if (now - _lastMaintenanceMono >= 1.0)
        {
            _lastMaintenanceMono = now;
            bool vrcftRunning = IsVrcftRunning();
            _btnStopVrcft.Visibility = vrcftRunning ? Visibility.Visible : Visibility.Collapsed;

            if (!_listener.IsPort29765Bound || !_listener.IsPort29763Bound)
            {
                _listener.TryBindMissingPorts();
            }
        }

        // 3. Update live header status + 2D eye canvas + 8-channel bars
        UpdateLiveTelemetryUi(now);

        // 4. Advance 10-stage capture state machine
        CalibrationTickState tick = _engine.Tick(now);
        if (tick.Mode is CaptureMode.Prep or CaptureMode.Recording)
        {
            UpdateActiveStageUi(tick);
        }

        if (tick.JustCompleted)
        {
            FinalizeCapture();
        }
    }

    private void UpdateLiveTelemetryUi(double now)
    {
        var inv = CultureInfo.InvariantCulture;
        double hz = _engine.ComputeLiveHz(now);
        bool streaming = _engine.IsStreamActive(now);

        if (streaming)
        {
            string fmt = _engine.LastFormat == "StreamingHeader16" ? "Header16" : "BodyOnly";
            _statusDot.Fill = BrushEmerald;
            _statusPillBorder.BorderBrush = BrushEmerald;
            _statusPillText.Text = $"Streaming · {hz.ToString("F1", inv)} Hz · {fmt}";
            _portHintText.Text = $"已连接 UDP {_engine.LastPort} ({_engine.LastFormat}) · 实时数据流正常";
        }
        else if (!_listener.IsPort29765Bound)
        {
            _statusDot.Fill = BrushDanger;
            _statusPillBorder.BorderBrush = BrushDanger;
            _statusPillText.Text = "UDP 29765 已被占用 · Port Busy";
            _portHintText.Text = "UDP 29765 被占用（通常是 VRCFaceTracking 正在运行）。请点击右上角“关闭 VRCFT”按钮，端口将在 1 秒内自动接管。";
        }
        else
        {
            _statusDot.Fill = BrushAmber;
            _statusPillBorder.BorderBrush = BrushSlate;
            _statusPillText.Text = "Waiting for UDP 29765 / 29763";
            _portHintText.Text = "正在监听 UDP 29765 & 29763 · 请戴上 PICO Space Pro 并启动 SteamVR。";
        }

        _packetStatsText.Text = $"{_engine.TotalPacketsSeen} pkts · {hz.ToString("F1", inv)} Hz";

        EyeTelemetrySnapshot snap = _engine.GetLatestTelemetry();

        // Update 2D Eye-Gaze & Eyelid Visualizer
        UpdateSingleEyeVisual(
            snap.LeftGazeX, snap.LeftGazeY, snap.LeftBlink,
            _leftIrisGlow, _leftPupilDot, _leftSpecDot, _leftUpperLid, _leftLowerLid);
        UpdateSingleEyeVisual(
            snap.RightGazeX, snap.RightGazeY, snap.RightBlink,
            _rightIrisGlow, _rightPupilDot, _rightSpecDot, _rightUpperLid, _rightLowerLid);

        _leftEyeReadoutText.Text = $"X {snap.LeftGazeX:+0.00;-0.00;+0.00}  Y {snap.LeftGazeY:+0.00;-0.00;+0.00}  Blink {snap.LeftBlink:0.00}";
        _rightEyeReadoutText.Text = $"X {snap.RightGazeX:+0.00;-0.00;+0.00}  Y {snap.RightGazeY:+0.00;-0.00;+0.00}  Blink {snap.RightBlink:0.00}";
        _eyeTelemetrySummaryText.Text = streaming ? $"Open L:{1f - snap.LeftBlink:0.00} R:{1f - snap.RightBlink:0.00}" : "Waiting...";

        // Update 8-Channel Bars
        _barEyeBlink.Value = snap.EyeBlinkBar;
        _valEyeBlink.Text = $"{snap.LeftBlink:0.00}/{snap.RightBlink:0.00}";

        _barEyeLookUd.Value = snap.EyeLookVerticalBar;
        _valEyeLookUd.Text = $"{snap.EyeLookVerticalSigned:+0.00;-0.00;+0.00}";

        _barEyeLookLr.Value = snap.EyeLookHorizontalBar;
        _valEyeLookLr.Text = $"{snap.EyeLookHorizontalSigned:+0.00;-0.00;+0.00}";

        _barJawOpen.Value = snap.JawOpen;
        _valJawOpen.Text = $"{snap.JawOpen:0.00}";

        _barMouthSmile.Value = snap.MouthSmile;
        _valMouthSmile.Text = $"{snap.MouthSmile:0.00}";

        _barMouthPucker.Value = snap.MouthPucker;
        _valMouthPucker.Text = $"{snap.MouthPucker:0.00}";

        _barCheekPuff.Value = snap.CheekPuff;
        _valCheekPuff.Text = $"{snap.CheekPuff:0.00}";

        _barTongueOut.Value = snap.TongueOut;
        _valTongueOut.Text = $"{snap.TongueOut:0.00}";
    }

    private static void UpdateSingleEyeVisual(
        float gazeX,
        float gazeY,
        float blink,
        Ellipse irisGlow,
        Ellipse pupilDot,
        Ellipse specDot,
        Rectangle upperLid,
        Rectangle lowerLid)
    {
        const double center = 75.0;
        const double maxTravel = 40.0;

        // Note: WPF Canvas Y grows downward, so +gazeY moves upward (-Y)
        double offsetX = Math.Clamp(gazeX, -1f, 1f) * maxTravel;
        double offsetY = -Math.Clamp(gazeY, -1f, 1f) * maxTravel;

        Canvas.SetLeft(irisGlow, center + offsetX - (irisGlow.Width * 0.5));
        Canvas.SetTop(irisGlow, center + offsetY - (irisGlow.Height * 0.5));

        Canvas.SetLeft(pupilDot, center + offsetX - (pupilDot.Width * 0.5));
        Canvas.SetTop(pupilDot, center + offsetY - (pupilDot.Height * 0.5));

        Canvas.SetLeft(specDot, center + offsetX + 2.0);
        Canvas.SetTop(specDot, center + offsetY - 6.0);

        // Animated upper/lower eyelid curtains closing smoothly with blink [0..1]
        double clampedBlink = Math.Clamp(blink, 0f, 1f);
        double upperHeight = clampedBlink * 92.0; // Upper lid covers slightly past midline
        double lowerHeight = clampedBlink * 60.0;
        upperLid.Height = upperHeight;
        lowerLid.Height = lowerHeight;
        Canvas.SetTop(lowerLid, 150.0 - lowerHeight);
    }

    private void UpdateActiveStageUi(CalibrationTickState tick)
    {
        var inv = CultureInfo.InvariantCulture;
        bool isPrep = tick.Mode == CaptureMode.Prep;

        _phaseBadgeBorder.BorderBrush = isPrep ? BrushAmber : BrushEmerald;
        _phaseBadgeText.Foreground = isPrep ? BrushAmber : BrushEmerald;
        _phaseBadgeText.Text = isPrep ? "PREP · 准备动作" : "RECORDING · 正在采集";

        _stepIndicatorText.Text = $"Step {tick.StageIndex + 1} / {tick.TotalStages}  ({tick.TotalCapturedFrames} frames)";
        _countdownText.Text = $"{tick.RemainingSeconds.ToString("0.0", inv)}s";
        _countdownText.Foreground = isPrep ? BrushAmber : BrushEmerald;

        _stageTitleText.Text = $"{tick.CurrentStage.TitleZh}  ·  {tick.CurrentStage.TitleEn}";
        _stageTipText.Text = $"{tick.CurrentStage.TipZh}  /  {tick.CurrentStage.TipEn}";

        _stageProgressBar.Value = tick.StageProgress01;
        _stageProgressBar.Foreground = isPrep ? BrushAmber : BrushEmerald;
        _overallProgressBar.Value = tick.OverallProgress01;
    }

    private void UpdateCaptureControlsState()
    {
        bool active = _engine.Mode is CaptureMode.Prep or CaptureMode.Recording;
        _btnStartCapture.IsEnabled = !active;
        _btnRedoStep.IsEnabled = active;
        _btnCancelCapture.IsEnabled = active;
        _userNoteBox.IsEnabled = !active;
    }

    private void ResetCaptureUiToIdle()
    {
        _phaseBadgeBorder.BorderBrush = BrushSky;
        _phaseBadgeText.Foreground = BrushSky;
        _phaseBadgeText.Text = "READY · 就绪";
        _stepIndicatorText.Text = "Step 1 / 10";
        _countdownText.Text = "50.0s";
        _countdownText.Foreground = BrushSky;
        _stageTitleText.Text = "准备开始 10 步标准表情采样 · Ready for 10-Stage Calibration";
        _stageTipText.Text = "确认上方眼动与进度条有数值跳动后，点击下方按钮开始；每步 1.5 秒准备 + 3.5 秒保持，全程约 50 秒。";
        _stageProgressBar.Value = 0;
        _stageProgressBar.Foreground = BrushSky;
        _overallProgressBar.Value = 0;
        UpdateCaptureControlsState();
    }

    private void FinalizeCapture()
    {
        UpdateCaptureControlsState();
        int totalFrames = _engine.GetTotalCapturedFrames();
        if (totalFrames == 0)
        {
            MessageBox.Show(
                _window,
                "本次采样未收到任何面捕帧（0 frames）。\n请确认已佩戴 PICO Space Pro、开启 SteamVR 且 VRCFaceTracking 已关闭，然后重试。\n\nNo frames were captured. Please verify SteamVR & PICO Connect face tracking are active.",
                "未采集到数据 / Zero Frames Captured",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            _engine.ResetToIdle();
            ResetCaptureUiToIdle();
            return;
        }

        try
        {
            IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> snapshot = _engine.GetStageRecordsSnapshot();
            CalibrationBundleResult bundle = CalibrationCaptureWriter.WriteAndPack(
                _capturesDir,
                snapshot,
                _userNoteBox.Text);

            _lastZipPath = bundle.ZipPath;
            var inv = CultureInfo.InvariantCulture;
            _completionStatsText.Text = $"已打包 {bundle.TotalFrames} 帧 · {bundle.DurationSec.ToString("F1", inv)}s · {bundle.AvgHz.ToString("F1", inv)} Hz";
            _completionZipPathText.Text = bundle.ZipPath;

            _captureCardPanel.Visibility = Visibility.Collapsed;
            _completionCardPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                _window,
                $"保存校准文件或生成 ZIP 时出错：\n{ex.Message}\n\nFailed to save calibration bundle.",
                "保存失败 / Save Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            _engine.ResetToIdle();
            ResetCaptureUiToIdle();
        }
    }

    private void StopVrcftProcessesAndRebind()
    {
        try
        {
            foreach (string name in VrcftProcessNames)
            {
                foreach (Process proc in Process.GetProcessesByName(name))
                {
                    using (proc)
                    {
                        try
                        {
                            if (!proc.HasExited)
                            {
                                proc.CloseMainWindow();
                            }
                        }
                        catch
                        {
                            // Ignore
                        }
                    }
                }
            }

            // Force-stop any remaining VRCFT processes after a brief grace window on a background task
            _ = Task.Run(async () =>
            {
                await Task.Delay(700).ConfigureAwait(false);
                foreach (string name in VrcftProcessNames)
                {
                    foreach (Process proc in Process.GetProcessesByName(name))
                    {
                        using (proc)
                        {
                            try
                            {
                                if (!proc.HasExited)
                                {
                                    proc.Kill(entireProcessTree: true);
                                }
                            }
                            catch
                            {
                                // Ignore
                            }
                        }
                    }
                }

                await Task.Delay(300).ConfigureAwait(false);
                _listener.TryBindMissingPorts();
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(_window, $"无法关闭 VRCFaceTracking：\n{ex.Message}", "Stop VRCFT", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool IsVrcftRunning()
    {
        foreach (string name in VrcftProcessNames)
        {
            Process[] procs = Process.GetProcessesByName(name);
            bool any = procs.Length > 0;
            foreach (Process p in procs)
            {
                p.Dispose();
            }

            if (any)
            {
                return true;
            }
        }

        return false;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
