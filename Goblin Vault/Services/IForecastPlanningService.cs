using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IForecastPlanningService
{
    event EventHandler? ForecastChanged;

    IReadOnlyList<ForecastAssumption> Assumptions { get; }
    IReadOnlyList<ForecastScenarioPreset> ScenarioPresets { get; }
    string StorePath { get; }
    string CloudStorePath { get; }
    string LastError { get; }
    string SyncStatus { get; }

    ForecastAssumption? SaveAssumption(
        Guid? assumptionId,
        string driver,
        string value,
        string unit,
        DateOnly? appliesFrom,
        DateOnly? appliesTo,
        string sourceNotes,
        bool isActive);

    bool DeleteAssumption(Guid assumptionId);
    bool PushAssumptionsToCloud();
    bool PullAssumptionsFromCloud();
    ForecastOutlook BuildOutlook(MonthlyBudgetPlan plan, DateOnly forecastMonth);
    IReadOnlyList<ForecastScenarioRow> BuildScenario(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount);
    IReadOnlyList<ForecastScenarioRow> BuildScenario(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount,
        ForecastScenarioPreset preset);
    IReadOnlyList<ForecastScenarioComparison> BuildScenarioComparisons(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount);
    IReadOnlyList<CheckResult> BuildGuardrails(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount);
    IReadOnlyList<CheckResult> BuildGuardrails(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount,
        ForecastScenarioPreset preset);
}
