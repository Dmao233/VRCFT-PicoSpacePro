using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace VRCFT.PicoSpacePro.Configuration;

/// <summary>
/// Manages live config loading, schema sanitization, and debounced live hot-reload.
/// Invalid JSON edits log a warning and keep the last known good configuration.
/// </summary>
public sealed class LiveConfigManager : IDisposable
{
    private readonly HeadsetProfile _headset;
    private readonly string _configPath;
    private readonly int _debounceMs;
    private readonly ILogger? _logger;
    private readonly object _reloadLock = new();

    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;
    private PicoSpaceProConfig _current;
    private int _disposed;

    public LiveConfigManager(string? configPath = null, int debounceMs = 200, ILogger? logger = null,
        HeadsetProfile? headset = null)
    {
        _headset = headset ?? HeadsetProfile.PicoSpacePro;
        _configPath = string.IsNullOrWhiteSpace(configPath) ? ResolveDefaultConfigPath(_headset) : configPath;
        _debounceMs = Math.Max(25, debounceMs);
        _logger = logger;
        _current = _headset.CreateDefault();
    }

    public string ConfigPath => _configPath;
    public PicoSpaceProConfig Current => Volatile.Read(ref _current);

    public event Action<PicoSpaceProConfig>? ConfigReloaded;

    public static string ResolveDefaultConfigPath(HeadsetProfile headset, string? moduleDirectory = null)
    {
        string baseDir = !string.IsNullOrWhiteSpace(moduleDirectory)
            ? moduleDirectory
            : AppContext.BaseDirectory;

        string alongside = Path.Combine(baseDir, headset.ConfigFileName);
        if (File.Exists(alongside))
        {
            return alongside;
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            return Path.Combine(appData, "VRCFaceTracking", headset.ConfigFileName);
        }

        return alongside;
    }

    public bool LoadOrInitialize(bool createDefaultIfMissing = false)
    {
        if (!File.Exists(_configPath))
        {
            if (createDefaultIfMissing)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(_configPath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    using var stream = new FileStream(_configPath, FileMode.CreateNew, FileAccess.Write);
                    using var writer = new StreamWriter(stream);
                    writer.WriteLine(_headset.MinimalAutoJson);
                    _logger?.LogInformation("Created default {Headset} config at {Path}", _headset.DisplayName, _configPath);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Could not write default config to {Path}; using in-memory defaults.", _configPath);
                }
            }

            return true;
        }

        return TryReloadNow();
    }

    public void StartWatching()
    {
        if (_watcher != null)
        {
            return;
        }

        string? dir = Path.GetDirectoryName(_configPath);
        string fileName = Path.GetFileName(_configPath);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(fileName) || !Directory.Exists(dir))
        {
            return;
        }

        _debounceTimer = new Timer(_ => TryReloadNow(), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(dir, fileName)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };

        _watcher.Changed += OnFileEvent;
        _watcher.Created += OnFileEvent;
        _watcher.Renamed += OnRenamedEvent;
    }

    public bool TryReloadNow()
    {
        lock (_reloadLock)
        {
            if (!File.Exists(_configPath))
            {
                return false;
            }

            string? json = ReadAllTextWithRetry(_configPath);
            if (json == null)
            {
                _logger?.LogWarning("Failed to read config file {Path} after retries; keeping last known good config.", _configPath);
                return false;
            }

            try
            {
                var parsed = ConfigPresets.Load(json, out var warnings, _headset);
                foreach (string w in warnings)
                {
                    _logger?.LogWarning("Config validation: {Warning}", w);
                }

                Volatile.Write(ref _current, parsed);
                _logger?.LogInformation("Loaded {Headset} config ({Preset}) from {Path}", _headset.DisplayName, parsed.Preset, _configPath);
                ConfigReloaded?.Invoke(parsed);
                return true;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Invalid JSON in {Path}; keeping last known good config.", _configPath);
                return false;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnFileEvent;
            _watcher.Created -= OnFileEvent;
            _watcher.Renamed -= OnRenamedEvent;
            _watcher.Dispose();
            _watcher = null;
        }

        _debounceTimer?.Dispose();
        _debounceTimer = null;
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        ScheduleReload();
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        ScheduleReload();
    }

    private void ScheduleReload()
    {
        try
        {
            _debounceTimer?.Change(_debounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Ignore races during teardown.
        }
    }

    private static string? ReadAllTextWithRetry(string path)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException)
            {
                Thread.Sleep(25 * (attempt + 1));
            }
            catch
            {
                return null;
            }
        }

        return null;
    }
}
