using Goblin_Vault.ViewModels;

namespace Goblin_Vault.Views;

public partial class CategoriesPage : ContentPage
{
    public CategoriesPage()
    {
        InitializeComponent();
        BindingContext = new CategoriesViewModel();
    }
}
