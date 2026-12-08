using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class SetupPage : ContentPage
{
    public SetupPage()
    {
        InitializeComponent();
        BindingContext = new SetupViewModel();
    }
}
