using Avalonia.Controls;
using MyMdb.app.ViewModels;

namespace MyMdb.app.Views;

public partial class SyncLogsView : ContentPage
{
    public SyncLogsView()
    {
        InitializeComponent();
    }

    private void LogsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox listBox
            || listBox.SelectedItem is not SyncLogItemViewModel selected
            || DataContext is not SyncLogsViewModel vm)
        {
            return;
        }

        listBox.SelectedItem = null;
        vm.SelectedLog = selected;
    }
}
