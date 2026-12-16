using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyMdb.Core.SyncLogs;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SyncOperationDirection
{
    Download,
    Upload,
}

public sealed record SyncLogEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public SyncOperationDirection Direction { get; init; }
    public required string Title { get; init; }
    public bool Succeeded { get; init; }
    public required string Summary { get; init; }
    public required string Details { get; init; }
}

public interface ISyncLogSink
{
    void Record(SyncLogEntry entry);
}

public sealed class SyncLogStore : ISyncLogSink
{
    private const int DefaultMaxEntries = 100;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly int _maxEntries;
    private readonly object _lock = new();
    private List<SyncLogEntry>? _entries;

    public SyncLogStore(string filePath, int maxEntries = DefaultMaxEntries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);

        _filePath = filePath;
        _maxEntries = maxEntries;
    }

    public IReadOnlyList<SyncLogEntry> GetEntries()
    {
        lock (_lock)
        {
            EnsureLoaded();
            return _entries!.ToList();
        }
    }

    public void Record(SyncLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_lock)
        {
            EnsureLoaded();
            _entries!.Insert(0, entry);
            if (_entries.Count > _maxEntries)
            {
                _entries.RemoveRange(_maxEntries, _entries.Count - _maxEntries);
            }

            SaveUnsafe();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries = new List<SyncLogEntry>();
            SaveUnsafe();
        }
    }

    private void EnsureLoaded()
    {
        if (_entries is not null)
        {
            return;
        }

        if (!File.Exists(_filePath))
        {
            _entries = new List<SyncLogEntry>();
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<List<SyncLogEntry>>(json, SerializerOptions);
            _entries = parsed is null
                ? new List<SyncLogEntry>()
                : parsed
                    .OrderByDescending(e => e.TimestampUtc)
                    .Take(_maxEntries)
                    .ToList();
        }
        catch
        {
            _entries = new List<SyncLogEntry>();
        }
    }

    private void SaveUnsafe()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var json = JsonSerializer.Serialize(_entries, SerializerOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
