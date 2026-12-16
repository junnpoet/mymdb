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
    private const int PageSize = 20;
    private const int MaxConcurrentPosterDownloads = 6;

    private static readonly FilterOption AllDirectorsOption = new(null, "Todos los directores");
    private static readonly FilterOption AllGenresOption = new(null, "Todos los géneros");
    private static readonly FilterOption AllCountriesOption = new(null, "Todos los países");

    private readonly CatalogService _catalogService;
    private List<MediaItemViewModel> _allItems = new();
    private List<MediaItemViewModel> _filteredAll = new();
    private IReadOnlyList<CollectionInfo> _collections = Array.Empty<CollectionInfo>();
    private CancellationTokenSource? _pageLoadCts;
    private bool _loaded;

    private FilterOption _selectedDirector = AllDirectorsOption;
    private FilterOption _selectedGenre = AllGenresOption;
    private FilterOption _selectedCountry = AllCountriesOption;
    private int? _selectedYear;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial MediaTypeFilter SelectedMediaType { get; set; } = MediaTypeFilter.All;

    [ObservableProperty]
    public partial bool IsFilterModalOpen { get; set; }

    [ObservableProperty]
    public partial FilterOption DraftDirector { get; set; } = AllDirectorsOption;

    [ObservableProperty]
    public partial FilterOption DraftGenre { get; set; } = AllGenresOption;

    [ObservableProperty]
    public partial FilterOption DraftCountry { get; set; } = AllCountriesOption;

    [ObservableProperty]
    public partial int MinAvailableYear { get; set; } = 1900;

    [ObservableProperty]
    public partial int MaxAvailableYear { get; set; } = DateTime.Now.Year;

    [ObservableProperty]
    public partial int? DraftYear { get; set; }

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

    public bool IsAllSelected => SelectedMediaType == MediaTypeFilter.All;
    public bool IsMoviesSelected => SelectedMediaType == MediaTypeFilter.Movies;
    public bool IsSeriesSelected => SelectedMediaType == MediaTypeFilter.Series;

    public bool HasActiveFilters => BuildCriteria().HasAdvancedFilters;
    public bool ShowLoadMoreButton => HasMoreItems && !IsLoadingMore;
    public bool SupportsSignOut => _catalogService.SupportsSignOut;

    public ObservableCollection<FilterOption> AvailableDirectors { get; } = new() { AllDirectorsOption };
    public ObservableCollection<FilterOption> AvailableGenres { get; } = new() { AllGenresOption };
    public ObservableCollection<FilterOption> AvailableCountries { get; } = new() { AllCountriesOption };
    public ObservableCollection<MediaItemViewModel> FilteredEntries { get; } = new();

    public HomeViewModel()
        : this(CatalogService.CreateDefault())
    {
    }

    public HomeViewModel(CatalogService catalogService)
    {
        _catalogService = catalogService;
    }

    partial void OnHasMoreItemsChanged(bool value) => OnPropertyChanged(nameof(ShowLoadMoreButton));
    partial void OnIsLoadingMoreChanged(bool value) => OnPropertyChanged(nameof(ShowLoadMoreButton));

    partial void OnSelectedMediaTypeChanged(MediaTypeFilter value)
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(IsMoviesSelected));
        OnPropertyChanged(nameof(IsSeriesSelected));
    }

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
    private async Task SetFilterAsync(string filter)
    {
        var parsed = filter switch
        {
            "Movies" => MediaTypeFilter.Movies,
            "Series" => MediaTypeFilter.Series,
            _ => MediaTypeFilter.All,
        };

        if (SelectedMediaType == parsed)
        {
            return;
        }

        SelectedMediaType = parsed;
        await ApplyFiltersAsync();
    }

    [RelayCommand]
    private void OpenFilterModal()
    {
        DraftDirector = _selectedDirector;
        DraftGenre = _selectedGenre;
        DraftCountry = _selectedCountry;
        DraftYear = _selectedYear;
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
        DraftDirector = AllDirectorsOption;
        DraftGenre = AllGenresOption;
        DraftCountry = AllCountriesOption;
        DraftYear = null;
    }

    [RelayCommand]
    private void ClearDraftYear()
    {
        DraftYear = null;
    }

    [RelayCommand]
    private async Task ApplyFilterModalAsync()
    {
        _selectedDirector = DraftDirector ?? AllDirectorsOption;
        _selectedGenre = DraftGenre ?? AllGenresOption;
        _selectedCountry = DraftCountry ?? AllCountriesOption;
        _selectedYear = DraftYear;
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
        new(item.Entry, _collections, _catalogService);

    private CatalogFilterCriteria BuildCriteria()
    {
        return new CatalogFilterCriteria
        {
            MediaType = SelectedMediaType,
            SearchText = SearchText,
            Director = _selectedDirector.Value,
            Genre = _selectedGenre.Value,
            CountryCode = _selectedCountry.Value,
            Year = _selectedYear,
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

        ReplaceOptions(AvailableDirectors, AllDirectorsOption, directors, ref _selectedDirector);

        var genres = _allItems
            .SelectMany(e => e.Entry.Genres)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(g => new FilterOption(g, SpanishLabels.Genre(g)))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase);

        ReplaceOptions(AvailableGenres, AllGenresOption, genres, ref _selectedGenre);

        var countries = _allItems
            .Select(e => e.Entry.CountryCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new FilterOption(c, SpanishLabels.Country(c)))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase);

        ReplaceOptions(AvailableCountries, AllCountriesOption, countries, ref _selectedCountry);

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

    private static void ReplaceOptions(
        ObservableCollection<FilterOption> target,
        FilterOption allOption,
        IEnumerable<FilterOption> items,
        ref FilterOption selected)
    {
        var previousValue = selected.Value;
        target.Clear();
        target.Add(allOption);
        foreach (var item in items)
        {
            target.Add(item);
        }

        selected = target.FirstOrDefault(o => string.Equals(o.Value, previousValue, StringComparison.OrdinalIgnoreCase))
            ?? allOption;
    }

    private async Task ApplyFiltersAsync()
    {
        _pageLoadCts?.Cancel();
        _pageLoadCts?.Dispose();
        _pageLoadCts = new CancellationTokenSource();
        var token = _pageLoadCts.Token;

        var criteria = BuildCriteria();
        _filteredAll = _allItems
            .Where(item => CatalogFilter.Matches(item.Entry, criteria))
            .ToList();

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
