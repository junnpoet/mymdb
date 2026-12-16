using MyMdb.Core.Models;

namespace MyMdb.Core.Filtering;

public enum MediaTypeFilter
{
    All,
    Movies,
    Series,
}

public sealed record CatalogFilterCriteria
{
    public MediaTypeFilter MediaType { get; init; } = MediaTypeFilter.All;
    public string? SearchText { get; init; }
    public string? Director { get; init; }
    public string? Genre { get; init; }
    public string? CountryCode { get; init; }
    public int? Year { get; init; }

    public bool HasAdvancedFilters =>
        !string.IsNullOrWhiteSpace(Director)
        || !string.IsNullOrWhiteSpace(Genre)
        || !string.IsNullOrWhiteSpace(CountryCode)
        || Year is not null;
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
}
