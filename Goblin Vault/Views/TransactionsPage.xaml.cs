using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class TransactionsPage : ContentPage
{
    public TransactionsViewModel ViewModel { get; } = new();

    public TransactionsPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        ViewModel.ApplyPendingNavigation();
    }
}
