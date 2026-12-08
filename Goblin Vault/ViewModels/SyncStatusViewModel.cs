using System.Collections.ObjectModel;
using System.Windows.Input;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Networking;

namespace Goblin_Vault.ViewModels;

public sealed class SyncStatusViewModel : ViewModelBase
{
    private readonly FirebaseRealtimeDatabaseSettings _firebaseSettings;
    private readonly IFirebaseAuthService _firebaseAuth;
    private readonly IFinanceWorkspaceService _workspace;
    private readonly BudgetPlanSettings _budgetPlanSettings;
    private readonly ISavingsGoalService _savingsGoalService;
    private readonly IReceiptCaptureService _receiptService;
    private readonly IMonthlyCloseService _monthlyCloseService;
    private readonly IForecastPlanningService _forecastPlanningService;
    private readonly ICategoryLearningService _categoryLearningService;
    private readonly FirebaseRealtimeDatabaseTransactionRepository _cloudTransactionRepository;
    private readonly FirebaseBudgetPlanRepository _cloudBudgetRepository;
    private readonly FirebaseSavingsGoalRepository _cloudGoalRepository;
    private readonly FirebaseSavingsGoalMovementRepository _cloudGoalMovementRepository;
    private readonly FirebaseReceiptRepository _cloudReceiptRepository;
    private readonly FirebaseCloseLogRepository _cloudCloseLogRepository;
    private readonly FirebaseForecastAssumptionRepository _cloudForecastRepository;
    private readonly FirebaseClassificationRuleRepository _cloudRuleRepository;
    private readonly SyncMetadataService _syncMetadata;
    private readonly Dictionary<string, string> _cloudCounts = new();
    private readonly Dictionary<string, string> _cloudCountErrors = new();
    private DateTimeOffset _lastRefreshedAt = DateTimeOffset.Now;
    private string _recoveryFeedback = string.Empty;
    private bool _isCheckingCloud;
    private bool _isRecoveryArmed;
    private bool _isPushingLocalMirror;

    public SyncStatusViewModel()
        : this(
            FirebaseRealtimeDatabaseSettings.Instance,
            FirebaseAuthService.Instance,
            FinanceWorkspaceService.Instance,
            BudgetPlanSettings.Instance,
            SavingsGoalService.Instance,
            ReceiptCaptureService.Instance,
            MonthlyCloseService.Instance,
            ForecastPlanningService.Instance,
            CategoryLearningService.Instance,
            FirebaseRealtimeDatabaseTransactionRepository.Instance,
            FirebaseBudgetPlanRepository.Instance,
            FirebaseSavingsGoalRepository.Instance,
            FirebaseSavingsGoalMovementRepository.Instance,
            FirebaseReceiptRepository.Instance,
            FirebaseCloseLogRepository.Instance,
            FirebaseForecastAssumptionRepository.Instance,
            FirebaseClassificationRuleRepository.Instance,
            SyncMetadataService.Instance)
    {
    }

