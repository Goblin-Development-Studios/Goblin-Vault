namespace Goblin_Vault.Models;

public sealed class ForecastScenarioComparison
{
    public ForecastScenarioPreset Preset { get; init; } = new();
    public decimal TotalProjectedRestgeldChf { get; init; }
    public decimal FinalCumulativeRestgeldChf { get; init; }
    public decimal WorstMonthlyRestgeldChf { get; init; }
    public int ShortfallMonthCount { get; init; }

    public string Name => Preset.Name;
    public string Detail => Preset.Detail;
    public string AdjustmentDisplay => Preset.AdjustmentDisplay;
    public string TotalProjectedRestgeldDisplay => $"CHF {TotalProjectedRestgeldChf:N2}";
    public string FinalCumulativeRestgeldDisplay => $"CHF {FinalCumulativeRestgeldChf:N2}";
    public string WorstMonthlyRestgeldDisplay => $"CHF {WorstMonthlyRestgeldChf:N2}";
    public string ShortfallDisplay => ShortfallMonthCount == 0
        ? "No shortfall months"
        : ShortfallMonthCount == 1
            ? "1 shortfall month"
            : $"{ShortfallMonthCount} shortfall months";
}
