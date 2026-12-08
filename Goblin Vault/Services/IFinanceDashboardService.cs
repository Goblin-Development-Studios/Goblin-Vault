using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IFinanceDashboardService
{
    event EventHandler? PlanChanged;

    FinanceDashboardSnapshot BuildSnapshot(
        IEnumerable<Transaction> transactions,
        int inboxCount);
}