    public SyncStatusViewModel(
        FirebaseRealtimeDatabaseSettings firebaseSettings,
        IFirebaseAuthService firebaseAuth,
        IFinanceWorkspaceService workspace,
        BudgetPlanSettings budgetPlanSettings,
        ISavingsGoalService savingsGoalService,
        IReceiptCaptureService receiptService,
        IMonthlyCloseService monthlyCloseService,
        IForecastPlanningService forecastPlanningService,
        ICategoryLearningService categoryLearningService,
        FirebaseRealtimeDatabaseTransactionRepository cloudTransactionRepository,
        FirebaseBudgetPlanRepository cloudBudgetRepository,
        FirebaseSavingsGoalRepository cloudGoalRepository,
        FirebaseSavingsGoalMovementRepository cloudGoalMovementRepository,
        FirebaseReceiptRepository cloudReceiptRepository,
        FirebaseCloseLogRepository cloudCloseLogRepository,
        FirebaseForecastAssumptionRepository cloudForecastRepository,
        FirebaseClassificationRuleRepository cloudRuleRepository,
        SyncMetadataService syncMetadata)
    {
        _firebaseSettings = firebaseSettings;
        _firebaseAuth = firebaseAuth;
        _workspace = workspace;
        _budgetPlanSettings = budgetPlanSettings;
        _savingsGoalService = savingsGoalService;
        _receiptService = receiptService;
        _monthlyCloseService = monthlyCloseService;
        _forecastPlanningService = forecastPlanningService;
        _categoryLearningService = categoryLearningService;
        _cloudTransactionRepository = cloudTransactionRepository;
        _cloudBudgetRepository = cloudBudgetRepository;
        _cloudGoalRepository = cloudGoalRepository;
        _cloudGoalMovementRepository = cloudGoalMovementRepository;
        _cloudReceiptRepository = cloudReceiptRepository;
        _cloudCloseLogRepository = cloudCloseLogRepository;
        _cloudForecastRepository = cloudForecastRepository;
        _cloudRuleRepository = cloudRuleRepository;
        _syncMetadata = syncMetadata;
        Items = new ObservableCollection<SyncStatusItem>();
        RefreshCommand = new Command(Refresh);
        RefreshCloudCountsCommand = new Command(async () => await RefreshCloudCountsAsync());
        ArmRecoveryCommand = new Command(ArmRecovery);
        PushLocalMirrorCommand = new Command(async () => await PushLocalMirrorAsync());
        CancelRecoveryCommand = new Command(CancelRecovery);
        OpenSettingsCommand = new Command(async () => await Shell.Current.GoToAsync("//settings"));
        _workspace.TransactionsChanged += (_, _) => Refresh();
        _budgetPlanSettings.PlanChanged += (_, _) => Refresh();
        _savingsGoalService.GoalsChanged += (_, _) => Refresh();
        _receiptService.ReceiptsChanged += (_, _) => Refresh();
        _monthlyCloseService.CloseLogChanged += (_, _) => Refresh();
        _forecastPlanningService.ForecastChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<SyncStatusItem> Items { get; }
    public ICommand RefreshCommand { get; }
    public ICommand RefreshCloudCountsCommand { get; }
    public ICommand ArmRecoveryCommand { get; }
    public ICommand PushLocalMirrorCommand { get; }
    public ICommand CancelRecoveryCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public string NetworkStatus => Connectivity.Current.NetworkAccess == NetworkAccess.Internet
        ? "Network: online"
        : $"Network: {Connectivity.Current.NetworkAccess}";
    public string FirebaseMode
    {
        get
        {
            if (!_firebaseSettings.UseRealtimeDatabase)
            {
                return "Firebase: off";
            }

            return _firebaseSettings.UseAuthenticatedUserPath
                ? "Firebase: user-scoped"
                : "Firebase: shared test root";
        }
    }

    public string AuthStatus => _firebaseAuth.Status;
    public string LastRefreshedDisplay => $"Refreshed {LastRefreshedAt:yyyy-MM-dd HH:mm:ss}";
    public bool HasAttention => Items.Any(item => item.NeedsAttention);
    public string AttentionSummary
    {
        get
        {
            if (!HasAttention)
            {
                return "Sync status looks clean.";
            }

            var count = Items.Count(item => item.NeedsAttention);
            return count == 1
                ? "1 sync area needs review."
                : $"{count} sync areas need review.";
        }
    }

    public string RecoveryFeedback
    {
        get => _recoveryFeedback;
        private set
        {
            if (SetProperty(ref _recoveryFeedback, value))
            {
                OnPropertyChanged(nameof(HasRecoveryFeedback));
            }
        }
    }

    public bool HasRecoveryFeedback => !string.IsNullOrWhiteSpace(RecoveryFeedback);
    public bool IsCheckingCloud
    {
        get => _isCheckingCloud;
        private set
        {
            if (SetProperty(ref _isCheckingCloud, value))
            {
                NotifyCommandState();
            }
        }
    }

    public bool IsRecoveryArmed
    {
        get => _isRecoveryArmed;
        private set
        {
            if (SetProperty(ref _isRecoveryArmed, value))
            {
                NotifyCommandState();
            }
        }
    }

    public bool IsPushingLocalMirror
    {
        get => _isPushingLocalMirror;
        private set
        {
            if (SetProperty(ref _isPushingLocalMirror, value))
            {
                NotifyCommandState();
            }
        }
    }

    public bool CanCheckCloud => CanUseCloud(out _) && !IsCheckingCloud && !IsPushingLocalMirror;
    public bool CanArmRecovery => CanUseCloud(out _) && !IsCheckingCloud && !IsPushingLocalMirror && !IsRecoveryArmed;
    public bool CanPushLocalMirror => CanUseCloud(out _) && IsRecoveryArmed && !IsCheckingCloud && !IsPushingLocalMirror;
    public bool CanCancelRecovery => IsRecoveryArmed && !IsPushingLocalMirror;
    public string RecoveryActionText => IsPushingLocalMirror
        ? "Pushing..."
        : "Push Local Mirror";

    private DateTimeOffset LastRefreshedAt
    {
        get => _lastRefreshedAt;
        set
        {
            if (SetProperty(ref _lastRefreshedAt, value))
            {
                OnPropertyChanged(nameof(LastRefreshedDisplay));
            }
        }
    }

    public void Refresh()
    {
        LastRefreshedAt = DateTimeOffset.Now;
        Items.Clear();

        var firebaseEnabled = _firebaseSettings.UseRealtimeDatabase;
        var internetReady = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
        var userScopeNeedsSignIn = firebaseEnabled &&
            _firebaseSettings.UseAuthenticatedUserPath &&
            !_firebaseAuth.IsSignedIn;

        Items.Add(new SyncStatusItem
        {
            Name = "Firebase",
            LocalState = firebaseEnabled ? "Cloud sync on" : "Local JSON only",
            CloudState = CloudStatusFor("Firebase", _firebaseSettings.UseAuthenticatedUserPath ? "User path" : "Shared root"),
            Status = userScopeNeedsSignIn
                ? "Sign in before cloud sync"
                : internetReady || !firebaseEnabled
                    ? _firebaseAuth.Status
                    : "Device is offline",
            Detail = ResolveEndpointPreview(),
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Firebase"),
            NeedsAttention = userScopeNeedsSignIn || (firebaseEnabled && !internetReady)
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Transactions",
            LocalState = $"{_workspace.Transactions.Count} local rows",
            CloudState = CloudStatusFor("Transactions", firebaseEnabled ? "Firebase mirror" : "Cloud off"),
            Status = _workspace.PersistenceStatus,
            Detail = _workspace.StorePath,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Transactions"),
            NeedsAttention = NeedsAttention(_workspace.PersistenceStatus) || _cloudCountErrors.ContainsKey("Transactions")
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Budget",
            LocalState = _budgetPlanSettings.CurrentPlan.IsConfigured ? "1 local plan" : "0 local plans",
            CloudState = CloudStatusFor("Budget", firebaseEnabled ? "Budget node" : "Cloud off"),
            Status = _budgetPlanSettings.SyncStatus,
            Detail = _budgetPlanSettings.CurrentPlan.EffectiveVariableBudgetDisplay,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Budget"),
            NeedsAttention = NeedsAttention(_budgetPlanSettings.SyncStatus) || _cloudCountErrors.ContainsKey("Budget")
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Goals",
            LocalState = $"{_savingsGoalService.Goals.Count} local goals, {_savingsGoalService.Movements.Count} local movements",
            CloudState = CloudStatusFor("Goals", firebaseEnabled ? "Goals nodes" : "Cloud off"),
            Status = _savingsGoalService.SyncStatus,
            Detail = _savingsGoalService.StorePath,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Goals"),
            NeedsAttention = NeedsAttention(_savingsGoalService.SyncStatus) || _cloudCountErrors.ContainsKey("Goals")
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Receipts",
            LocalState = $"{_receiptService.Receipts.Count} local receipts",
            CloudState = CloudStatusFor("Receipts", firebaseEnabled ? "Receipt metadata" : "Cloud off"),
            Status = _receiptService.SyncStatus,
            Detail = _receiptService.StorePath,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Receipts"),
            NeedsAttention = NeedsAttention(_receiptService.SyncStatus) || _cloudCountErrors.ContainsKey("Receipts")
        });

        var closeLog = _monthlyCloseService.LoadCloseLog();
        Items.Add(new SyncStatusItem
        {
            Name = "Close Log",
            LocalState = $"{closeLog.Count} local close entries",
            CloudState = CloudStatusFor("Close Log", firebaseEnabled ? "Close log node" : "Cloud off"),
            Status = _monthlyCloseService.SyncStatus,
            Detail = closeLog.Count == 0 ? "No close log entries yet" : closeLog.First().PeriodLabel,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Close Log"),
            NeedsAttention = NeedsAttention(_monthlyCloseService.SyncStatus) ||
                NeedsAttention(_monthlyCloseService.LastError) ||
                _cloudCountErrors.ContainsKey("Close Log")
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Forecast",
            LocalState = $"{_forecastPlanningService.Assumptions.Count} local assumptions",
            CloudState = CloudStatusFor("Forecast", firebaseEnabled ? "Forecast node" : "Cloud off"),
            Status = _forecastPlanningService.SyncStatus,
            Detail = _forecastPlanningService.StorePath,
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Forecast"),
            NeedsAttention = NeedsAttention(_forecastPlanningService.SyncStatus) ||
                NeedsAttention(_forecastPlanningService.LastError) ||
                _cloudCountErrors.ContainsKey("Forecast")
        });

        Items.Add(new SyncStatusItem
        {
            Name = "Rules",
            LocalState = $"{_categoryLearningService.RuleCount} local learned rules",
            CloudState = CloudStatusFor("Rules", firebaseEnabled ? "Rules node" : "Cloud off"),
            Status = _categoryLearningService.SyncStatus,
            Detail = "Category learning",
            LastSyncDisplay = _syncMetadata.GetLastSyncDisplay("Rules"),
            NeedsAttention = NeedsAttention(_categoryLearningService.SyncStatus) || _cloudCountErrors.ContainsKey("Rules")
        });

        OnPropertyChanged(nameof(NetworkStatus));
        OnPropertyChanged(nameof(FirebaseMode));
        OnPropertyChanged(nameof(AuthStatus));
        OnPropertyChanged(nameof(HasAttention));
        OnPropertyChanged(nameof(AttentionSummary));
        NotifyCommandState();
    }

    private async Task RefreshCloudCountsAsync()
    {
        if (!CanUseCloud(out var feedback))
        {
            RecoveryFeedback = feedback;
            Refresh();
            return;
        }

        IsCheckingCloud = true;
        RecoveryFeedback = "Checking cloud counts...";

        try
        {
            var snapshot = await Task.Run(BuildCloudCountSnapshot);
            _cloudCounts.Clear();
            _cloudCountErrors.Clear();

            foreach (var item in snapshot.Counts)
            {
                _cloudCounts[item.Key] = item.Value;
            }

            foreach (var item in snapshot.Errors)
            {
                _cloudCountErrors[item.Key] = item.Value;
            }

            _syncMetadata.RecordSuccess("Firebase", "Checked cloud", $"{snapshot.Counts.Count} areas counted");
            RecoveryFeedback = snapshot.Errors.Count == 0
                ? "Cloud counts refreshed."
                : "Cloud counts refreshed with issues.";
        }
        finally
        {
            IsCheckingCloud = false;
            Refresh();
        }
    }

    private void ArmRecovery()
    {
        if (!CanUseCloud(out var feedback))
        {
            RecoveryFeedback = feedback;
            return;
        }

        IsRecoveryArmed = true;
        RecoveryFeedback = "Recovery armed. Push Local Mirror will overwrite cloud data with the local mirror.";
    }

    private void CancelRecovery()
    {
        IsRecoveryArmed = false;
        RecoveryFeedback = "Recovery cancelled.";
    }

    private async Task PushLocalMirrorAsync()
    {
        if (!IsRecoveryArmed)
        {
            RecoveryFeedback = "Arm recovery before pushing the local mirror.";
            return;
        }

        if (!CanUseCloud(out var feedback))
        {
            RecoveryFeedback = feedback;
            return;
        }

        IsPushingLocalMirror = true;
        RecoveryFeedback = "Pushing local mirror...";

        try
        {
            var results = new List<string>();
            PushTransactions(results);
            PushBudget(results);
            PushGoals(results);
            PushReceipts(results);
            PushCloseLog(results);
            PushForecast(results);
            PushRules(results);
            await Task.CompletedTask;
            RecoveryFeedback = results.Any(result => result.Contains("issue", StringComparison.OrdinalIgnoreCase))
                ? $"Recovery finished with issues: {string.Join(" | ", results)}"
                : "Local mirror pushed to Firebase.";
        }
        finally
        {
            IsPushingLocalMirror = false;
            IsRecoveryArmed = false;
            _cloudCounts.Clear();
            _cloudCountErrors.Clear();
            Refresh();
        }
    }

    private string CloudStatusFor(string name, string defaultCloudState = "")
    {
        if (_cloudCounts.TryGetValue(name, out var count))
        {
            return count;
        }

        if (_cloudCountErrors.TryGetValue(name, out var error))
        {
            return error;
        }

        if (!_firebaseSettings.UseRealtimeDatabase)
        {
            return "Cloud off";
        }

        return string.IsNullOrWhiteSpace(defaultCloudState)
            ? "Check cloud to compare"
            : $"{defaultCloudState} | check cloud to compare";
    }

    private CloudCountSnapshot BuildCloudCountSnapshot()
    {
        var counts = new Dictionary<string, string>();
        var errors = new Dictionary<string, string>();

        TryCount("Transactions", counts, errors, () =>
        {
            var transactions = _cloudTransactionRepository.LoadTransactions(_workspace.Categories);
            return transactions is null ? null : $"{transactions.Count} cloud rows";
        }, () => _cloudTransactionRepository.LastError);

        TryCount("Budget", counts, errors, () =>
        {
            var plan = _cloudBudgetRepository.LoadPlan();
            return plan is null ? "0 cloud plans" : "1 cloud plan";
        }, () => _cloudBudgetRepository.LastError);

        TryCount("Goals", counts, errors, () =>
        {
            var goals = _cloudGoalRepository.LoadSavingsGoals();
            var movements = _cloudGoalMovementRepository.LoadMovements();
            var error = FirstError(_cloudGoalRepository.LastError, _cloudGoalMovementRepository.LastError);

            if (!string.IsNullOrWhiteSpace(error))
            {
                throw new InvalidOperationException(error);
            }

            return $"{goals.Count} cloud goals, {movements.Count} cloud movements";
        }, () => FirstError(_cloudGoalRepository.LastError, _cloudGoalMovementRepository.LastError));

        TryCount("Receipts", counts, errors, () =>
        {
            var receipts = _cloudReceiptRepository.LoadReceipts();
            return $"{receipts.Count} cloud receipts";
        }, () => _cloudReceiptRepository.LastError);

        TryCount("Close Log", counts, errors, () =>
        {
            var entries = _cloudCloseLogRepository.LoadCloseLog();
            return $"{entries.Count} cloud close entries";
        }, () => _cloudCloseLogRepository.LastError);

        TryCount("Forecast", counts, errors, () =>
        {
            var assumptions = _cloudForecastRepository.LoadAssumptions();
            return $"{assumptions.Count} cloud assumptions";
        }, () => _cloudForecastRepository.LastError);

        TryCount("Rules", counts, errors, () =>
        {
            var rules = _cloudRuleRepository.LoadRules();
            return $"{rules.Count} cloud learned rules";
        }, () => _cloudRuleRepository.LastError);

        return new CloudCountSnapshot(counts, errors);
    }

    private static void TryCount(
        string name,
        Dictionary<string, string> counts,
        Dictionary<string, string> errors,
        Func<string?> count,
        Func<string> lastError)
    {
        try
        {
            var value = count();
            var error = lastError();

            if (!string.IsNullOrWhiteSpace(error))
            {
                errors[name] = error;
                return;
            }

            counts[name] = value ?? "Cloud count unavailable";
        }
        catch (Exception ex)
        {
            errors[name] = ex.Message;
        }
    }

    private void PushTransactions(List<string> results)
    {
        _workspace.PersistTransactions();
        RecordRecoveryResult(
            "Transactions",
            _workspace.PersistenceStatus,
            !NeedsAttention(_workspace.PersistenceStatus),
            results);
    }

    private void PushBudget(List<string> results)
    {
        var success = _budgetPlanSettings.PushPlanToCloud();
        RecordRecoveryResult("Budget", _budgetPlanSettings.SyncStatus, success, results);
    }

    private void PushGoals(List<string> results)
    {
        var success = _savingsGoalService.PushGoalsToCloud();
        RecordRecoveryResult("Goals", _savingsGoalService.SyncStatus, success, results);
    }

    private void PushReceipts(List<string> results)
    {
        var success = _receiptService.PushReceiptsToCloud();
        RecordRecoveryResult("Receipts", _receiptService.SyncStatus, success, results);
    }

    private void PushCloseLog(List<string> results)
    {
        var success = _monthlyCloseService.PushCloseLogToCloud();
        RecordRecoveryResult("Close Log", _monthlyCloseService.SyncStatus, success, results);
    }

    private void PushForecast(List<string> results)
    {
        var success = _forecastPlanningService.PushAssumptionsToCloud();
        RecordRecoveryResult("Forecast", _forecastPlanningService.SyncStatus, success, results);
    }

    private void PushRules(List<string> results)
    {
        var success = _categoryLearningService.PushRulesToCloud();
        RecordRecoveryResult("Rules", _categoryLearningService.SyncStatus, success, results);
    }

    private void RecordRecoveryResult(
        string name,
        string status,
        bool success,
        ICollection<string> results)
    {
        if (success)
        {
            _syncMetadata.RecordSuccess(name, "Push local mirror", status);
            results.Add($"{name} ok");
            return;
        }

        results.Add($"{name} issue");
    }

    private bool CanUseCloud(out string feedback)
    {
        if (!_firebaseSettings.UseRealtimeDatabase || !_firebaseSettings.HasDatabaseUrl)
        {
            feedback = "Turn on Firebase and add a database URL first.";
            return false;
        }

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            feedback = "Device is offline. Reconnect before checking or recovering cloud data.";
            return false;
        }

        if (_firebaseSettings.UseAuthenticatedUserPath && !_firebaseAuth.IsSignedIn)
        {
            feedback = "Sign in to Firebase Auth before cloud recovery.";
            return false;
        }

        feedback = string.Empty;
        return true;
    }

