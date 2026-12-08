using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class InboxPage : ContentPage
{
    public InboxViewModel ViewModel { get; } = new();

    public InboxPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }
}
