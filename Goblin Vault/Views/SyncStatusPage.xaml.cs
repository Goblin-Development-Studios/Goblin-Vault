using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class SyncStatusPage : ContentPage
{
    public SyncStatusPage()
    {
        InitializeComponent();
        BindingContext = new SyncStatusViewModel();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        if (BindingContext is SyncStatusViewModel viewModel)
        {
            viewModel.Refresh();
        }
    }
}
