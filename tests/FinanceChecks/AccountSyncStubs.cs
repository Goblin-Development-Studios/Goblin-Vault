using Goblin_Vault.Models;
namespace Microsoft.Maui.Dispatching
{
    public interface IDispatcher { IDispatcherTimer CreateTimer(); }
    public interface IDispatcherTimer { TimeSpan Interval { get; set; } event EventHandler Tick; void Start(); void Stop(); }
}
namespace Goblin_Vault.Services
{
    public static class PersonalFinances
    {
        public static FinanceProfileStore Instance => AccountData.Get(() => new FinanceProfileStore(Path.Combine(AccountData.DirectoryPath, "finance-profile.json"),
            new FinanceProfile { Categories = [new Category { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Name = "Food" }] }));
    }
    public sealed class FinanceWorkspaceService
    {
        public static FinanceWorkspaceService Instance => AccountData.Get(() => new FinanceWorkspaceService());
        public event EventHandler? TransactionsChanged;
        public bool ReloadTransactions() { TransactionsChanged?.Invoke(this, EventArgs.Empty); return true; }
    }
    public sealed class SavingsGoalService
    {
        public static SavingsGoalService Instance => AccountData.Get(() => new SavingsGoalService());
        public event EventHandler? GoalsChanged;
        public void Reload() => GoalsChanged?.Invoke(this, EventArgs.Empty);
    }
}
