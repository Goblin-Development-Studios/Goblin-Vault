using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class GoalsPage : ContentPage
{
    public GoalsViewModel ViewModel { get; } = new();

    public GoalsPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }
}
