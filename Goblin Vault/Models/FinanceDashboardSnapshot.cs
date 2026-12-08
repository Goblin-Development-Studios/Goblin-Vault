namespace Goblin_Vault.Models;

public sealed class FinanceDashboardSnapshot
{
    public Guid MonthPeriodId { get; init; }
    public int PeriodYear { get; init; }
    public int PeriodMonth { get; init; }
    public string PeriodLabel { get; init; } = string.Empty;
    public string PeriodDetail { get; init; } = string.Empty;
    public string ModelStatus { get; init; } = string.Empty;
    public string CloseReadiness { get; init; } = string.Empty;
    public string NextCloseDue { get; init; } = string.Empty;
    public decimal SpendChf { get; init; }
    public decimal RestgeldChf { get; init; }
    public decimal MonthlyBaselineChf { get; init; }
    public decimal MonthlyIncomeChf { get; init; }
    public decimal FixedCostsChf { get; init; }
    public decimal SavingsAllocationChf { get; init; }
    public string PlanSource { get; init; } = string.Empty;
    public bool IsBudgetPlanConfigured { get; init; }
    public int ApprovedTransactionCount { get; init; }
    public int InboxCount { get; init; }
    public int OpenSignalCount { get; init; }
    public IReadOnlyList<DashboardMetric> Metrics { get; init; } = Array.Empty<DashboardMetric>();
    public IReadOnlyList<CategorySpendSummary> CategoryTotals { get; init; } = Array.Empty<CategorySpendSummary>();
    public IReadOnlyList<CheckResult> CloseSignals { get; init; } = Array.Empty<CheckResult>();

    public string SpendDisplay => $"CHF {SpendChf:N2}";
    public string RestgeldDisplay => $"CHF {RestgeldChf:N2}";
    public string MonthlyBaselineDisplay => $"CHF {MonthlyBaselineChf:N2}";
    public string PlanSourceDisplay => IsBudgetPlanConfigured
        ? PlanSource
        : $"{PlanSource}; personalize in Settings";
    public bool HasCategoryTotals => CategoryTotals.Count > 0;
    public bool HasNoCategoryTotals => !HasCategoryTotals;
    public string EmptyCategoryMessage => "No approved transactions in this dashboard month yet.";
}
