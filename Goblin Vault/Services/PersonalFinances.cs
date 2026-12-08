using Goblin_Vault.Models;
namespace Goblin_Vault.Services;
public static class PersonalFinances
{
    public static FinanceProfileStore Instance => AccountData.Get(() => new FinanceProfileStore(
        Path.Combine(AccountData.DirectoryPath, "finance-profile.json"), new FinanceProfile {
            Categories = StarterExpenseCategories.Create(), Region = L.Current
        }));
}
