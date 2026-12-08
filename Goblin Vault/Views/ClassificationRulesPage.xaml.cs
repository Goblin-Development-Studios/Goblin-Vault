using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class ClassificationRulesPage : ContentPage
{
    public ClassificationRulesViewModel ViewModel { get; } = new();

    public ClassificationRulesPage()
    {
        InitializeComponent();
        BindingContext = ViewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        ViewModel.RefreshRules();
    }
}
