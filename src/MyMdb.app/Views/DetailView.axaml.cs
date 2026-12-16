using Avalonia;
using Avalonia.Controls;
using MyMdb.app.ViewModels;

namespace MyMdb.app.Views;

public partial class DetailView : ContentPage
{
    public DetailView()
    {
        InitializeComponent();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is DetailViewModel vm)
        {
            vm.CommitPendingChangesOnExit();
        }

        base.OnDetachedFromVisualTree(e);
    }
}
