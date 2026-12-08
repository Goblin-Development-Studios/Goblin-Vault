using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.ViewModels;

public sealed class HomeViewModel : ViewModelBase
{
    private readonly IFinanceWorkspaceService _workspace;
    private readonly IFinanceDashboardService _dashboardService;
    private FinanceDashboardSnapshot _snapshot;

    public HomeViewModel()
        : this(FinanceWorkspaceService.Instance, FinanceDashboardService.Instance)
    {
    }

    public HomeViewModel(
        IFinanceWorkspaceService workspace,
        IFinanceDashboardService dashboardService)
    {
        _workspace = workspace;
        _dashboardService = dashboardService;
        _snapshot = dashboardService.BuildSnapshot(workspace.Transactions, workspace.InboxCount);
        dashboardService.PlanChanged += (_, _) => RefreshDashboard();
        workspace.TransactionsChanged += (_, _) =>
        {
            RefreshDashboard();
        };
    }

    public string StatusText => _snapshot.ModelStatus;
    public string DashboardPeriodLabel => _snapshot.PeriodLabel;
    public string DashboardPeriodDetail => _snapshot.PeriodDetail;
    public string CloseReadiness => _snapshot.CloseReadiness;
    public string NextCloseDue => _snapshot.NextCloseDue;
    public string SpendDisplay => _snapshot.SpendDisplay;
    public string RestgeldDisplay => _snapshot.RestgeldDisplay;
    public string MonthlyBaselineDisplay => _snapshot.MonthlyBaselineDisplay;
    public string PlanSourceDisplay => _snapshot.PlanSourceDisplay;
    public int WorkspaceTransactionCount => _workspace.Transactions.Count;
    public int InboxCount => _workspace.InboxCount;
    public int ApprovedCount => _workspace.ApprovedCount;
    public int ManualDraftCount => _workspace.ManualDraftCount;
    public int OpenSignalCount => _snapshot.OpenSignalCount;
    public IReadOnlyList<DashboardMetric> DashboardMetrics => _snapshot.Metrics;
    public IReadOnlyList<CategorySpendSummary> CategoryTotals => _snapshot.CategoryTotals;
    public IReadOnlyList<CheckResult> FailedChecks => _snapshot.CloseSignals;
    public bool HasCategoryTotals => _snapshot.HasCategoryTotals;
    public bool HasNoCategoryTotals => _snapshot.HasNoCategoryTotals;
    public string EmptyCategoryMessage => _snapshot.EmptyCategoryMessage;
    public bool HasFailedChecks => FailedChecks.Count > 0;
    public bool HasNoFailedChecks => !HasFailedChecks;
    public string EmptyCloseSignalsMessage => "No open close signals for the dashboard month.";

    private void RefreshDashboard()
    {
        _snapshot = _dashboardService.BuildSnapshot(_workspace.Transactions, _workspace.InboxCount);
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DashboardPeriodLabel));
        OnPropertyChanged(nameof(DashboardPeriodDetail));
        OnPropertyChanged(nameof(CloseReadiness));
        OnPropertyChanged(nameof(NextCloseDue));
        OnPropertyChanged(nameof(SpendDisplay));
        OnPropertyChanged(nameof(RestgeldDisplay));
        OnPropertyChanged(nameof(MonthlyBaselineDisplay));
        OnPropertyChanged(nameof(PlanSourceDisplay));
        OnPropertyChanged(nameof(WorkspaceTransactionCount));
        OnPropertyChanged(nameof(InboxCount));
        OnPropertyChanged(nameof(ApprovedCount));
        OnPropertyChanged(nameof(ManualDraftCount));
        OnPropertyChanged(nameof(OpenSignalCount));
        OnPropertyChanged(nameof(DashboardMetrics));
        OnPropertyChanged(nameof(CategoryTotals));
        OnPropertyChanged(nameof(FailedChecks));
        OnPropertyChanged(nameof(HasCategoryTotals));
        OnPropertyChanged(nameof(HasNoCategoryTotals));
        OnPropertyChanged(nameof(EmptyCategoryMessage));
        OnPropertyChanged(nameof(HasFailedChecks));
        OnPropertyChanged(nameof(HasNoFailedChecks));
        OnPropertyChanged(nameof(EmptyCloseSignalsMessage));
    }
}
