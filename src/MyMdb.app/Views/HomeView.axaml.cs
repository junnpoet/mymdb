using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using MyMdb.app.ViewModels;

namespace MyMdb.app.Views;

public partial class HomeView : ContentPage
{
    private IInputPane? _inputPane;

    public HomeView()
    {
        InitializeComponent();
    }

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        AttachInputPane();

        if (DataContext is HomeViewModel vm)
        {
            await vm.InitializeAsync();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachInputPane();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachInputPane()
    {
        DetachInputPane();
        _inputPane = TopLevel.GetTopLevel(this)?.InputPane;
        if (_inputPane is null)
        {
            return;
        }

        _inputPane.StateChanged += InputPane_StateChanged;
        UpdateModalKeyboardInset(_inputPane.OccludedRect.Height);
    }

    private void DetachInputPane()
    {
        if (_inputPane is null)
        {
            return;
        }

        _inputPane.StateChanged -= InputPane_StateChanged;
        _inputPane = null;
    }

    private void InputPane_StateChanged(object? sender, InputPaneStateEventArgs e)
    {
        UpdateModalKeyboardInset(e.EndRect.Height);
    }

    private void UpdateModalKeyboardInset(double occludedHeight)
    {
        FilterModalOverlay.Padding = occludedHeight > 0
            ? new Thickness(0, 0, 0, occludedHeight)
            : default;
    }

    private void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is HomeViewModel vm)
        {
            vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void CatalogList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox listBox
            || listBox.SelectedItem is not MediaItemViewModel selected
            || DataContext is not HomeViewModel vm
            || Navigation is null)
        {
            return;
        }

        listBox.SelectedItem = null;
        Focus();

        await Navigation.PushAsync(new DetailView
        {
            DataContext = vm.CreateDetailViewModel(selected),
        });
    }
}
