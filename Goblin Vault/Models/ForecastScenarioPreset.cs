namespace Goblin_Vault.Models;

public sealed class ForecastScenarioPreset
{
    public string Key { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public decimal IncomeAdjustmentPercent { get; init; }
    public decimal FixedCostsAdjustmentPercent { get; init; }
    public decimal SavingsAllocationAdjustmentPercent { get; init; }
    public decimal VariableSpendDeltaAdjustmentPercent { get; init; }

    public string AdjustmentDisplay =>
        $"Income {FormatPercent(IncomeAdjustmentPercent)}, fixed {FormatPercent(FixedCostsAdjustmentPercent)}, savings {FormatPercent(SavingsAllocationAdjustmentPercent)}, variable delta {FormatPercent(VariableSpendDeltaAdjustmentPercent)}";

    private static string FormatPercent(decimal value)
    {
        return value >= 0m
            ? $"+{value:N1}%"
            : $"{value:N1}%";
    }
}
