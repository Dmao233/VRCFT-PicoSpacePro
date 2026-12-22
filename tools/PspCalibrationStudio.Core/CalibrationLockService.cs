using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record SnapshotStatus(bool Available, string? Source, DateTime? CapturedUtc,
    bool BlinkLocked, bool CenterLocked, bool FaceLocked, bool Stale);

/// <summary>The snapshot Studio would save now. Source is "vrcft" for the running module, "studio" for live UDP.</summary>
public sealed record SnapshotChoice(SessionSnapshot? Snapshot, string? Source, bool Stale)
{
    public SnapshotStatus Status => Snapshot == null ? new(false, null, null, false, false, false, false)
        : new(true, Source, Snapshot.CapturedUtc, Snapshot.BlinkLocked, Snapshot.CenterLocked, Snapshot.FaceLocked, Stale);
}

public sealed record LockResult(bool Eye, bool Face, string Source);

/// <summary>Turns what the current Auto session has learned into a fixed Personal profile.</summary>
public sealed class CalibrationLockService(LiveConfigService config, string dataRoot)
{
    /// <summary>A fit from a closed VRCFT stays usable for the day it was made.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    public SnapshotChoice Choose(SessionSnapshot? studio, bool studioLive, bool vrcftRunning, DateTime utcNow)
    {
        var module = SessionSnapshot.TryRead(Path.Combine(dataRoot, config.Headset.SnapshotFileName));
        // The module clears its file at startup, so while VRCFT runs the file belongs to this session.
        if (vrcftRunning) return new(module, module == null ? null : "vrcft", false);
        if (studioLive && studio != null) return new(studio, "studio", false);
        if (module is not { AnyLocked: true } || (utcNow - module.CapturedUtc).Duration() > MaxAge) module = null;
        if (studio is not { AnyLocked: true }) studio = null;
        if (studio != null && (module == null || studio.CapturedUtc >= module.CapturedUtc)) return new(studio, "studio", true);
        return new(module, module == null ? null : "vrcft", module != null);
    }

    public LockResult Lock(SnapshotChoice choice)
    {
        var fit = choice.Snapshot;
        if (fit is not { AnyLocked: true }) throw new InvalidOperationException("unlocked");
        var tuning = config.Headset.Session;
        bool eye = false, face = false;
        config.Update(doc =>
        {
            var current = config.Parse(doc);
            if (current.CalibrationMode != CalibrationMode.Auto) throw new InvalidOperationException("mode");
            // A part the user switched off is already static. Its current values are kept.
            eye = current.AutoEye && fit.EyeLocked;
            face = current.AutoFace && fit.FaceLocked;
            if (!eye && !face) throw new InvalidOperationException("unlocked");

            var eyes = new JsonObject { ["AdaptiveBaseline"] = new JsonObject { ["Enabled"] = false } };
            if (eye)
            {
                float centerY = Math.Clamp(fit.CenterY, -0.3f, 0.3f);
                eyes["BlinkOpenThresholdL"] = Math.Clamp(fit.BlinkFloorL, 0f, 0.45f);
                eyes["BlinkOpenThresholdR"] = Math.Clamp(fit.BlinkFloorR, 0f, 0.45f);
                eyes["GazeRestOffsetX"] = Math.Clamp(fit.CenterX, -0.3f, 0.3f);
                eyes["GazeRestOffsetY"] = centerY;
                // Auto derives these three. Personal reads them from the file.
                eyes["BlinkClosedThreshold"] = tuning.BlinkClosed;
                eyes["GazeGainUp"] = tuning.VerticalGain(centerY, up: true);
                eyes["GazeGainDown"] = tuning.VerticalGain(centerY, up: false);
            }
            var channels = new JsonObject();
            if (face)
                foreach (var (shape, floor) in fit.FaceRestFloors)
                    channels[shape] = new JsonObject
                    {
                        ["Offset"] = Math.Clamp(floor, 0f, 0.8f),
                        ["Deadzone"] = Math.Clamp(fit.FaceNoiseBands[shape], 0f, 0.5f),
                        ["Gain"] = 1f,
                        ["Gamma"] = 1f
                    };
            doc.Remove("PersonalProfile");
            AtomicJson.Merge(doc, new JsonObject
            {
                ["SchemaVersion"] = PicoSpaceProConfig.CurrentSchema,
                ["CalibrationMode"] = nameof(CalibrationMode.Personal),
                ["Preset"] = config.Headset.PersonalPreset,
                ["AutoEye"] = false,
                ["AutoFace"] = false,
                ["SessionResponse"] = face,
                ["Eye"] = eyes,
                ["Channels"] = channels
            });
        }, backup: true);
        return new(eye, face, choice.Source!);
    }
}
