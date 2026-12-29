using MyMdb.Core.Filtering;
using MyMdb.Core.Models;

namespace MyMdb.Core.Tests;

public sealed class CatalogFilterTests
{
    private static MediaEntry MakeEntry(
        int id,
        string title,
        bool isTvSeries = false,
        int? year = 2020,
        DateOnly? dateAdded = null,
        DateOnly? dateLastWatched = null,
        int seenCount = 0,
        string? countryCode = "US",
        IReadOnlyList<string>? genres = null,
        IReadOnlyList<string>? directors = null,
        IReadOnlyList<CastMember>? cast = null,
        string? originalTitle = null) =>
        new()
        {
            Id = id,
            Title = title,
            OriginalTitle = originalTitle,
            IsTvSeries = isTvSeries,
            Year = year,
            DateAdded = dateAdded,
            DateLastWatched = dateLastWatched,
            SeenCount = seenCount,
            CountryCode = countryCode,
            Genres = genres ?? [],
            Languages = [],
            Directors = directors ?? [],
            Writers = [],
            Composers = [],
            Cast = cast ?? [],
        };

    [Fact]
    public void HasAdvancedFilters_IsFalseWhenNoModalFilterIsSet()
    {
        var criteria = new CatalogFilterCriteria
        {
            MediaType = MediaTypeFilter.All,
            SearchText = "dune",
        };

        Assert.False(criteria.HasAdvancedFilters);
    }

    [Theory]
    [InlineData(MediaTypeFilter.Movies, null, null, null, null, false)]
    [InlineData(MediaTypeFilter.Series, null, null, null, null, false)]
    [InlineData(MediaTypeFilter.All, "Denis Villeneuve", null, null, null, false)]
    [InlineData(MediaTypeFilter.All, null, "Sci-Fi", null, null, false)]
    [InlineData(MediaTypeFilter.All, null, null, "AR", null, false)]
    [InlineData(MediaTypeFilter.All, null, null, null, 2024, false)]
    [InlineData(MediaTypeFilter.All, null, null, null, null, true)]
    public void HasAdvancedFilters_IsTrueWhenAnyModalFilterIsSet(
        MediaTypeFilter mediaType,
        string? director,
        string? genre,
        string? countryCode,
        int? year,
        bool excludeWatched)
    {
        var criteria = new CatalogFilterCriteria
        {
            MediaType = mediaType,
            Director = director,
            Genre = genre,
            CountryCode = countryCode,
            Year = year,
            ExcludeWatched = excludeWatched,
        };

        Assert.True(criteria.HasAdvancedFilters);
    }

    [Fact]
    public void Matches_FiltersByMediaType()
    {
        var movie = MakeEntry(1, "Dune", isTvSeries: false);
        var series = MakeEntry(2, "Breaking Bad", isTvSeries: true);

        Assert.True(CatalogFilter.Matches(movie, new CatalogFilterCriteria { MediaType = MediaTypeFilter.All }));
        Assert.True(CatalogFilter.Matches(series, new CatalogFilterCriteria { MediaType = MediaTypeFilter.All }));

        Assert.True(CatalogFilter.Matches(movie, new CatalogFilterCriteria { MediaType = MediaTypeFilter.Movies }));
        Assert.False(CatalogFilter.Matches(series, new CatalogFilterCriteria { MediaType = MediaTypeFilter.Movies }));

        Assert.False(CatalogFilter.Matches(movie, new CatalogFilterCriteria { MediaType = MediaTypeFilter.Series }));
        Assert.True(CatalogFilter.Matches(series, new CatalogFilterCriteria { MediaType = MediaTypeFilter.Series }));
    }

    [Fact]
    public void Matches_FiltersByDirectorGenreCountryAndYear()
    {
        var target = MakeEntry(
            1,
            "Relatos salvajes",
            year: 2014,
            countryCode: "AR",
            genres: ["Comedy", "Drama", "Thriller"],
            directors: ["Damián Szifron"]);

        var other = MakeEntry(
            2,
            "Dune",
            year: 2021,
            countryCode: "US",
            genres: ["Sci-Fi", "Drama"],
            directors: ["Denis Villeneuve"]);

        var criteria = new CatalogFilterCriteria
        {
            Director = "damián szifron",
            Genre = "drama",
            CountryCode = "ar",
            Year = 2014,
        };

        Assert.True(CatalogFilter.Matches(target, criteria));
        Assert.False(CatalogFilter.Matches(other, criteria));
    }

