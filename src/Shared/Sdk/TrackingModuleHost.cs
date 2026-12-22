using Microsoft.Extensions.Logging;
using VRCFaceTracking;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Types;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Mapping;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;

namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>
/// Everything a tracking module does, for either headset. Enforces strict (ownsEye, ownsFace) ownership
/// boundaries and VRCFT 6 vs 5.x pupil conventions.
/// Modules hold one of these instead of inheriting from it: VRCFT 5.2 only accepts a class whose direct base is
/// ExtTrackingModule, and takes the first subclass it finds in the assembly.
/// </summary>
public sealed class TrackingModuleHost(HeadsetProfile headset)
{
    private ILogger? Logger;
    private readonly ProcessedTrackingResult _resultBuffer = new();
    private readonly object _lifecycleLock = new();

    private LiveConfigManager? _configManager;
    private UdpStreamingReceiver? _receiver;
    private ExternalTongueReceiver? _externalTongue;
    private PspSignalPipeline? _pipeline;
    private SessionSnapshotWriter? _snapshots;
    private WindowsTimerResolutionGuard? _timerGuard;

    private bool _ownsEye;
    private bool _ownsFace;
    private int _hostMajorVersion = 6;
    private StreamConnectionState _lastLoggedState = StreamConnectionState.Stopped;

    public ModuleMetadata Information { get; private set; }

    public (bool eyeSuccess, bool expressionSuccess) Initialize(bool eyeAvailable, bool expressionAvailable, ILogger? logger)
    {
        lock (_lifecycleLock)
        {
            Logger = logger;
            _ownsEye = eyeAvailable;
            _ownsFace = expressionAvailable;

            if (!_ownsEye && !_ownsFace)
            {
                Logger?.LogInformation("{Headset} module skipped: neither eye nor expression tracking is requested.", headset.DisplayName);
                return (false, false);
            }

            _hostMajorVersion = DetectHostMajorVersion();

            string moduleDir = Path.GetDirectoryName(typeof(TrackingModuleHost).Assembly.Location)
                ?? AppContext.BaseDirectory;
            string configPath = LiveConfigManager.ResolveDefaultConfigPath(headset, moduleDir);

            _configManager = new LiveConfigManager(configPath, debounceMs: 200, logger: Logger, headset);
            _configManager.LoadOrInitialize(createDefaultIfMissing: true);

            PicoSpaceProConfig cfg = _configManager.Current;
            DetectedPicoRuntime detectedRuntime = PicoProcessDetector.Detect();
            string displayName = PicoProcessDetector.ResolveModuleDisplayName(cfg.ModuleDisplayName, detectedRuntime, headset);

            WarnAboutOtherModule(moduleDir);

            Information = new ModuleMetadata
            {
                Name = displayName,
                StaticImages = ModuleIconLoader.LoadStaticImages(headset, moduleDir)
            };

            _pipeline = new PspSignalPipeline(cfg, headset);
            _configManager.ConfigReloaded += _pipeline.QueueConfig;
            _configManager.StartWatching();
            _snapshots = new SessionSnapshotWriter(Path.GetDirectoryName(configPath) ?? moduleDir, headset);
            _snapshots.Clear();

            var receiverOptions = new UdpReceiverOptions
            {
                Header16Port = cfg.Transport.Header16Port,
                BodyOnlyPort = cfg.Transport.BodyOnlyPort,
                EnableHeader16 = cfg.Transport.EnableHeader16,
                EnableBodyOnly = cfg.Transport.EnableBodyOnly,
                LocalOnly = cfg.Transport.LocalOnly,
                StaleTimeoutMs = cfg.Transport.StaleTimeoutMs,
                DeduplicateTimestamps = cfg.Transport.DeduplicateTimestamps,
                AcceptCompactPackets = headset.AcceptCompactPackets
            };

            _receiver = new UdpStreamingReceiver(receiverOptions, Logger);
            bool bound = _receiver.Start();
            // Studio releases the ports within half a second of seeing this process start.
            for (int attempt = 0; !bound && attempt < 6; attempt++)
            {
                Thread.Sleep(250);
                bound = _receiver.Start();
            }
            if (!bound)
            {
                Logger?.LogError("Failed to bind {Headset} UDP listeners.", headset.DisplayName);
                TeardownInternal();
                return (false, false);
            }

            SyncExternalTongueListener(cfg.ExternalTongue);

            _timerGuard = new WindowsTimerResolutionGuard();
            _timerGuard.TryEnable();

            Logger?.LogInformation(
                "Initialized {Name} (Host VRCFT v{Major}, OwnsEye={Eye}, OwnsFace={Face}, Runtime={Runtime}, Preset={Preset})",
                displayName,
                _hostMajorVersion,
                _ownsEye,
                _ownsFace,
                detectedRuntime,
                cfg.Preset);

            return (_ownsEye, _ownsFace);
        }
    }

