using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyMdb.app.Services;
using MyMdb.Core.Filtering;
using MyMdb.Core.Models;

namespace MyMdb.app.ViewModels;

public sealed record FilterOption(string? Value, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class HomeViewModel : ViewModelBase
{
    private const int PageSize = 21;
    private const int MaxConcurrentPosterDownloads = 6;

    private readonly CatalogService _catalogService;
    private List<MediaItemViewModel> _allItems = new();
    private List<MediaItemViewModel> _filteredAll = new();
    private IReadOnlyList<CollectionInfo> _collections = Array.Empty<CollectionInfo>();
    private CancellationTokenSource? _pageLoadCts;
    private bool _loaded;

    private FilterOption? _selectedDirector;
    private FilterOption? _selectedGenre;
    private FilterOption? _selectedCountry;
    private int? _selectedYear;
    private bool _excludeWatched;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    [ObservableProperty]
    public partial MediaTypeFilter SelectedMediaType { get; set; } = MediaTypeFilter.All;

    [ObservableProperty]
    public partial MediaTypeFilter DraftMediaType { get; set; } = MediaTypeFilter.All;

    [ObservableProperty]
    public partial bool IsGridView { get; set; } = true;

    [ObservableProperty]
    public partial CatalogSortField SelectedSortField { get; set; } = CatalogSortField.DateAdded;

    [ObservableProperty]
    public partial SortDirection SelectedSortDirection { get; set; } = SortDirection.Descending;

    [ObservableProperty]
    public partial bool IsFilterModalOpen { get; set; }

    [ObservableProperty]
    public partial string DraftDirectorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DraftGenreText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DraftCountryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int MinAvailableYear { get; set; } = 1900;

    [ObservableProperty]
    public partial int MaxAvailableYear { get; set; } = DateTime.Now.Year;

    [ObservableProperty]
    public partial int? DraftYear { get; set; }

    [ObservableProperty]
    public partial bool DraftExcludeWatched { get; set; }

    public bool HasDraftDirector => !string.IsNullOrWhiteSpace(DraftDirectorText);
    public bool HasDraftGenre => !string.IsNullOrWhiteSpace(DraftGenreText);
    public bool HasDraftCountry => !string.IsNullOrWhiteSpace(DraftCountryText);
    public bool HasDraftYear => DraftYear is not null;

    [ObservableProperty]
    public partial bool NeedsGoogleDriveAuth { get; set; }

    [ObservableProperty]
    public partial bool IsConnecting { get; set; }

    [ObservableProperty]
    public partial bool IsSignOutConfirmOpen { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool HasMoreItems { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Cargando catálogo...";

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public bool IsDraftAllSelected => DraftMediaType == MediaTypeFilter.All;
    public bool IsDraftMoviesSelected => DraftMediaType == MediaTypeFilter.Movies;
    public bool IsDraftSeriesSelected => DraftMediaType == MediaTypeFilter.Series;

    public bool IsListView => !IsGridView;

    public string SortFieldLabel => SelectedSortField switch
    {
        CatalogSortField.ReleaseYear => "F. Estreno",
        _ => "F. Adición",
    };

    public bool IsSortByDateAdded => SelectedSortField == CatalogSortField.DateAdded;
    public bool IsSortByReleaseYear => SelectedSortField == CatalogSortField.ReleaseYear;
    public bool IsSortDescending => SelectedSortDirection == SortDirection.Descending;
    public bool IsSortAscending => SelectedSortDirection == SortDirection.Ascending;
    public string SortDirectionToolTip => IsSortDescending
        ? "Orden descendente (más recientes primero)"
        : "Orden ascendente (más antiguos primero)";

    public bool HasActiveFilters => BuildCriteria().HasAdvancedFilters;
    public bool ShowLoadMoreButton => HasMoreItems && !IsLoadingMore;
    public bool SupportsSignOut => _catalogService.SupportsSignOut;

    public ObservableCollection<FilterOption> AvailableDirectors { get; } = new();
    public ObservableCollection<FilterOption> AvailableGenres { get; } = new();
    public ObservableCollection<FilterOption> AvailableCountries { get; } = new();
    public ObservableCollection<MediaItemViewModel> FilteredEntries { get; } = new();

    public HomeViewModel()
        : this(CatalogService.CreateDefault())
    {
    }

    public HomeViewModel(CatalogService catalogService)
    {
        _catalogService = catalogService;
    }

    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(HasSearchText));

    partial void OnHasMoreItemsChanged(bool value) => OnPropertyChanged(nameof(ShowLoadMoreButton));
    partial void OnIsLoadingMoreChanged(bool value) => OnPropertyChanged(nameof(ShowLoadMoreButton));

    partial void OnIsGridViewChanged(bool value) => OnPropertyChanged(nameof(IsListView));

    partial void OnSelectedSortFieldChanged(CatalogSortField value)
    {
        OnPropertyChanged(nameof(SortFieldLabel));
        OnPropertyChanged(nameof(IsSortByDateAdded));
        OnPropertyChanged(nameof(IsSortByReleaseYear));
    }

    partial void OnSelectedSortDirectionChanged(SortDirection value)
    {
        OnPropertyChanged(nameof(IsSortDescending));
        OnPropertyChanged(nameof(IsSortAscending));
        OnPropertyChanged(nameof(SortDirectionToolTip));
    }

    partial void OnDraftMediaTypeChanged(MediaTypeFilter value)
    {
        OnPropertyChanged(nameof(IsDraftAllSelected));
        OnPropertyChanged(nameof(IsDraftMoviesSelected));
        OnPropertyChanged(nameof(IsDraftSeriesSelected));
    }

    partial void OnDraftDirectorTextChanged(string value) => OnPropertyChanged(nameof(HasDraftDirector));
    partial void OnDraftGenreTextChanged(string value) => OnPropertyChanged(nameof(HasDraftGenre));
    partial void OnDraftCountryTextChanged(string value) => OnPropertyChanged(nameof(HasDraftCountry));
    partial void OnDraftYearChanged(int? value) => OnPropertyChanged(nameof(HasDraftYear));

    public async Task InitializeAsync()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        if (_catalogService.RequiresAuthentication)
        {
            NeedsGoogleDriveAuth = true;
            IsLoading = false;
            return;
        }

        await LoadCoreAsync(forceRefresh: false);
    }

    [RelayCommand]
    private async Task ConnectGoogleDriveAsync()
    {
        if (IsConnecting)
        {
            return;
        }

        IsConnecting = true;
        ErrorMessage = null;

        try
        {
            var succeeded = await LoadCoreAsync(forceRefresh: true);
            if (succeeded && !_catalogService.RequiresAuthentication)
            {
                NeedsGoogleDriveAuth = false;
            }
        }
        finally
        {
            IsConnecting = false;
        }
    }

    [RelayCommand]
    private void RequestSignOut()
    {
        IsSignOutConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelSignOut()
    {
        IsSignOutConfirmOpen = false;
    }

    [RelayCommand]
    private void ConfirmSignOut()
    {
        IsSignOutConfirmOpen = false;
        _pageLoadCts?.Cancel();
        _catalogService.SignOut();
        ErrorMessage = null;
        NeedsGoogleDriveAuth = true;
    }

    [RelayCommand]
    private Task SyncAsync() => LoadCoreAsync(forceRefresh: true);

    [RelayCommand]
    private Task SearchAsync() => ApplyFiltersAsync();

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        if (string.IsNullOrEmpty(SearchText))
        {
            return;
        }

        SearchText = string.Empty;
        await ApplyFiltersAsync();
    }

    [RelayCommand]
    private void SetViewMode(string mode)
    {
        IsGridView = string.Equals(mode, "Grid", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task SetSortFieldAsync(string field)
    {
        var parsed = string.Equals(field, "ReleaseYear", StringComparison.OrdinalIgnoreCase)
            ? CatalogSortField.ReleaseYear
            : CatalogSortField.DateAdded;

        if (SelectedSortField == parsed)
        {
            return;
        }

        SelectedSortField = parsed;
        await ApplyFiltersAsync();
    }

    [RelayCommand]
    private async Task ToggleSortDirectionAsync()
    {
        SelectedSortDirection = SelectedSortDirection == SortDirection.Descending
            ? SortDirection.Ascending
            : SortDirection.Descending;
        await ApplyFiltersAsync();
    }

    [RelayCommand]
    private void SetDraftMediaType(string filter)
    {
        DraftMediaType = filter switch
        {
            "Movies" => MediaTypeFilter.Movies,
            "Series" => MediaTypeFilter.Series,
            _ => MediaTypeFilter.All,
        };
    }

    [RelayCommand]
    private void OpenFilterModal()
    {
        DraftMediaType = SelectedMediaType;
        DraftDirectorText = _selectedDirector?.Label ?? string.Empty;
        DraftGenreText = _selectedGenre?.Label ?? string.Empty;
        DraftCountryText = _selectedCountry?.Label ?? string.Empty;
        DraftYear = _selectedYear;
        DraftExcludeWatched = _excludeWatched;
        IsFilterModalOpen = true;
    }

    [RelayCommand]
    private void CancelFilterModal()
    {
        IsFilterModalOpen = false;
    }

    [RelayCommand]
    private void ClearDraftFilters()
    {
        DraftMediaType = MediaTypeFilter.All;
        DraftDirectorText = string.Empty;
        DraftGenreText = string.Empty;
        DraftCountryText = string.Empty;
        DraftYear = null;
        DraftExcludeWatched = false;
    }

    [RelayCommand]
    private void ClearDraftDirector() => DraftDirectorText = string.Empty;

    [RelayCommand]
    private void ClearDraftGenre() => DraftGenreText = string.Empty;

    [RelayCommand]
    private void ClearDraftCountry() => DraftCountryText = string.Empty;

    [RelayCommand]
    private void ClearDraftYear()
    {
        DraftYear = null;
    }

    [RelayCommand]
    private async Task ApplyFilterModalAsync()
    {
        SelectedMediaType = DraftMediaType;
        _selectedDirector = ResolveOption(AvailableDirectors, DraftDirectorText);
        _selectedGenre = ResolveOption(AvailableGenres, DraftGenreText);
        _selectedCountry = ResolveOption(AvailableCountries, DraftCountryText);
        _selectedYear = DraftYear;
        _excludeWatched = DraftExcludeWatched;
        IsFilterModalOpen = false;
        OnPropertyChanged(nameof(HasActiveFilters));
        await ApplyFiltersAsync();
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsLoadingMore || !HasMoreItems)
        {
            return;
        }

        var token = _pageLoadCts?.Token ?? CancellationToken.None;
        await LoadNextPageAsync(token);
    }

    public DetailViewModel CreateDetailViewModel(MediaItemViewModel item) =>
        new(item.Entry, _collections, _catalogService, (watched, watchedDate) =>
        {
            item.ApplyWatchedState(watched, watchedDate);
            if (_excludeWatched && watched)
            {
                _filteredAll.Remove(item);
                FilteredEntries.Remove(item);
                HasMoreItems = FilteredEntries.Count < _filteredAll.Count;
                UpdateStatusText();
            }
        });

    public SyncLogsViewModel CreateSyncLogsViewModel() =>
        new(_catalogService.SyncLogs);

    private CatalogFilterCriteria BuildCriteria()
    {
        return new CatalogFilterCriteria
        {
            MediaType = SelectedMediaType,
            SearchText = SearchText,
            Director = _selectedDirector?.Value,
            Genre = _selectedGenre?.Value,
            CountryCode = _selectedCountry?.Value,
            Year = _selectedYear,
            ExcludeWatched = _excludeWatched,
        };
    }

    private async Task<bool> LoadCoreAsync(bool forceRefresh)
    {
        IsLoading = true;
        ErrorMessage = null;
        StatusText = forceRefresh
            ? $"Sincronizando con {_catalogService.SourceLabel}..."
            : $"Cargando desde {_catalogService.SourceLabel}...";

        try
        {
            var catalog = await _catalogService.LoadCatalogAsync(forceRefresh);
            _collections = catalog.Collections;
            _allItems = catalog.Entries
                .OrderByDescending(e => e.DateAdded ?? DateOnly.MinValue)
                .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(e => new MediaItemViewModel(e, _catalogService))
                .ToList();

            PopulateFilterOptions();
            await ApplyFiltersAsync();
            return true;
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Autenticación cancelada.";
            StatusText = "Autenticación cancelada";
            return false;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusText = "Error al cargar el catálogo";
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void PopulateFilterOptions()
    {
        var directors = _allItems
            .SelectMany(e => e.Entry.Directors)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new FilterOption(d, d));

        ReplaceOptions(AvailableDirectors, directors, ref _selectedDirector);

        var genres = _allItems
            .SelectMany(e => e.Entry.Genres)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(g => new FilterOption(g, SpanishLabels.Genre(g)))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase);

        ReplaceOptions(AvailableGenres, genres, ref _selectedGenre);

        var countries = _allItems
            .Select(e => e.Entry.CountryCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new FilterOption(c, SpanishLabels.Country(c)))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase);

        ReplaceOptions(AvailableCountries, countries, ref _selectedCountry);

        var years = _allItems
            .Where(e => e.Entry.Year is not null)
            .Select(e => e.Entry.Year!.Value)
            .ToList();

        if (years.Count > 0)
        {
            MinAvailableYear = years.Min();
            MaxAvailableYear = years.Max();
        }
        else
        {
            MinAvailableYear = 1900;
            MaxAvailableYear = DateTime.Now.Year;
        }

        if (_selectedYear is { } selectedYear
            && (selectedYear < MinAvailableYear || selectedYear > MaxAvailableYear))
        {
            _selectedYear = null;
        }

        DraftYear = _selectedYear;
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    private static FilterOption? ResolveOption(
        ObservableCollection<FilterOption> options,
        string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return options.FirstOrDefault(o =>
                   string.Equals(o.Label, trimmed, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(o.Value, trimmed, StringComparison.OrdinalIgnoreCase))
               ?? options.FirstOrDefault(o =>
                   o.Label.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static void ReplaceOptions(
        ObservableCollection<FilterOption> target,
        IEnumerable<FilterOption> items,
        ref FilterOption? selected)
    {
        var previousValue = selected?.Value;
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }

        selected = string.IsNullOrEmpty(previousValue)
            ? null
            : target.FirstOrDefault(o => string.Equals(o.Value, previousValue, StringComparison.OrdinalIgnoreCase));
    }

    private async Task ApplyFiltersAsync()
    {
        _pageLoadCts?.Cancel();
        _pageLoadCts?.Dispose();
        _pageLoadCts = new CancellationTokenSource();
        var token = _pageLoadCts.Token;

        var criteria = BuildCriteria();
        var matched = _allItems.Where(item => CatalogFilter.Matches(item.Entry, criteria));
        _filteredAll = CatalogFilter.Sort(matched, static item => item.Entry, SelectedSortField, SelectedSortDirection);

        FilteredEntries.Clear();
        HasMoreItems = _filteredAll.Count > 0;
        UpdateStatusText();

        if (_filteredAll.Count > 0)
        {
            await LoadNextPageAsync(token);
        }
    }

    private async Task LoadNextPageAsync(CancellationToken cancellationToken)
    {
        var startIndex = FilteredEntries.Count;
        var batch = _filteredAll.Skip(startIndex).Take(PageSize).ToList();
        if (batch.Count == 0)
        {
            HasMoreItems = false;
            return;
        }

        IsLoadingMore = true;
        await Task.Yield();
        try
        {
            using var semaphore = new SemaphoreSlim(MaxConcurrentPosterDownloads);
            var tasks = batch.Select(async item =>
            {
                await semaphore.WaitAsync(cancellationToken);
                try
                {
                    await item.EnsurePosterLoadedAsync(cancellationToken);
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(tasks);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            foreach (var item in batch)
            {
                FilteredEntries.Add(item);
            }

            HasMoreItems = FilteredEntries.Count < _filteredAll.Count;
            UpdateStatusText();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer filter/search request.
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private void UpdateStatusText()
    {
        StatusText = _filteredAll.Count == _allItems.Count
            ? $"{FilteredEntries.Count} de {_allItems.Count} títulos"
            : $"{FilteredEntries.Count} de {_filteredAll.Count} resultados ({_allItems.Count} en total)";
    }
}
