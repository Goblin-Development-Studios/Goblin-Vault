using System.Collections.ObjectModel;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class ChecksViewModel : ViewModelBase
{
    private readonly IFinanceWorkspaceService _workspace;
    private readonly IFinanceDashboardService _dashboardService;
    private readonly IMonthlyCloseService _monthlyCloseService;
    private FinanceDashboardSnapshot _snapshot;
    private string _closeNotes = string.Empty;
    private string _closeFeedback = string.Empty;
    private bool _isCloudSyncing;

    public ChecksViewModel()
        : this(
            FinanceWorkspaceService.Instance,
            FinanceDashboardService.Instance,
            MonthlyCloseService.Instance)
    {
    }

    public ChecksViewModel(
        IFinanceWorkspaceService workspace,
        IFinanceDashboardService dashboardService,
        IMonthlyCloseService monthlyCloseService)
    {
        _workspace = workspace;
        _dashboardService = dashboardService;
        _monthlyCloseService = monthlyCloseService;
        _snapshot = dashboardService.BuildSnapshot(workspace.Transactions, workspace.InboxCount);
        CloseLog = new ObservableCollection<CloseLogEntry>();
        CloseMonthCommand = new Command(CloseMonth);
        PushCloseLogCommand = new Command(async () => await PushCloseLogAsync());
        PullCloseLogCommand = new Command(async () => await PullCloseLogAsync());
        dashboardService.PlanChanged += (_, _) => RefreshChecks();
        workspace.TransactionsChanged += (_, _) => RefreshChecks();
        monthlyCloseService.CloseLogChanged += (_, _) => RefreshCloseLog();
        RefreshCloseLog();
    }

    public string Readiness => _snapshot.CloseReadiness;
    public string PeriodLabel => _snapshot.PeriodLabel;
    public string NextCloseDue => _snapshot.NextCloseDue;
    public string OpenSignalSummary => _snapshot.OpenSignalCount == 1
        ? "1 open signal"
        : $"{_snapshot.OpenSignalCount} open signals";
    public string CloseActionLabel => _snapshot.OpenSignalCount == 0
        ? "Close Month"
        : "Document & Close";
    public string CloseGuidance => _snapshot.OpenSignalCount == 0
        ? "No open signals. Closing will record a clean month."
        : "Open signals require a note before this month can be closed.";

    public IReadOnlyList<CheckResult> Checks => _snapshot.CloseSignals;
    public ObservableCollection<CloseLogEntry> CloseLog { get; }
    public ICommand CloseMonthCommand { get; }
    public ICommand PushCloseLogCommand { get; }
    public ICommand PullCloseLogCommand { get; }
    public bool HasChecks => Checks.Count > 0;
    public bool HasNoChecks => !HasChecks;
    public string EmptyChecksMessage => "No close signals for the current period.";
    public bool HasCloseLog => CloseLog.Count > 0;
    public bool HasNoCloseLog => !HasCloseLog;
    public bool CanRunCloudSync => !IsCloudSyncing;
    public string CloseLogSyncStatus => _monthlyCloseService.SyncStatus;
    public string CloseLogSummary => CloseLog.Count == 1
        ? "1 close entry"
        : $"{CloseLog.Count} close entries";

    public string CloseNotes
    {
        get => _closeNotes;
        set => SetProperty(ref _closeNotes, value);
    }

    public string CloseFeedback
    {
        get => _closeFeedback;
        private set
        {
            if (SetProperty(ref _closeFeedback, value))
            {
                OnPropertyChanged(nameof(HasCloseFeedback));
            }
        }
    }

    public bool HasCloseFeedback => !string.IsNullOrWhiteSpace(CloseFeedback);
    public bool IsCloudSyncing
    {
        get => _isCloudSyncing;
        private set
        {
            if (SetProperty(ref _isCloudSyncing, value))
            {
                OnPropertyChanged(nameof(CanRunCloudSync));
            }
        }
    }

    private void RefreshChecks()
    {
        _snapshot = _dashboardService.BuildSnapshot(_workspace.Transactions, _workspace.InboxCount);
        OnPropertyChanged(nameof(Readiness));
        OnPropertyChanged(nameof(PeriodLabel));
        OnPropertyChanged(nameof(NextCloseDue));
        OnPropertyChanged(nameof(OpenSignalSummary));
        OnPropertyChanged(nameof(CloseActionLabel));
        OnPropertyChanged(nameof(CloseGuidance));
        OnPropertyChanged(nameof(Checks));
        OnPropertyChanged(nameof(HasChecks));
        OnPropertyChanged(nameof(HasNoChecks));
        OnPropertyChanged(nameof(EmptyChecksMessage));
    }

    private void CloseMonth()
    {
        var entry = _monthlyCloseService.CloseMonth(_snapshot, CloseNotes);

        if (entry is null)
        {
            CloseFeedback = _monthlyCloseService.LastError;
            return;
        }

        CloseNotes = string.Empty;
        CloseFeedback = $"{entry.DecisionDisplay}: {entry.PeriodLabel}.";
        RefreshCloseLog();
    }

    private async Task PushCloseLogAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _monthlyCloseService.PushCloseLogToCloud();
            await Task.CompletedTask;
            CloseFeedback = _monthlyCloseService.SyncStatus;
            RecordSyncSuccess("Push cloud", success);
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(CloseLogSyncStatus));
        }
    }

    private async Task PullCloseLogAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _monthlyCloseService.PullCloseLogFromCloud();
            await Task.CompletedTask;
            CloseFeedback = _monthlyCloseService.SyncStatus;
            RecordSyncSuccess("Pull cloud", success);
            RefreshCloseLog();
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(CloseLogSyncStatus));
        }
    }

    private bool TryBeginCloudSync()
    {
        if (IsCloudSyncing)
        {
            CloseFeedback = "Cloud sync is already running.";
            return false;
        }

        IsCloudSyncing = true;
        return true;
    }

    private void EndCloudSync()
    {
        IsCloudSyncing = false;
    }

    private void RecordSyncSuccess(string operation, bool success)
    {
        if (success)
        {
            SyncMetadataService.Instance.RecordSuccess("Close Log", operation, _monthlyCloseService.SyncStatus);
        }
    }

    private void RefreshCloseLog()
    {
        CloseLog.Clear();

        foreach (var entry in _monthlyCloseService.LoadCloseLog())
        {
            CloseLog.Add(entry);
        }

        OnPropertyChanged(nameof(HasCloseLog));
        OnPropertyChanged(nameof(HasNoCloseLog));
        OnPropertyChanged(nameof(CloseLogSummary));
        OnPropertyChanged(nameof(CloseLogSyncStatus));
    }
}
