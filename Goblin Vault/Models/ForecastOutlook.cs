namespace Goblin_Vault.Models;

public sealed class ForecastOutlook
{
    public DateOnly ForecastMonth { get; init; }
    public decimal MonthlyIncomeChf { get; init; }
    public decimal FixedCostsChf { get; init; }
    public decimal SavingsAllocationChf { get; init; }
    public decimal VariableSpendBudgetChf { get; init; }
    public decimal VariableSpendDeltaPercent { get; init; }
    public decimal ProjectedVariableSpendChf { get; init; }
    public decimal ProjectedRestgeldChf { get; init; }
    public int ActiveAssumptionCount { get; init; }
    public bool HasPersonalAssumptions { get; init; }
    public string SourceSummary { get; init; } = string.Empty;

    public string ForecastMonthDisplay => ForecastMonth.ToString("MMMM yyyy");
    public string ProjectedVariableSpendDisplay => $"CHF {ProjectedVariableSpendChf:N2}";
    public string ProjectedRestgeldDisplay => $"CHF {ProjectedRestgeldChf:N2}";
    public string VariableSpendDeltaDisplay => $"{VariableSpendDeltaPercent:N1}%";
}