    public void Update()
    {
        UdpStreamingReceiver? receiver = _receiver;
        PspSignalPipeline? pipeline = _pipeline;
        if (receiver == null || pipeline == null)
        {
            Thread.Sleep(25);
            return;
        }

        StreamConnectionState state = receiver.GetConnectionState();
        if (state != _lastLoggedState)
        {
            _lastLoggedState = state;
            Logger?.LogInformation("{Headset} stream state changed to {State}", headset.DisplayName, state);
        }

        if (!receiver.TryTakeLatestFrame(out PicoTrackingFrame? frame) || frame == null)
        {
            Thread.Sleep(5);
            return;
        }

        try
        {
            if (pipeline.ApplyPendingConfig())
            {
                lock (_lifecycleLock)
                {
                    if (_pipeline != pipeline) return;
                    SyncExternalTongueListener(pipeline.Config.ExternalTongue);
                }
            }

            ExternalTongueSnapshot? extSnapshot = null;
            ExternalTongueReceiver? extReceiver = _externalTongue;
            if (extReceiver != null && extReceiver.TryGetFreshSnapshot(out ExternalTongueSnapshot freshExt))
            {
                extSnapshot = freshExt;
            }

            if (!pipeline.ProcessFrame(frame, _hostMajorVersion, extSnapshot, _resultBuffer)) return;
        }
        finally
        {
            receiver.Recycle(frame);
        }
        ApplyToUnifiedTracking(UnifiedTracking.Data, _resultBuffer, _ownsEye, _ownsFace);
        _snapshots?.Observe(pipeline.Session, pipeline.Config.CalibrationMode, Environment.TickCount64);
    }

    public void Teardown()
    {
        lock (_lifecycleLock)
        {
            TeardownInternal();
        }
    }

    /// <summary>
    /// Writes processed eye and face weights into UnifiedTrackingData while strictly respecting
    /// (ownsEye, ownsFace) ownership boundaries. Unowned channels are never overwritten or zeroed.
    /// </summary>
    public static void ApplyToUnifiedTracking(
        UnifiedTrackingData target,
        ProcessedTrackingResult processed,
        bool ownsEye,
        bool ownsFace)
    {
        if (ownsEye && target.Eye != null)
        {
            target.Eye.Left.Gaze = new Vector2(processed.LeftEye.GazeX, processed.LeftEye.GazeY);
            target.Eye.Left.Openness = processed.LeftEye.Openness;
            target.Eye.Left.PupilDiameter_MM = processed.LeftEye.PupilDiameterMm;

            target.Eye.Right.Gaze = new Vector2(processed.RightEye.GazeX, processed.RightEye.GazeY);
            target.Eye.Right.Openness = processed.RightEye.Openness;
            target.Eye.Right.PupilDiameter_MM = processed.RightEye.PupilDiameterMm;
        }

        if (ownsFace && target.Shapes != null)
        {
            int len = target.Shapes.Length;
            foreach (int idx in PicoToUnifiedMapper.OwnedFaceUnifiedIndices)
            {
                if (idx < len)
                {
                    target.Shapes[idx].Weight = processed.UnifiedShapes[idx];
                }
            }

            if (processed.HasExternalTongue)
            {
                foreach (int idx in PicoToUnifiedMapper.ExternalTongueDirectionalIndices)
                {
                    if (idx < len)
                    {
                        target.Shapes[idx].Weight = processed.UnifiedShapes[idx];
                    }
                }

                if (processed.HasExternalExtendedTongue)
                {
                    foreach (int idx in PicoToUnifiedMapper.ExternalTongueExtendedIndices)
                    {
                        if (idx < len)
                        {
                            target.Shapes[idx].Weight = processed.UnifiedShapes[idx];
                        }
                    }
                }
            }
        }
    }

    public static int DetectHostMajorVersion()
    {
        Version? ver = typeof(UnifiedTracking).Assembly.GetName().Version;
        return ver?.Major ?? 6;
    }

    // Both modules listen on the same UDP ports, and Windows gives each datagram to only one of them.
    private void WarnAboutOtherModule(string moduleDir)
    {
        string? libs = Path.GetDirectoryName(moduleDir);
        if (libs == null) return;
        foreach (var other in HeadsetProfile.All)
            if (other != headset && File.Exists(Path.Combine(libs, other.ModuleId, other.DllFileName)))
                Logger?.LogWarning("The {Other} module is installed as well. Keep only one, or tracking data will go missing.", other.DisplayName);
    }

    private void SyncExternalTongueListener(ExternalTongueConfig extCfg)
    {
        if (!extCfg.Enabled)
        {
            _externalTongue?.Dispose();
            _externalTongue = null;
            return;
        }

        if (_externalTongue != null && _externalTongue.BoundPort == extCfg.Port)
        {
            return;
        }

        _externalTongue?.Dispose();
        var next = new ExternalTongueReceiver(extCfg.Port, extCfg.TimeoutMs, Logger);
        if (next.Start())
        {
            _externalTongue = next;
        }
        else
        {
            next.Dispose();
            _externalTongue = null;
        }
    }

    private void TeardownInternal()
    {
        if (_configManager != null)
        {
            if (_pipeline != null) _configManager.ConfigReloaded -= _pipeline.QueueConfig;
            _configManager.Dispose();
            _configManager = null;
        }

        _externalTongue?.Dispose();
        _externalTongue = null;

        _receiver?.Dispose();
        _receiver = null;

        _timerGuard?.Dispose();
        _timerGuard = null;

        _pipeline = null;
        _snapshots = null;
        _ownsEye = false;
        _ownsFace = false;
    }
}
