using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class ForecastPage : ContentPage
{
    public ForecastPage()
    {
        InitializeComponent();
        BindingContext = new ForecastViewModel();
    }
}
