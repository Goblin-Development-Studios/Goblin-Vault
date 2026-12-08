using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class HomePage : ContentPage
{
    public HomePage()
    {
        InitializeComponent();
        BindingContext = new HomeViewModel();
    }
}
