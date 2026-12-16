using System.Text;
using MyMdb.Core.Parsing;

namespace MyMdb.Core.Tests;

public sealed class EmdbWatchedPatcherTests
{
    private static byte[] LoadRealFixtureBytes()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "emdb.dat");
        return File.ReadAllBytes(fixturePath);
    }

    [Fact]
    public void PatchWatchedStatus_RealFixture_UnwatchedToWatched_PreservesBomAndAllOtherEntries()
    {
        var originalBytes = LoadRealFixtureBytes();
        var parser = new EmdbParser();
        var originalCatalog = parser.Parse(new MemoryStream(originalBytes));

        var target = originalCatalog.Entries.First(e => e.SeenCount == 0 && e.DateLastWatched is null);
        var watchedDate = new DateOnly(2026, 12, 16);

        var patchedBytes = EmdbWatchedPatcher.PatchWatchedStatus(originalBytes, target.Id, watched: true, watchedDate);

        // Must preserve UTF-16 LE BOM (0xFF 0xFE).
        Assert.Equal(0xFF, patchedBytes[0]);
        Assert.Equal(0xFE, patchedBytes[1]);

        var patchedCatalog = parser.Parse(new MemoryStream(patchedBytes));
        Assert.Equal(originalCatalog.Entries.Count, patchedCatalog.Entries.Count);

        var updated = patchedCatalog.Entries.Single(e => e.Id == target.Id);
        Assert.Equal(1, updated.SeenCount);
        Assert.Equal(watchedDate, updated.DateLastWatched);
        Assert.Equal(target.IsFavorite, updated.IsFavorite);
        Assert.Equal(target.Title, updated.Title);

        // Every other entry must remain completely identical.
        foreach (var orig in originalCatalog.Entries.Where(e => e.Id != target.Id))
        {
            var after = patchedCatalog.Entries.Single(e => e.Id == orig.Id);
            Assert.Equal(orig.Title, after.Title);
            Assert.Equal(orig.SeenCount, after.SeenCount);
            Assert.Equal(orig.DateLastWatched, after.DateLastWatched);
            Assert.Equal(orig.IsFavorite, after.IsFavorite);
        }
    }

    [Fact]
    public void PatchWatchedStatus_RealFixture_WatchedToUnwatched_ClearsSeenAndDate()
    {
        var originalBytes = LoadRealFixtureBytes();
        var parser = new EmdbParser();
        var originalCatalog = parser.Parse(new MemoryStream(originalBytes));

        var target = originalCatalog.Entries.First(e => e.SeenCount > 0 && e.DateLastWatched is not null);

        var patchedBytes = EmdbWatchedPatcher.PatchWatchedStatus(
            originalBytes,
            target.Id,
            watched: false,
            new DateOnly(2026, 12, 16));

        var patchedCatalog = parser.Parse(new MemoryStream(patchedBytes));
        var updated = patchedCatalog.Entries.Single(e => e.Id == target.Id);

        Assert.Equal(0, updated.SeenCount);
        Assert.Null(updated.DateLastWatched);
        Assert.Equal(target.IsFavorite, updated.IsFavorite);
    }

    [Fact]
    public void PatchWatchedStatus_PreservesFavoriteFlagBitBothWays()
    {
        const string rs = "\u001e";
        // flags = 32 (IsFavorite = true, SeenCount = 0), id = 77
        var json = $$"""
            {
              "version": "80",
              "movies": [{
                "title": "Test Movie",
                "year": "2024{{rs}}0{{rs}}120{{rs}}#US{{rs}}0{{rs}}0{{rs}}@0{{rs}}{{rs}}-1{{rs}}32{{rs}}1{{rs}}0{{rs}}0{{rs}}0{{rs}}77{{rs}}{{rs}}0",
                "genres": "D{{rs}}123456|0{{rs}}20240101{{rs}}{{rs}}0@0@0{{rs}}{{rs}}0{{rs}}{{rs}}{{rs}}{{rs}}999"
              }]
            }
            """;
        var utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        var bytes = utf16.GetPreamble().Concat(utf16.GetBytes(json)).ToArray();

        var marked = EmdbWatchedPatcher.PatchWatchedStatus(bytes, 77, watched: true, new DateOnly(2026, 12, 16));
        var parsedMarked = new EmdbParser().Parse(new MemoryStream(marked)).Entries.Single();
        Assert.Equal(1, parsedMarked.SeenCount);
        Assert.True(parsedMarked.IsFavorite);
        Assert.Equal(new DateOnly(2026, 12, 16), parsedMarked.DateLastWatched);

        var unmarked = EmdbWatchedPatcher.PatchWatchedStatus(marked, 77, watched: false, new DateOnly(2026, 12, 16));
        var parsedUnmarked = new EmdbParser().Parse(new MemoryStream(unmarked)).Entries.Single();
        Assert.Equal(0, parsedUnmarked.SeenCount);
        Assert.True(parsedUnmarked.IsFavorite);
        Assert.Null(parsedUnmarked.DateLastWatched);
    }

    [Fact]
    public void PatchWatchedStatus_UnknownId_ThrowsKeyNotFoundException()
    {
        var originalBytes = LoadRealFixtureBytes();

        Assert.Throws<KeyNotFoundException>(() =>
            EmdbWatchedPatcher.PatchWatchedStatus(originalBytes, 999999, watched: true, new DateOnly(2026, 12, 16)));
    }
}
