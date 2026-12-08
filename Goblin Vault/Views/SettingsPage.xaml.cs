using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class SettingsPage : ContentPage
{
    public SettingsViewModel ViewModel { get; } = new();

    public SettingsPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }
}