    [Fact]
    public void Matches_CombinesSearchTextWithAdvancedFilters()
    {
        var entry = MakeEntry(
            1,
            "El secreto de sus ojos",
            originalTitle: "The Secret in Their Eyes",
            year: 2009,
            countryCode: "AR",
            genres: ["Crime", "Drama"],
            directors: ["Juan José Campanella"],
            cast: [new CastMember { Name = "Ricardo Darín", Character = "Benjamín Espósito" }]);

        var matching = new CatalogFilterCriteria
        {
            SearchText = "Darín",
            CountryCode = "AR",
            Year = 2009,
        };

        var nonMatchingYear = matching with { Year = 2010 };
        var nonMatchingText = matching with { SearchText = "Viggo" };

        Assert.True(CatalogFilter.Matches(entry, matching));
        Assert.False(CatalogFilter.Matches(entry, nonMatchingYear));
        Assert.False(CatalogFilter.Matches(entry, nonMatchingText));
    }

    [Fact]
    public void Matches_ExcludeWatched_FiltersOutEntriesWithSeenCountOrWatchedDate()
    {
        var unwatched = MakeEntry(1, "Unwatched");
        var seenByCount = MakeEntry(2, "Seen By Count", seenCount: 1);
        var seenByDate = MakeEntry(3, "Seen By Date", dateLastWatched: new DateOnly(2025, 1, 10));

        var criteria = new CatalogFilterCriteria { ExcludeWatched = true };

        Assert.True(CatalogFilter.Matches(unwatched, criteria));
        Assert.False(CatalogFilter.Matches(seenByCount, criteria));
        Assert.False(CatalogFilter.Matches(seenByDate, criteria));
    }

    [Fact]
    public void Sort_ByDateAdded_OrdersNewestOrOldestFirstWithIdTieBreakerAndNullsLast()
    {
        var older = MakeEntry(1, "Older", dateAdded: new DateOnly(2024, 1, 10));
        var sameDayFirst = MakeEntry(10, "Same Day First", dateAdded: new DateOnly(2025, 5, 1));
        var sameDaySecond = MakeEntry(12, "Same Day Second", dateAdded: new DateOnly(2025, 5, 1));
        var missingDate = MakeEntry(99, "Missing Date", dateAdded: null);

        var input = new[] { older, missingDate, sameDayFirst, sameDaySecond };

        var descending = CatalogFilter.Sort(input, CatalogSortField.DateAdded, SortDirection.Descending);
        Assert.Equal([12, 10, 1, 99], descending.Select(e => e.Id));

        var ascending = CatalogFilter.Sort(input, CatalogSortField.DateAdded, SortDirection.Ascending);
        Assert.Equal([1, 10, 12, 99], ascending.Select(e => e.Id));
    }

    [Fact]
    public void Sort_ByReleaseYear_OrdersByYearWithDateAddedTieBreakerAndNullsLast()
    {
        var classic = MakeEntry(1, "Classic", year: 1983, dateAdded: new DateOnly(2024, 4, 15));
        var recentEarly = MakeEntry(2, "Recent Early", year: 2024, dateAdded: new DateOnly(2024, 5, 1));
        var recentLate = MakeEntry(3, "Recent Late", year: 2024, dateAdded: new DateOnly(2025, 2, 1));
        var missingYear = MakeEntry(4, "Missing Year", year: null, dateAdded: new DateOnly(2026, 1, 1));

        var input = new[] { missingYear, classic, recentEarly, recentLate };

        var descending = CatalogFilter.Sort(input, CatalogSortField.ReleaseYear, SortDirection.Descending);
        Assert.Equal([3, 2, 1, 4], descending.Select(e => e.Id));

        var ascending = CatalogFilter.Sort(input, CatalogSortField.ReleaseYear, SortDirection.Ascending);
        Assert.Equal([1, 2, 3, 4], ascending.Select(e => e.Id));
    }
}
