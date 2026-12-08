using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class ClosePage : ContentPage
{
    public ClosePage()
    {
        InitializeComponent();
        BindingContext = new ChecksViewModel();
    }
}
