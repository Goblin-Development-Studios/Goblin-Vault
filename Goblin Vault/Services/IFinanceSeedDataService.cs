using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IFinanceSeedDataService
{
    IReadOnlyList<Category> Categories { get; }
    IReadOnlyList<CheckResult> CheckResults { get; }
    IReadOnlyList<DashboardMetric> DashboardMetrics { get; }
    IReadOnlyList<MonthPeriod> MonthPeriods { get; }
    IReadOnlyList<SavingsGoal> SavingsGoals { get; }
    IReadOnlyList<Transaction> RecentTransactions { get; }
}
