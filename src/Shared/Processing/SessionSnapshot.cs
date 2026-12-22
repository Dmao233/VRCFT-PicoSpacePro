using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// What the current session has learned, as numbers only. The module writes it next to the live config
/// so Studio can save the fit as a Personal profile while VRCFT owns the tracking ports.
/// </summary>
public sealed class SessionSnapshot
{
    public const int CurrentSchema = 1;
    private const int MaxBytes = 64 * 1024;

    public int SchemaVersion { get; init; } = CurrentSchema;
    public DateTime CapturedUtc { get; init; }
    public CalibrationMode CalibrationMode { get; init; }
    public bool BlinkLocked { get; init; }
    public bool CenterLocked { get; init; }
    public bool FaceLocked { get; init; }
    public float BlinkFloorL { get; init; }
    public float BlinkFloorR { get; init; }
    public float CenterX { get; init; }
    public float CenterY { get; init; }
    public Dictionary<string, float> FaceRestFloors { get; init; } = new();
    public Dictionary<string, float> FaceNoiseBands { get; init; } = new();

    [JsonIgnore] public bool EyeLocked => BlinkLocked && CenterLocked;
    [JsonIgnore] public bool AnyLocked => EyeLocked || FaceLocked;

    public static SessionSnapshot Capture(SessionCalibration session, CalibrationMode mode, DateTime utc)
    {
        var floors = new Dictionary<string, float>();
        var bands = new Dictionary<string, float>();
        for (int i = 0; session.FaceLocked && i < PicoShapeConstants.ShapeCount; i++)
        {
            var shape = (PicoShape)i;
            if (!PicoShapeConstants.IsFaceCurve(shape)) continue;
            floors[shape.ToString()] = session.LearnedFloor(shape);
            bands[shape.ToString()] = session.LearnedBand(shape);
        }
        return new SessionSnapshot
        {
            CapturedUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            CalibrationMode = mode,
            BlinkLocked = session.BlinkLocked,
            CenterLocked = session.CenterLocked,
            FaceLocked = session.FaceLocked,
            BlinkFloorL = session.LearnedBlinkFloor.X,
            BlinkFloorR = session.LearnedBlinkFloor.Y,
            CenterX = session.LearnedCenter.X,
            CenterY = session.LearnedCenter.Y,
            FaceRestFloors = floors,
            FaceNoiseBands = bands
        };
    }

    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, PicoSpaceProConfig.SerializerOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Returns null for a missing, unreadable or implausible file. A partial write is never visible.</summary>
    public static SessionSnapshot? TryRead(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return null;
            var read = JsonSerializer.Deserialize<SessionSnapshot>(stream, PicoSpaceProConfig.SerializerOptions);
            if (read is not { SchemaVersion: CurrentSchema, FaceRestFloors: not null, FaceNoiseBands: not null }
                || !Enum.IsDefined(read.CalibrationMode)
                || read.BlinkFloorL is not (>= 0f and <= 1f) || read.BlinkFloorR is not (>= 0f and <= 1f)
                || read.CenterX is not (>= -1f and <= 1f) || read.CenterY is not (>= -1f and <= 1f)
                || read.FaceRestFloors.Concat(read.FaceNoiseBands).Any(v => v.Value is not (>= 0f and <= 1f)
                    || !Enum.TryParse(v.Key, out PicoShape shape) || shape.ToString() != v.Key || !PicoShapeConstants.IsFaceCurve(shape))
                || (read.FaceLocked && (read.FaceRestFloors.Count == 0 || !read.FaceRestFloors.Keys.All(read.FaceNoiseBands.ContainsKey))))
                return null;
            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>
/// Called once per tracking frame. Touches the disk only when a lock is gained or lost, or when a locked
/// value has drifted noticeably, and then at most every two seconds. All other calls are allocation-free.
/// </summary>
public sealed class SessionSnapshotWriter
{
    private const long IntervalMs = 2000;
    private const float Noticeable = 0.003f;
    private int _state = -1;
    private long _nextMs = long.MinValue, _retryMs = long.MinValue;
    private Vector2 _blink;

    public SessionSnapshotWriter(string directory, HeadsetProfile? headset = null) =>
        FilePath = Path.Combine(directory, (headset ?? HeadsetProfile.PicoSpacePro).SnapshotFileName);
    public string FilePath { get; }
    public int Writes { get; private set; }

    /// <summary>Removes the previous session's file, so a new session is never mistaken for a learned one.</summary>
    public void Clear()
    {
        _state = -1;
        try { File.Delete(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public bool Observe(SessionCalibration session, CalibrationMode mode, long nowMs)
    {
        int state = ((int)mode << 3) | (session.BlinkLocked ? 1 : 0) | (session.CenterLocked ? 2 : 0) | (session.FaceLocked ? 4 : 0);
        if (state == _state)
        {
            // The center and the face are fixed once locked. Only the blink floor follows slow drift.
            if (!session.BlinkLocked || nowMs < _nextMs) return false;
            var moved = Vector2.Abs(session.LearnedBlinkFloor - _blink);
            if (MathF.Max(moved.X, moved.Y) < Noticeable) return false;
        }
        if (nowMs < _retryMs) return false;
        try
        {
            SessionSnapshot.Capture(session, mode, DateTime.UtcNow).Write(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tracking never depends on this file. Try again later instead of on every frame.
            _retryMs = nowMs + IntervalMs;
            return false;
        }
        _state = state;
        _blink = session.LearnedBlinkFloor;
        _nextMs = nowMs + IntervalMs;
        Writes++;
        return true;
    }
}
