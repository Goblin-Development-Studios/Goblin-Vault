using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class ReceiptsPage : ContentPage
{
    public ReceiptsViewModel ViewModel { get; } = new();

    public ReceiptsPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }
}
