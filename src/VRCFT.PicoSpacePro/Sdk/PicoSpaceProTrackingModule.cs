using Microsoft.Extensions.Logging;
using VRCFaceTracking;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Types;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Mapping;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;

namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>
/// VRCFaceTracking ExtTrackingModule entry point for PICO Space Pro.
/// Enforces strict (ownsEye, ownsFace) SDK ownership boundaries and VRCFT 6 vs 5.x pupil conventions.
/// </summary>
public sealed class PicoSpaceProTrackingModule : ExtTrackingModule
{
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

    public override (bool SupportsEye, bool SupportsExpression) Supported => (true, true);

    public override (bool eyeSuccess, bool expressionSuccess) Initialize(bool eyeAvailable, bool expressionAvailable)
    {
        lock (_lifecycleLock)
        {
            _ownsEye = eyeAvailable;
            _ownsFace = expressionAvailable;

            if (!_ownsEye && !_ownsFace)
            {
                Logger?.LogInformation("PICO Space Pro module skipped: neither eye nor expression tracking is requested.");
                return (false, false);
            }

            _hostMajorVersion = DetectHostMajorVersion();

            string moduleDir = Path.GetDirectoryName(typeof(PicoSpaceProTrackingModule).Assembly.Location)
                ?? AppContext.BaseDirectory;
            string configPath = LiveConfigManager.ResolveDefaultConfigPath(moduleDir);

            _configManager = new LiveConfigManager(configPath, debounceMs: 200, logger: Logger);
            _configManager.LoadOrInitialize(createDefaultIfMissing: true);

            PicoSpaceProConfig cfg = _configManager.Current;
            DetectedPicoRuntime detectedRuntime = PicoProcessDetector.Detect();
            string displayName = PicoProcessDetector.ResolveModuleDisplayName(cfg.ModuleDisplayName, detectedRuntime);

            ModuleInformation = new ModuleMetadata
            {
                Name = displayName,
                StaticImages = ModuleIconLoader.LoadStaticImages(moduleDir)
            };

            _pipeline = new PspSignalPipeline(cfg);
            _configManager.ConfigReloaded += _pipeline.QueueConfig;
            _configManager.StartWatching();
            _snapshots = new SessionSnapshotWriter(Path.GetDirectoryName(configPath) ?? moduleDir);
            _snapshots.Clear();

            var receiverOptions = new UdpReceiverOptions
            {
                Header16Port = cfg.Transport.Header16Port,
                BodyOnlyPort = cfg.Transport.BodyOnlyPort,
                EnableHeader16 = cfg.Transport.EnableHeader16,
                EnableBodyOnly = cfg.Transport.EnableBodyOnly,
                LocalOnly = cfg.Transport.LocalOnly,
                StaleTimeoutMs = cfg.Transport.StaleTimeoutMs,
                DeduplicateTimestamps = cfg.Transport.DeduplicateTimestamps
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
                Logger?.LogError("Failed to bind PICO Space Pro UDP listeners.");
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

    public override void Update()
    {
        if (Status != ModuleState.Active)
        {
            Thread.Sleep(25);
            return;
        }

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
            Logger?.LogInformation("PICO Space Pro stream state changed to {State}", state);
        }

        if (!receiver.TryTakeLatestFrame(out PicoTrackingFrame? frame) || frame == null)
        {
            Thread.Sleep(5);
            return;
        }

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
        ApplyToUnifiedTracking(UnifiedTracking.Data, _resultBuffer, _ownsEye, _ownsFace);
        _snapshots?.Observe(pipeline.Session, pipeline.Config.CalibrationMode, Environment.TickCount64);
    }

    public override void Teardown()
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
