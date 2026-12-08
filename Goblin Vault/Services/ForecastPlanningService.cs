using System.Globalization;
using Goblin_Vault.Data;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class ForecastPlanningService : IForecastPlanningService
{
    private const string MonthlyIncomeDriver = "Monthly income";
    private const string FixedCostsDriver = "Fixed costs";
    private const string SavingsAllocationDriver = "Savings allocation";
    private const string VariableSpendBudgetDriver = "Variable spend budget";
    private const string VariableSpendDeltaDriver = "Variable spend delta %";
    private static readonly string[] RequiredDrivers =
    {
        MonthlyIncomeDriver,
        FixedCostsDriver,
        SavingsAllocationDriver,
        VariableSpendBudgetDriver,
        VariableSpendDeltaDriver
    };
    private static readonly IReadOnlyList<ForecastScenarioPreset> Presets = new[]
    {
        new ForecastScenarioPreset
        {
            Key = "base",
            Name = "Base",
            Detail = "Saved assumptions as-is."
        },
        new ForecastScenarioPreset
        {
            Key = "cautious",
            Name = "Cautious",
            Detail = "Stress case with lower income and higher costs.",
            IncomeAdjustmentPercent = -5m,
            FixedCostsAdjustmentPercent = 5m,
            VariableSpendDeltaAdjustmentPercent = 10m
        },
        new ForecastScenarioPreset
        {
            Key = "aggressive",
            Name = "Aggressive",
            Detail = "Stretch case with stronger income and tighter variable spend.",
            IncomeAdjustmentPercent = 5m,
            FixedCostsAdjustmentPercent = -3m,
            SavingsAllocationAdjustmentPercent = 5m,
            VariableSpendDeltaAdjustmentPercent = -8m
        }
    };

    private readonly IForecastAssumptionRepository _localRepository;
    private readonly IForecastAssumptionRepository _cloudRepository;
    private readonly List<ForecastAssumption> _assumptions;

    public static IForecastPlanningService Instance { get; } = new ForecastPlanningService(
        JsonForecastAssumptionRepository.Instance,
        FirebaseForecastAssumptionRepository.Instance);

    public ForecastPlanningService(IForecastAssumptionRepository repository)
        : this(repository, repository)
    {
    }

    public ForecastPlanningService(
        IForecastAssumptionRepository localRepository,
        IForecastAssumptionRepository cloudRepository)
    {
        _localRepository = localRepository;
        _cloudRepository = cloudRepository;
        _assumptions = localRepository.StoreExists
            ? localRepository.LoadAssumptions().Select(NormalizeAssumption).ToList()
            : CreateSeedAssumptions().ToList();

        if (!localRepository.StoreExists)
        {
            SaveAssumptions();
        }
    }

    public event EventHandler? ForecastChanged;

    public IReadOnlyList<ForecastAssumption> Assumptions => _assumptions;
    public IReadOnlyList<ForecastScenarioPreset> ScenarioPresets => Presets;
    public string StorePath => _localRepository.StorePath;
    public string CloudStorePath => _cloudRepository.StorePath;
    public string LastError
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_localRepository.LastError))
            {
                return _localRepository.LastError;
            }

            if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
            {
                return _cloudRepository.LastError;
            }

            return string.Empty;
        }
    }

    public string SyncStatus { get; private set; } = "Forecast assumptions are saved locally.";

    public ForecastAssumption? SaveAssumption(
        Guid? assumptionId,
        string driver,
        string value,
        string unit,
        DateOnly? appliesFrom,
        DateOnly? appliesTo,
        string sourceNotes,
        bool isActive)
    {
        var trimmedDriver = driver.Trim();
        var trimmedValue = value.Trim();

        if (string.IsNullOrWhiteSpace(trimmedDriver) ||
            string.IsNullOrWhiteSpace(trimmedValue))
        {
            return null;
        }

        if (appliesFrom is not null &&
            appliesTo is not null &&
            appliesFrom.Value > appliesTo.Value)
        {
            return null;
        }

        var existing = assumptionId.HasValue
            ? _assumptions.FirstOrDefault(assumption => assumption.Id == assumptionId.Value)
            : null;
        var savedAssumption = new ForecastAssumption
        {
            Id = existing?.Id ?? Guid.NewGuid(),
            Driver = trimmedDriver,
            Value = trimmedValue,
            Unit = unit.Trim(),
            AppliesFrom = appliesFrom,
            AppliesTo = appliesTo,
            SourceNotes = string.IsNullOrWhiteSpace(sourceNotes)
                ? null
                : sourceNotes.Trim(),
            IsActive = isActive,
            CreatedAt = existing?.CreatedAt ?? DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now
        };

        if (existing is not null)
        {
            var index = _assumptions.IndexOf(existing);
            _assumptions[index] = savedAssumption;
        }
        else
        {
            _assumptions.Add(savedAssumption);
        }

        SaveAssumptions();
        ForecastChanged?.Invoke(this, EventArgs.Empty);
        return savedAssumption;
    }

    public bool DeleteAssumption(Guid assumptionId)
    {
        var assumption = _assumptions.FirstOrDefault(item => item.Id == assumptionId);

        if (assumption is null)
        {
            return false;
        }

        _assumptions.Remove(assumption);
        SaveAssumptions();
        ForecastChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool PushAssumptionsToCloud()
    {
        var snapshot = SortAssumptions(_assumptions);
        _cloudRepository.SaveAssumptions(snapshot);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        SyncStatus = snapshot.Count == 1
            ? "1 forecast assumption pushed to Firebase."
            : $"{snapshot.Count} forecast assumptions pushed to Firebase.";
        return true;
    }

    public bool PullAssumptionsFromCloud()
    {
        var cloudAssumptions = _cloudRepository.LoadAssumptions();

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        var mergedAssumptions = MergeAssumptions(_assumptions, cloudAssumptions);
        ReplaceAssumptions(mergedAssumptions);
        SaveAssumptions();

        if (!string.IsNullOrWhiteSpace(_localRepository.LastError))
        {
            SyncStatus = _localRepository.LastError;
            return false;
        }

        _cloudRepository.SaveAssumptions(_assumptions);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        SyncStatus = cloudAssumptions.Count == 0
            ? "Firebase had no forecast assumptions; local assumptions were kept and pushed."
            : $"{_assumptions.Count} forecast assumptions synced from Firebase.";
        ForecastChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public ForecastOutlook BuildOutlook(MonthlyBudgetPlan plan, DateOnly forecastMonth)
    {
        return BuildOutlook(plan, forecastMonth, Presets[0]);
    }

    private ForecastOutlook BuildOutlook(
        MonthlyBudgetPlan plan,
        DateOnly forecastMonth,
        ForecastScenarioPreset preset)
    {
        var activeAssumptions = _assumptions
            .Where(assumption => IsActiveForMonth(assumption, forecastMonth))
            .ToArray();
        var monthlyIncomeChf = ApplyPercent(
            ResolveMoney(activeAssumptions, MonthlyIncomeDriver, plan.MonthlyIncomeChf),
            preset.IncomeAdjustmentPercent);
        var fixedCostsChf = ApplyPercent(
            ResolveMoney(activeAssumptions, FixedCostsDriver, plan.FixedCostsChf),
            preset.FixedCostsAdjustmentPercent);
        var savingsAllocationChf = ApplyPercent(
            ResolveMoney(activeAssumptions, SavingsAllocationDriver, plan.SavingsAllocationChf),
            preset.SavingsAllocationAdjustmentPercent);
        var variableSpendBudgetChf = ResolveMoney(
            activeAssumptions,
            VariableSpendBudgetDriver,
            plan.EffectiveVariableBudgetChf);
        var variableSpendDeltaPercent =
            ResolvePercent(activeAssumptions, VariableSpendDeltaDriver, 0m) +
            preset.VariableSpendDeltaAdjustmentPercent;
        var projectedVariableSpendChf = variableSpendBudgetChf * (1m + variableSpendDeltaPercent / 100m);
        var hasEnvelopePlan = monthlyIncomeChf > 0m ||
            fixedCostsChf > 0m ||
            savingsAllocationChf > 0m ||
            plan.IsConfigured;
        var projectedRestgeldChf = hasEnvelopePlan
            ? monthlyIncomeChf - fixedCostsChf - savingsAllocationChf - projectedVariableSpendChf
            : variableSpendBudgetChf - projectedVariableSpendChf;

        return new ForecastOutlook
        {
            ForecastMonth = forecastMonth,
            MonthlyIncomeChf = monthlyIncomeChf,
            FixedCostsChf = fixedCostsChf,
            SavingsAllocationChf = savingsAllocationChf,
            VariableSpendBudgetChf = variableSpendBudgetChf,
            VariableSpendDeltaPercent = variableSpendDeltaPercent,
            ProjectedVariableSpendChf = projectedVariableSpendChf,
            ProjectedRestgeldChf = projectedRestgeldChf,
            ActiveAssumptionCount = activeAssumptions.Length,
            HasPersonalAssumptions = _localRepository.StoreExists,
            SourceSummary = activeAssumptions.Length == 1
                ? "1 active forecast assumption"
                : $"{activeAssumptions.Length} active forecast assumptions"
        };
    }

    public IReadOnlyList<ForecastScenarioRow> BuildScenario(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount)
    {
        return BuildScenario(plan, startMonth, monthCount, Presets[0]);
    }

    public IReadOnlyList<ForecastScenarioRow> BuildScenario(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount,
        ForecastScenarioPreset preset)
    {
        var normalizedStart = new DateOnly(startMonth.Year, startMonth.Month, 1);
        var safeMonthCount = Math.Clamp(monthCount, 1, 60);
        var rows = new List<ForecastScenarioRow>();
        var cumulativeRestgeldChf = 0m;

        for (var offset = 0; offset < safeMonthCount; offset++)
        {
            var month = normalizedStart.AddMonths(offset);
            var outlook = BuildOutlook(plan, month, preset);
            cumulativeRestgeldChf += outlook.ProjectedRestgeldChf;
            rows.Add(new ForecastScenarioRow
            {
                Month = month,
                MonthlyIncomeChf = outlook.MonthlyIncomeChf,
                FixedCostsChf = outlook.FixedCostsChf,
                SavingsAllocationChf = outlook.SavingsAllocationChf,
                VariableSpendBudgetChf = outlook.VariableSpendBudgetChf,
                ProjectedVariableSpendChf = outlook.ProjectedVariableSpendChf,
                ProjectedRestgeldChf = outlook.ProjectedRestgeldChf,
                CumulativeRestgeldChf = cumulativeRestgeldChf,
                VariableSpendDeltaPercent = outlook.VariableSpendDeltaPercent,
                ActiveAssumptionCount = outlook.ActiveAssumptionCount
            });
        }

        return rows;
    }

    public IReadOnlyList<ForecastScenarioComparison> BuildScenarioComparisons(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount)
    {
        return Presets
            .Select(preset =>
            {
                var rows = BuildScenario(plan, startMonth, monthCount, preset);
                return new ForecastScenarioComparison
                {
                    Preset = preset,
                    TotalProjectedRestgeldChf = rows.Sum(row => row.ProjectedRestgeldChf),
                    FinalCumulativeRestgeldChf = rows.Count == 0
                        ? 0m
                        : rows.Last().CumulativeRestgeldChf,
                    WorstMonthlyRestgeldChf = rows.Count == 0
                        ? 0m
                        : rows.Min(row => row.ProjectedRestgeldChf),
                    ShortfallMonthCount = rows.Count(row => row.ProjectedRestgeldChf < 0m)
                };
            })
            .ToArray();
    }

    public IReadOnlyList<CheckResult> BuildGuardrails(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount)
    {
        return BuildGuardrails(plan, startMonth, monthCount, Presets[0]);
    }

    public IReadOnlyList<CheckResult> BuildGuardrails(
        MonthlyBudgetPlan plan,
        DateOnly startMonth,
        int monthCount,
        ForecastScenarioPreset preset)
    {
        var scenarioRows = BuildScenario(plan, startMonth, monthCount, preset);
        var checks = new List<CheckResult>();
        var windowNotes = FormatScenarioWindow(scenarioRows, startMonth);
        var shortfallCount = scenarioRows.Count(row => row.ProjectedRestgeldChf < 0m);
        var monthsWithoutAssumptions = scenarioRows.Count(row => row.ActiveAssumptionCount == 0);
        var missingDriverCount = RequiredDrivers.Count(driver =>
            !_assumptions.Any(assumption => assumption.Driver.Equals(driver, StringComparison.OrdinalIgnoreCase)));
        var pausedAssumptionCount = _assumptions.Count(assumption => !assumption.IsActive);

        if (_assumptions.Count == 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-assumptions-empty",
                "No forecast assumptions",
                CheckStatus.Warn,
                CheckSeverity.High,
                CheckBlockingLevel.Warning,
                0,
                "Settings",
                "Create forecast assumptions before relying on the scenario view.",
                windowNotes));
        }

        if (missingDriverCount > 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-required-drivers-missing",
                "Required forecast drivers missing",
                CheckStatus.Warn,
                CheckSeverity.Medium,
                CheckBlockingLevel.Warning,
                missingDriverCount,
                "Settings",
                "Restore income, fixed costs, savings, variable budget, and variable delta assumptions.",
                windowNotes));
        }

        if (pausedAssumptionCount > 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-assumptions-paused",
                "Paused forecast assumptions",
                CheckStatus.Warn,
                CheckSeverity.Low,
                CheckBlockingLevel.Warning,
                pausedAssumptionCount,
                "Settings",
                "Review paused assumptions and reactivate the ones needed for the forecast window.",
                windowNotes));
        }

        if (monthsWithoutAssumptions > 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-months-without-assumptions",
                "Forecast months without active assumptions",
                CheckStatus.Warn,
                CheckSeverity.High,
                CheckBlockingLevel.Warning,
                monthsWithoutAssumptions,
                "Forecast / Settings",
                "Extend assumption date windows so every forecast month has active inputs.",
                windowNotes));
        }

        if (shortfallCount > 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-negative-restgeld",
                "Future negative Restgeld",
                CheckStatus.Warn,
                CheckSeverity.Medium,
                CheckBlockingLevel.Warning,
                shortfallCount,
                "Forecast",
                "Adjust income, fixed costs, savings allocation, variable spend budget, or delta assumptions.",
                windowNotes));
        }

        if (checks.Count == 0)
        {
            checks.Add(CreateForecastCheck(
                "forecast-guardrails-clean",
                "Forecast guardrails clean",
                CheckStatus.Pass,
                CheckSeverity.Low,
                CheckBlockingLevel.Informational,
                null,
                "Forecast",
                "Forecast assumptions cover the scenario window and no negative Restgeld months are projected.",
                windowNotes));
        }

        return checks;
    }

    private void SaveAssumptions()
    {
        _localRepository.SaveAssumptions(SortAssumptions(_assumptions));
        _assumptions.Clear();
        _assumptions.AddRange(SortAssumptions(_localRepository.LoadAssumptions().Select(NormalizeAssumption)));
        SyncStatus = string.IsNullOrWhiteSpace(_localRepository.LastError)
            ? "Forecast assumptions are saved locally."
            : _localRepository.LastError;
    }

    private static IReadOnlyList<ForecastAssumption> CreateSeedAssumptions()
    {
        var now = DateTimeOffset.Now;

        return new[]
        {
            CreateSeedAssumption(MonthlyIncomeDriver, "0", "CHF", "Add income once forecast planning becomes personal.", now),
            CreateSeedAssumption(FixedCostsDriver, "0", "CHF", "Add fixed costs once forecast planning becomes personal.", now),
            CreateSeedAssumption(SavingsAllocationDriver, "0", "CHF", "Add planned savings once forecast planning becomes personal.", now),
            CreateSeedAssumption(
                VariableSpendBudgetDriver,
                WorkbookBaseline.MonthlySpendBaselineChf.ToString(CultureInfo.InvariantCulture),
                "CHF",
                "Workbook monthly spend baseline.",
                now),
            CreateSeedAssumption(VariableSpendDeltaDriver, "0", "%", "Neutral forecast scenario.", now)
        };
    }

    private static ForecastAssumption CreateSeedAssumption(
        string driver,
        string value,
        string unit,
        string notes,
        DateTimeOffset now)
    {
        return new ForecastAssumption
        {
            Driver = driver,
            Value = value,
            Unit = unit,
            SourceNotes = notes,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static ForecastAssumption NormalizeAssumption(ForecastAssumption assumption)
    {
        return new ForecastAssumption
        {
            Id = assumption.Id,
            Driver = assumption.Driver,
            Value = assumption.Value,
            Unit = assumption.Unit,
            AppliesFrom = assumption.AppliesFrom,
            AppliesTo = assumption.AppliesTo,
            SourceNotes = assumption.SourceNotes,
            IsActive = assumption.IsActive,
            CreatedAt = assumption.CreatedAt == default ? DateTimeOffset.Now : assumption.CreatedAt,
            UpdatedAt = assumption.UpdatedAt == default ? DateTimeOffset.Now : assumption.UpdatedAt
        };
    }

    private static bool IsActiveForMonth(ForecastAssumption assumption, DateOnly month)
    {
        if (!assumption.IsActive)
        {
            return false;
        }

        var monthStart = new DateOnly(month.Year, month.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        return (assumption.AppliesFrom is null || assumption.AppliesFrom.Value <= monthEnd) &&
            (assumption.AppliesTo is null || assumption.AppliesTo.Value >= monthStart);
    }

    private static decimal ResolveMoney(
        IReadOnlyList<ForecastAssumption> assumptions,
        string driver,
        decimal fallback)
    {
        return TryFindDecimal(assumptions, driver, out var parsed)
            ? parsed
            : fallback;
    }

    private static decimal ResolvePercent(
        IReadOnlyList<ForecastAssumption> assumptions,
        string driver,
        decimal fallback)
    {
        return TryFindDecimal(assumptions, driver, out var parsed)
            ? parsed
            : fallback;
    }

    private static decimal ApplyPercent(decimal value, decimal adjustmentPercent)
    {
        return value * (1m + adjustmentPercent / 100m);
    }

    private static bool TryFindDecimal(
        IReadOnlyList<ForecastAssumption> assumptions,
        string driver,
        out decimal parsed)
    {
        var assumption = assumptions
            .Where(item => item.Driver.Equals(driver, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.UpdatedAt)
            .FirstOrDefault();

        if (assumption is not null &&
            (decimal.TryParse(assumption.Value, NumberStyles.Number, CultureInfo.CurrentCulture, out parsed) ||
                decimal.TryParse(assumption.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out parsed)))
        {
            return true;
        }

        parsed = 0m;
        return false;
    }

    private static IReadOnlyList<ForecastAssumption> SortAssumptions(IEnumerable<ForecastAssumption> assumptions)
    {
        return assumptions
            .OrderBy(assumption => assumption.Driver)
            .ThenBy(assumption => assumption.AppliesFrom ?? DateOnly.MinValue)
            .ToArray();
    }

    private void ReplaceAssumptions(IEnumerable<ForecastAssumption> assumptions)
    {
        _assumptions.Clear();
        _assumptions.AddRange(SortAssumptions(assumptions.Select(NormalizeAssumption)));
    }

    private static IReadOnlyList<ForecastAssumption> MergeAssumptions(
        IEnumerable<ForecastAssumption> localAssumptions,
        IEnumerable<ForecastAssumption> cloudAssumptions)
    {
        var merged = new Dictionary<Guid, ForecastAssumption>();

        foreach (var assumption in localAssumptions.Concat(cloudAssumptions).Select(NormalizeAssumption))
        {
            if (!merged.TryGetValue(assumption.Id, out var existing) ||
                assumption.UpdatedAt > existing.UpdatedAt)
            {
                merged[assumption.Id] = assumption;
            }
        }

        return SortAssumptions(merged.Values);
    }

    private static CheckResult CreateForecastCheck(
        string code,
        string name,
        CheckStatus status,
        CheckSeverity severity,
        CheckBlockingLevel blockingLevel,
        decimal? count,
        string whereToFix,
        string fixHint,
        string notes)
    {
        return new CheckResult
        {
            Status = status,
            Count = count,
            WhereToFix = whereToFix,
            Notes = notes,
            Definition = new CheckDefinition
            {
                Code = code,
                Name = name,
                Severity = severity,
                BlockingLevel = blockingLevel,
                FixHint = fixHint
            }
        };
    }

    private static string FormatScenarioWindow(
        IReadOnlyList<ForecastScenarioRow> scenarioRows,
        DateOnly startMonth)
    {
        if (scenarioRows.Count == 0)
        {
            return startMonth.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        }

        return $"{scenarioRows.First().MonthDisplay} to {scenarioRows.Last().MonthDisplay}";
    }
}
