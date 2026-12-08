using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.ViewModels;

public sealed class CategoriesViewModel : ViewModelBase
{
    public CategoriesViewModel()
        : this(FinanceSeedDataService.Instance)
    {
    }

    public CategoriesViewModel(IFinanceSeedDataService seedData)
    {
        Categories = seedData.Categories;
    }

    public IReadOnlyList<Category> Categories { get; }
}