    private string ResolveEndpointPreview()
    {
        if (!_firebaseSettings.UseRealtimeDatabase)
        {
            return "Local JSON mirror is active.";
        }

        if (_firebaseSettings.UseAuthenticatedUserPath && !_firebaseAuth.IsSignedIn)
        {
            return "Sign in to resolve users/{uid}/goblin-vault/v1.";
        }

        return FirebaseRealtimeDatabaseSettings.BuildEndpoint(
                _firebaseSettings.DatabaseUrl,
                _firebaseSettings.GetEffectiveRootPath(_firebaseAuth.UserId))?
            .ToString()
            ?? "Firebase Realtime Database URL is invalid.";
    }

    private static bool NeedsAttention(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("invalid", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("needs", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("sign in", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("offline", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("permission denied", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("unavailable", StringComparison.OrdinalIgnoreCase);
    }

    private void NotifyCommandState()
    {
        OnPropertyChanged(nameof(CanCheckCloud));
        OnPropertyChanged(nameof(CanArmRecovery));
        OnPropertyChanged(nameof(CanPushLocalMirror));
        OnPropertyChanged(nameof(CanCancelRecovery));
        OnPropertyChanged(nameof(RecoveryActionText));
    }

    private static string FirstError(params string[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private sealed record CloudCountSnapshot(
        IReadOnlyDictionary<string, string> Counts,
        IReadOnlyDictionary<string, string> Errors);
}
