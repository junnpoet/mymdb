using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyMdb.Core.SyncLogs;

namespace MyMdb.app.ViewModels;

public sealed record SyncLogItemViewModel(SyncLogEntry Entry)
{
    public string Title => Entry.Title;
    public string Summary => Entry.Summary;
    public string Details => Entry.Details;
    public string TimestampText => Entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string DirectionLabel => Entry.Direction == SyncOperationDirection.Upload ? "↑ Subida" : "↓ Descarga";
    public string DirectionColor => Entry.Direction == SyncOperationDirection.Upload ? "#7B1FA2" : "#1565C0";
    public string StatusLabel => Entry.Succeeded ? "OK" : "Error";
    public string StatusColor => Entry.Succeeded ? "#2E7D32" : "#C62828";
}

public sealed partial class SyncLogsViewModel : ViewModelBase
{
    private readonly SyncLogStore _store;

    [ObservableProperty]
    public partial SyncLogItemViewModel? SelectedLog { get; set; }

    public bool IsDetailModalOpen => SelectedLog is not null;
    public bool HasLogs => Logs.Count > 0;
    public bool IsEmpty => Logs.Count == 0;

    public ObservableCollection<SyncLogItemViewModel> Logs { get; } = new();

    public SyncLogsViewModel(SyncLogStore store)
    {
        _store = store;
        Refresh();
    }

    partial void OnSelectedLogChanged(SyncLogItemViewModel? value) =>
        OnPropertyChanged(nameof(IsDetailModalOpen));

    [RelayCommand]
    public void Refresh()
    {
        Logs.Clear();
        foreach (var entry in _store.GetEntries())
        {
            Logs.Add(new SyncLogItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasLogs));
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void CloseDetailModal()
    {
        SelectedLog = null;
    }

    [RelayCommand]
    private void ClearLogs()
    {
        SelectedLog = null;
        _store.Clear();
        Refresh();
    }
}
