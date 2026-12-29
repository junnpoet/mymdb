using MyMdb.Core.Models;

namespace MyMdb.Core.Filtering;

public enum MediaTypeFilter
{
    All,
    Movies,
    Series,
}

public enum CatalogSortField
{
    DateAdded,
    ReleaseYear,
}

public enum SortDirection
{
    Descending,
    Ascending,
}

public sealed record CatalogFilterCriteria
{
    public MediaTypeFilter MediaType { get; init; } = MediaTypeFilter.All;
    public string? SearchText { get; init; }
    public string? Director { get; init; }
    public string? Genre { get; init; }
    public string? CountryCode { get; init; }
    public int? Year { get; init; }
    public bool ExcludeWatched { get; init; }

    public bool HasAdvancedFilters =>
        MediaType != MediaTypeFilter.All
        || !string.IsNullOrWhiteSpace(Director)
        || !string.IsNullOrWhiteSpace(Genre)
        || !string.IsNullOrWhiteSpace(CountryCode)
        || Year is not null
        || ExcludeWatched;
}

public static class CatalogFilter
{
    public static bool Matches(MediaEntry entry, CatalogFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(criteria);

        if (criteria.MediaType == MediaTypeFilter.Movies && entry.IsTvSeries)
        {
            return false;
        }

        if (criteria.MediaType == MediaTypeFilter.Series && !entry.IsTvSeries)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(criteria.Director))
        {
            var director = criteria.Director.Trim();
            if (!entry.Directors.Any(d => string.Equals(d, director, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(criteria.Genre))
        {
            var genre = criteria.Genre.Trim();
            if (!entry.Genres.Any(g => string.Equals(g, genre, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(criteria.CountryCode))
        {
            var country = criteria.CountryCode.Trim();
            if (!string.Equals(entry.CountryCode, country, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (criteria.Year is { } year && entry.Year != year)
        {
            return false;
        }

        if (criteria.ExcludeWatched && (entry.SeenCount > 0 || entry.DateLastWatched is not null))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(criteria.SearchText))
        {
            var query = criteria.SearchText.Trim();
            var matchesText =
                entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (entry.OriginalTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                || entry.Directors.Any(d => d.Contains(query, StringComparison.OrdinalIgnoreCase))
                || entry.Cast.Any(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

            if (!matchesText)
            {
                return false;
            }
        }

        return true;
    }

    public static List<MediaEntry> Sort(
        IEnumerable<MediaEntry> entries,
        CatalogSortField sortField,
        SortDirection direction) =>
        Sort(entries, static entry => entry, sortField, direction);

    public static List<T> Sort<T>(
        IEnumerable<T> items,
        Func<T, MediaEntry> entrySelector,
        CatalogSortField sortField,
        SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(entrySelector);

        var list = items.ToList();
        list.Sort((a, b) => Compare(entrySelector(a), entrySelector(b), sortField, direction));
        return list;
    }

    public static int Compare(
        MediaEntry left,
        MediaEntry right,
        CatalogSortField sortField,
        SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var dir = direction == SortDirection.Descending ? -1 : 1;

        var primary = sortField switch
        {
            CatalogSortField.DateAdded => CompareNullable(left.DateAdded, right.DateAdded, dir),
            CatalogSortField.ReleaseYear => CompareNullable(left.Year, right.Year, dir),
            _ => 0,
        };

        if (primary != 0)
        {
            return primary;
        }

        if (sortField == CatalogSortField.ReleaseYear)
        {
            var addedTie = CompareNullable(left.DateAdded, right.DateAdded, dir);
            if (addedTie != 0)
            {
                return addedTie;
            }
        }

        return dir * left.Id.CompareTo(right.Id);
    }

    private static int CompareNullable<T>(T? left, T? right, int dir)
        where T : struct, IComparable<T>
    {
        if (left is null && right is null)
        {
            return 0;
        }

        if (left is null)
        {
            return 1;
        }

        if (right is null)
        {
            return -1;
        }

        return dir * left.Value.CompareTo(right.Value);
    }
}
