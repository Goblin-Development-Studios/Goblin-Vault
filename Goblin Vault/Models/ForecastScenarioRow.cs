namespace Goblin_Vault.Models;

public sealed class ForecastScenarioRow
{
    public DateOnly Month { get; init; }
    public decimal MonthlyIncomeChf { get; init; }
    public decimal FixedCostsChf { get; init; }
    public decimal SavingsAllocationChf { get; init; }
    public decimal VariableSpendBudgetChf { get; init; }
    public decimal ProjectedVariableSpendChf { get; init; }
    public decimal ProjectedRestgeldChf { get; init; }
    public decimal CumulativeRestgeldChf { get; init; }
    public decimal VariableSpendDeltaPercent { get; init; }
    public int ActiveAssumptionCount { get; init; }

    public string MonthDisplay => Month.ToString("MMMM yyyy");
    public string IncomeDisplay => $"CHF {MonthlyIncomeChf:N2}";
    public string FixedCostsDisplay => $"CHF {FixedCostsChf:N2}";
    public string SavingsAllocationDisplay => $"CHF {SavingsAllocationChf:N2}";
    public string ProjectedVariableSpendDisplay => $"CHF {ProjectedVariableSpendChf:N2}";
    public string ProjectedRestgeldDisplay => $"CHF {ProjectedRestgeldChf:N2}";
    public string CumulativeRestgeldDisplay => $"CHF {CumulativeRestgeldChf:N2}";
    public string VariableSpendDeltaDisplay => $"{VariableSpendDeltaPercent:N1}%";
    public string ActiveAssumptionDisplay => ActiveAssumptionCount == 1
        ? "1 assumption"
        : $"{ActiveAssumptionCount} assumptions";
    public string StatusDisplay => ProjectedRestgeldChf < 0m
        ? "Shortfall"
        : "Positive";
}
