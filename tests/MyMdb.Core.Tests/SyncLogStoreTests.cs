using MyMdb.Core.SyncLogs;

namespace MyMdb.Core.Tests;

public sealed class SyncLogStoreTests : IDisposable
{
    private readonly string _tempDir;

    public SyncLogStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mymdb-logs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Record_PersistsAndReloadsNewestFirst()
    {
        var path = Path.Combine(_tempDir, "sync-logs.json");
        var store = new SyncLogStore(path);

        var first = new SyncLogEntry
        {
            TimestampUtc = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero),
            Direction = SyncOperationDirection.Download,
            Title = "Sincronización inicial",
            Succeeded = true,
            Summary = "emdb.dat descargado",
            Details = "GET emdb.dat -> 200 OK",
        };
        var second = new SyncLogEntry
        {
            TimestampUtc = new DateTimeOffset(2026, 12, 16, 11, 0, 0, TimeSpan.Zero),
            Direction = SyncOperationDirection.Upload,
            Title = "Estado actualizado: Dune",
            Succeeded = true,
            Summary = "Marcada como vista",
            Details = "PATCH emdb.dat -> 200 OK",
        };

        store.Record(first);
        store.Record(second);

        var reloaded = new SyncLogStore(path);
        var entries = reloaded.GetEntries();

        Assert.Equal(2, entries.Count);
        Assert.Equal("Estado actualizado: Dune", entries[0].Title);
        Assert.Equal(SyncOperationDirection.Upload, entries[0].Direction);
        Assert.Equal("Sincronización inicial", entries[1].Title);
        Assert.Equal(SyncOperationDirection.Download, entries[1].Direction);
    }

    [Fact]
    public void Record_TrimsOldestEntriesBeyondMaxEntries()
    {
        var path = Path.Combine(_tempDir, "sync-logs.json");
        var store = new SyncLogStore(path, maxEntries: 3);

        for (var i = 1; i <= 5; i++)
        {
            store.Record(new SyncLogEntry
            {
                TimestampUtc = new DateTimeOffset(2026, 12, 16, 10, i, 0, TimeSpan.Zero),
                Direction = SyncOperationDirection.Download,
                Title = $"Sync #{i}",
                Succeeded = true,
                Summary = $"Summary #{i}",
                Details = $"Details #{i}",
            });
        }

        var entries = new SyncLogStore(path, maxEntries: 3).GetEntries();
        Assert.Equal(3, entries.Count);
        Assert.Equal("Sync #5", entries[0].Title);
        Assert.Equal("Sync #4", entries[1].Title);
        Assert.Equal("Sync #3", entries[2].Title);
    }

    [Fact]
    public void Load_CorruptedJson_ReturnsEmptyWithoutThrowing()
    {
        var path = Path.Combine(_tempDir, "sync-logs.json");
        File.WriteAllText(path, "{ not valid json");

        var store = new SyncLogStore(path);
        Assert.Empty(store.GetEntries());
    }

    [Fact]
    public void Clear_RemovesAllPersistedEntries()
    {
        var path = Path.Combine(_tempDir, "sync-logs.json");
        var store = new SyncLogStore(path);
        store.Record(new SyncLogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Direction = SyncOperationDirection.Download,
            Title = "Test",
            Succeeded = true,
            Summary = "OK",
            Details = "Line 1",
        });

        store.Clear();

        Assert.Empty(store.GetEntries());
        Assert.Empty(new SyncLogStore(path).GetEntries());
    }
}
