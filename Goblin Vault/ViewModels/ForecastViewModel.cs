using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class ForecastViewModel : ViewModelBase
{
    private readonly IForecastPlanningService _forecastPlanningService;
    private readonly BudgetPlanSettings _budgetPlanSettings;
    private string _selectedHorizon;
    private string _startMonthText;
    private ForecastScenarioPreset _selectedScenarioPreset;
    private string _forecastFeedback = string.Empty;
    private bool _showStorageDetails;

    public ForecastViewModel()
        : this(ForecastPlanningService.Instance, BudgetPlanSettings.Instance)
    {
    }

    public ForecastViewModel(
        IForecastPlanningService forecastPlanningService,
        BudgetPlanSettings budgetPlanSettings)
    {
        _forecastPlanningService = forecastPlanningService;
        _budgetPlanSettings = budgetPlanSettings;
        HorizonOptions = new[] { "6 months", "12 months", "18 months", "24 months" };
        ScenarioPresets = forecastPlanningService.ScenarioPresets;
        _selectedHorizon = HorizonOptions[1];
        _selectedScenarioPreset = ScenarioPresets.First();
        var nextMonth = DateOnly.FromDateTime(DateTime.Today).AddMonths(1);
        _startMonthText = $"{nextMonth.Year:D4}-{nextMonth.Month:D2}";
        ScenarioRows = new ObservableCollection<ForecastScenarioRow>();
        ScenarioComparisons = new ObservableCollection<ForecastScenarioComparison>();
        ForecastChecks = new ObservableCollection<CheckResult>();
        RefreshScenarioCommand = new Command(() => RefreshScenario(showFeedback: true));
        ToggleStorageDetailsCommand = new Command(ToggleStorageDetails);
        _forecastPlanningService.ForecastChanged += (_, _) => RefreshScenario();
        _budgetPlanSettings.PlanChanged += (_, _) => RefreshScenario();
        RefreshScenario();
    }

    public IReadOnlyList<string> HorizonOptions { get; }
    public IReadOnlyList<ForecastScenarioPreset> ScenarioPresets { get; }
    public ObservableCollection<ForecastScenarioRow> ScenarioRows { get; }
    public ObservableCollection<ForecastScenarioComparison> ScenarioComparisons { get; }
    public ObservableCollection<CheckResult> ForecastChecks { get; }
    public ICommand RefreshScenarioCommand { get; }
    public ICommand ToggleStorageDetailsCommand { get; }

    public string SelectedHorizon
    {
        get => _selectedHorizon;
        set
        {
            var normalizedValue = string.IsNullOrWhiteSpace(value)
                ? HorizonOptions[1]
                : value;

            if (SetProperty(ref _selectedHorizon, normalizedValue))
            {
                RefreshScenario();
            }
        }
    }

    public string StartMonthText
    {
        get => _startMonthText;
        set => SetProperty(ref _startMonthText, value);
    }

    public ForecastScenarioPreset SelectedScenarioPreset
    {
        get => _selectedScenarioPreset;
        set
        {
            var normalizedValue = value ?? ScenarioPresets.First();

            if (SetProperty(ref _selectedScenarioPreset, normalizedValue))
            {
                RefreshScenario();
            }
        }
    }

    public string ScenarioSummary
    {
        get
        {
            if (ScenarioRows.Count == 0)
            {
                return "No forecast rows";
            }

            var first = ScenarioRows.First().MonthDisplay;
            var last = ScenarioRows.Last().MonthDisplay;
            return $"{ScenarioRows.Count} months from {first} to {last}";
        }
    }

    public string AssumptionSummary => _forecastPlanningService.Assumptions.Count == 1
        ? "1 saved assumption"
        : $"{_forecastPlanningService.Assumptions.Count} saved assumptions";

    public string SelectedScenarioDetail => SelectedScenarioPreset.Detail;
    public string SelectedScenarioAdjustmentDisplay => SelectedScenarioPreset.AdjustmentDisplay;
    public string PlanSource => _budgetPlanSettings.CurrentPlan.PlanSource;
    public string StorePath => _forecastPlanningService.StorePath;
    public bool HasRows => ScenarioRows.Count > 0;
    public bool HasNoRows => !HasRows;
    public bool HasScenarioComparisons => ScenarioComparisons.Count > 0;
    public bool HasNoScenarioComparisons => !HasScenarioComparisons;
    public bool HasForecastChecks => ForecastChecks.Count > 0;
    public bool HasNoForecastChecks => !HasForecastChecks;
    public bool ShowStorageDetails
    {
        get => _showStorageDetails;
        private set
        {
            if (SetProperty(ref _showStorageDetails, value))
            {
                OnPropertyChanged(nameof(StorageDetailsButtonText));
            }
        }
    }

    public string StorageDetailsButtonText => ShowStorageDetails
        ? "Hide Storage Details"
        : "Show Storage Details";

    public string TotalProjectedRestgeldDisplay =>
        $"CHF {ScenarioRows.Sum(row => row.ProjectedRestgeldChf):N2}";

    public string FinalCumulativeRestgeldDisplay => ScenarioRows.Count == 0
        ? "CHF 0.00"
        : ScenarioRows.Last().CumulativeRestgeldDisplay;

    public string ShortfallSummary
    {
        get
        {
            var shortfallCount = ScenarioRows.Count(row => row.ProjectedRestgeldChf < 0m);
            return shortfallCount == 0
                ? "No shortfall months"
                : shortfallCount == 1
                    ? "1 shortfall month"
                    : $"{shortfallCount} shortfall months";
        }
    }

    public string ComparisonSummary => ScenarioComparisons.Count == 1
        ? "1 scenario compared"
        : $"{ScenarioComparisons.Count} scenarios compared";

    public string GuardrailSummary
    {
        get
        {
            var openCount = ForecastChecks.Count(check => check.Status is CheckStatus.Fail or CheckStatus.Warn);
            return openCount == 0
                ? "Forecast guardrails clean"
                : openCount == 1
                    ? "1 forecast guardrail open"
                    : $"{openCount} forecast guardrails open";
        }
    }

    public string ForecastFeedback
    {
        get => _forecastFeedback;
        private set
        {
            if (SetProperty(ref _forecastFeedback, value))
            {
                OnPropertyChanged(nameof(HasForecastFeedback));
            }
        }
    }

    public bool HasForecastFeedback => !string.IsNullOrWhiteSpace(ForecastFeedback);

    private void RefreshScenario(bool showFeedback = false)
    {
        if (!TryParseStartMonth(StartMonthText, out var startMonth))
        {
            ForecastFeedback = "Use start month format yyyy-MM.";
            return;
        }

        var monthCount = ResolveMonthCount(SelectedHorizon);
        var rows = _forecastPlanningService.BuildScenario(
            _budgetPlanSettings.CurrentPlan,
            startMonth,
            monthCount,
            SelectedScenarioPreset);
        var comparisons = _forecastPlanningService.BuildScenarioComparisons(
            _budgetPlanSettings.CurrentPlan,
            startMonth,
            monthCount);
        var guardrails = _forecastPlanningService.BuildGuardrails(
            _budgetPlanSettings.CurrentPlan,
            startMonth,
            monthCount,
            SelectedScenarioPreset);
        ScenarioRows.Clear();
        ScenarioComparisons.Clear();
        ForecastChecks.Clear();

        foreach (var row in rows)
        {
            ScenarioRows.Add(row);
        }

        foreach (var comparison in comparisons)
        {
            ScenarioComparisons.Add(comparison);
        }

        foreach (var guardrail in guardrails)
        {
            ForecastChecks.Add(guardrail);
        }

        if (showFeedback)
        {
            ForecastFeedback = "Forecast scenario refreshed.";
        }
        else if (ForecastFeedback == "Use start month format yyyy-MM.")
        {
            ForecastFeedback = string.Empty;
        }

        OnPropertyChanged(nameof(ScenarioSummary));
        OnPropertyChanged(nameof(AssumptionSummary));
        OnPropertyChanged(nameof(SelectedScenarioDetail));
        OnPropertyChanged(nameof(SelectedScenarioAdjustmentDisplay));
        OnPropertyChanged(nameof(PlanSource));
        OnPropertyChanged(nameof(StorePath));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(HasScenarioComparisons));
        OnPropertyChanged(nameof(HasNoScenarioComparisons));
        OnPropertyChanged(nameof(HasForecastChecks));
        OnPropertyChanged(nameof(HasNoForecastChecks));
        OnPropertyChanged(nameof(TotalProjectedRestgeldDisplay));
        OnPropertyChanged(nameof(FinalCumulativeRestgeldDisplay));
        OnPropertyChanged(nameof(ShortfallSummary));
        OnPropertyChanged(nameof(ComparisonSummary));
        OnPropertyChanged(nameof(GuardrailSummary));
    }

    private static int ResolveMonthCount(string selectedHorizon)
    {
        var token = selectedHorizon
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        return int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 12;
    }

    private void ToggleStorageDetails()
    {
        ShowStorageDetails = !ShowStorageDetails;
    }

    private static bool TryParseStartMonth(string value, out DateOnly startMonth)
    {
        startMonth = default;
        var trimmed = value.Trim();

        if (DateOnly.TryParseExact(
                $"{trimmed}-01",
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedMonth))
        {
            startMonth = new DateOnly(parsedMonth.Year, parsedMonth.Month, 1);
            return true;
        }

        if (DateOnly.TryParseExact(
                trimmed,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDate))
        {
            startMonth = new DateOnly(parsedDate.Year, parsedDate.Month, 1);
            return true;
        }

        return false;
    }
}
