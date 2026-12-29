using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyMdb.app.Services;
using MyMdb.Core.Models;
using MyMdb.Core.Parsing;

namespace MyMdb.app.ViewModels;

public sealed record DetailLinkItem(string Label, string DisplayText, Uri NavigateUri);

public sealed partial class DetailViewModel : ViewModelBase
{
    private readonly CatalogService _catalogService;
    private readonly Action<bool, DateOnly?>? _onWatchedChanged;
    private readonly bool _initialIsWatched;
    private bool _committed;

    public MediaEntry Entry { get; }

    [ObservableProperty]
    public partial Bitmap? Backdrop { get; set; }

    [ObservableProperty]
    public partial Bitmap? Poster { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingImages { get; set; } = true;

    [ObservableProperty]
    public partial bool IsWatched { get; set; }

    public string WatchToggleLabel => IsWatched ? "✓ Vista" : "Marcar como vista";
    public bool HasPendingWatchedChange => IsWatched != _initialIsWatched;

    public string Title => Entry.Title;
    public bool IsTvSeries => Entry.IsTvSeries;
    public string? OriginalTitle => Entry.OriginalTitle;
    public bool HasOriginalTitle => !string.IsNullOrWhiteSpace(Entry.OriginalTitle)
        && !string.Equals(Entry.OriginalTitle, Entry.Title, StringComparison.OrdinalIgnoreCase);

    public string? Tagline => Entry.Tagline;
    public bool HasTagline => !string.IsNullOrWhiteSpace(Entry.Tagline);

    public string? Plot => Entry.Plot;
    public bool HasPlot => !string.IsNullOrWhiteSpace(Entry.Plot);

    public string? Comments => Entry.Comments;
    public bool HasComments => !string.IsNullOrWhiteSpace(Entry.Comments);

    public string? CollectionName { get; }
    public bool HasCollection => !string.IsNullOrWhiteSpace(CollectionName);

    public string SummaryMeta { get; }
    public string RatingsLine { get; }
    public bool HasRatings => !string.IsNullOrEmpty(RatingsLine);

    public string WatchStatusLine => BuildWatchStatusLine();
    public bool HasLastWatched => IsWatched;
    public string LastWatchedText => IsWatched
        ? $"Última vez: {(Entry.DateLastWatched ?? DateOnly.FromDateTime(DateTime.Now)):yyyy-MM-dd}"
        : string.Empty;
    public string GenresText => string.Join(", ", Entry.Genres.Select(SpanishLabels.Genre));
    public bool HasGenres => Entry.Genres.Count > 0;

    public string LanguagesText => string.Join(", ", Entry.Languages.Select(SpanishLabels.Language));
    public bool HasLanguages => Entry.Languages.Count > 0;

    public string DirectorsText => string.Join(", ", Entry.Directors);
    public bool HasDirectors => Entry.Directors.Count > 0;

    public string WritersText => string.Join(", ", Entry.Writers);
    public bool HasWriters => Entry.Writers.Count > 0;

    public string ComposersText => string.Join(", ", Entry.Composers);
    public bool HasComposers => Entry.Composers.Count > 0;

    public string? Studio => Entry.Studio;
    public bool HasStudio => !string.IsNullOrWhiteSpace(Entry.Studio);

    public string? Certification => Entry.Certification;
    public bool HasCertification => !string.IsNullOrWhiteSpace(Entry.Certification);

    public IReadOnlyList<DetailLinkItem> Links { get; }
    public string? PlainLocation { get; }
    public bool HasPlainLocation => !string.IsNullOrWhiteSpace(PlainLocation);
    public bool HasLinks => Links.Count > 0 || HasPlainLocation;

    public IReadOnlyList<CastMemberViewModel> Cast { get; }
    public bool HasCast => Cast.Count > 0;

    public DetailViewModel(
        MediaEntry entry,
        IReadOnlyList<CollectionInfo> collections,
        CatalogService catalogService,
        Action<bool, DateOnly?>? onWatchedChanged = null)
    {
        Entry = entry;
        _catalogService = catalogService;
        _onWatchedChanged = onWatchedChanged;
        _initialIsWatched = entry.SeenCount > 0 || entry.DateLastWatched is not null;
        IsWatched = _initialIsWatched;

        CollectionName = entry.CollectionId is null
            ? null
            : collections.FirstOrDefault(c => c.Id == entry.CollectionId)?.Name;

        var meta = new List<string>();
        if (entry.Year is { } year)
        {
            meta.Add(year.ToString());
        }

        if (entry.IsTvSeries)
        {
            var tvLabel = string.IsNullOrEmpty(entry.SeasonsRange)
                ? "Serie"
                : $"Serie · Temporadas {entry.SeasonsRange}";
            if (entry.EpisodeCount is { } eps)
            {
                tvLabel += $" ({eps} ep.)";
            }

            meta.Add(tvLabel);
        }
        else if (entry.RuntimeMinutes is { } runtime)
        {
            meta.Add($"{runtime} min");
        }

        if (!string.IsNullOrEmpty(entry.CountryCode))
        {
            meta.Add(entry.CountryCode);
        }

        SummaryMeta = string.Join(" · ", meta);

        var ratings = new List<string>();
        if (entry.ImdbRating is { } imdb)
        {
            var votes = entry.ImdbVotes is { } v ? $" ({v:N0} votos)" : string.Empty;
            ratings.Add($"IMDb ★ {imdb:F1}{votes}");
        }

        if (entry.Metascore is { } metaScore)
        {
            ratings.Add($"Metascore {metaScore}");
        }

        RatingsLine = string.Join("  ·  ", ratings);

        var links = new List<DetailLinkItem>();
        if (ExternalUri.TryParseHttp(entry.TrailerUrl, out var trailerUri))
        {
            links.Add(new DetailLinkItem("Tráiler", entry.TrailerUrl!.Trim(), trailerUri));
        }

        if (ExternalUri.TryParseHttp(entry.WebLink, out var webUri))
        {
            links.Add(new DetailLinkItem("Sitio web", entry.WebLink!.Trim(), webUri));
        }

        if (ExternalUri.TryParseHttp(entry.Location, out var locationUri))
        {
            links.Add(new DetailLinkItem("Ubicación", entry.Location!.Trim(), locationUri));
        }
        else if (!string.IsNullOrWhiteSpace(entry.Location))
        {
            PlainLocation = entry.Location.Trim();
        }

        Links = links;

        Cast = entry.Cast
            .Select(c => new CastMemberViewModel(c, catalogService))
            .ToList();

        _ = LoadImagesAsync();
    }

    partial void OnIsWatchedChanged(bool value)
    {
        OnPropertyChanged(nameof(WatchToggleLabel));
        OnPropertyChanged(nameof(WatchStatusLine));
        OnPropertyChanged(nameof(HasLastWatched));
        OnPropertyChanged(nameof(LastWatchedText));
        OnPropertyChanged(nameof(HasPendingWatchedChange));
    }

    [RelayCommand]
    private void ToggleWatched()
    {
        IsWatched = !IsWatched;
    }

    public void CommitPendingChangesOnExit()
    {
        if (_committed || !HasPendingWatchedChange)
        {
            return;
        }

        _committed = true;
        var targetWatched = IsWatched;
        var watchedDate = DateOnly.FromDateTime(DateTime.Now);

        _onWatchedChanged?.Invoke(targetWatched, targetWatched ? watchedDate : null);

        _ = Task.Run(async () =>
        {
            try
            {
                await _catalogService.UpdateWatchedStatusAsync(
                    Entry.Id,
                    Entry.Title,
                    targetWatched,
                    watchedDate);
            }
            catch
            {
                // Errors are already recorded in SyncLogStore by the data source.
            }
        });
    }

    private string BuildWatchStatusLine()
    {
        var status = new List<string>();
        if (IsWatched)
        {
            var count = Entry.SeenCount > 0 ? Entry.SeenCount : 1;
            status.Add($"Vista ({count}x)");
        }
        else
        {
            status.Add("Sin ver");
        }

        if (Entry.DateAdded is { } added)
        {
            status.Add($"Agregada: {added:yyyy-MM-dd}");
        }

        if (Entry.IsFavorite)
        {
            status.Add("Favorita");
        }

        return string.Join(" · ", status);
    }

    private async Task LoadImagesAsync()
    {
        try
        {
            var backdropTask = _catalogService.LoadImageAsync("Backdrops", Entry.MediaFileName, 760);
            var posterTask = _catalogService.LoadImageAsync("Posters", Entry.MediaFileName, 260);

            await Task.WhenAll(backdropTask, posterTask);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Backdrop = backdropTask.Result;
                Poster = posterTask.Result;
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsLoadingImages = false);
        }
    }
}
