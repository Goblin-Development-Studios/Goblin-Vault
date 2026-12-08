using System.Collections.ObjectModel;
using Goblin_Vault.Data;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;
using System.Globalization;
using System.Windows.Input;

namespace Goblin_Vault.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    private readonly IFinanceWorkspaceService _workspace = FinanceWorkspaceService.Instance;
    private readonly FirebaseRealtimeDatabaseSettings _firebaseSettings = FirebaseRealtimeDatabaseSettings.Instance;
    private readonly IFirebaseAuthService _firebaseAuth = FirebaseAuthService.Instance;
    private readonly BudgetPlanSettings _budgetPlanSettings = BudgetPlanSettings.Instance;
    private readonly IForecastPlanningService _forecastPlanning = ForecastPlanningService.Instance;
    private Guid? _editingForecastAssumptionId;
    private string _firebaseDatabaseUrl;
    private string _firebaseRootPath;
    private string _firebaseWebApiKey;
    private string _authEmail;
    private string _authPassword = string.Empty;
    private string _monthlyIncomeText;
    private string _fixedCostsText;
    private string _savingsAllocationText;
    private string _variableSpendBudgetText;
    private string _forecastDriver = string.Empty;
    private string _forecastValue = string.Empty;
    private string _forecastUnit = string.Empty;
    private string _forecastAppliesFromText = string.Empty;
    private string _forecastAppliesToText = string.Empty;
    private string _forecastSourceNotes = string.Empty;
    private bool _forecastIsActive = true;
    private bool _useFirebaseRealtimeDatabase;
    private bool _useAuthenticatedUserPath;
    private bool _showStorageDetails;
    private bool _isCloudSyncing;
    private string _budgetFeedback = string.Empty;
    private string _forecastFeedback = string.Empty;
    private string _settingsFeedback = string.Empty;

    public SettingsViewModel()
    {
        _firebaseDatabaseUrl = _firebaseSettings.DatabaseUrl;
        _firebaseRootPath = _firebaseSettings.RootPath;
        _firebaseWebApiKey = _firebaseSettings.WebApiKey;
        _authEmail = _firebaseAuth.Email;
        _useFirebaseRealtimeDatabase = _firebaseSettings.UseRealtimeDatabase;
        _useAuthenticatedUserPath = _firebaseSettings.UseAuthenticatedUserPath;
        var budgetPlan = _budgetPlanSettings.CurrentPlan;
        _monthlyIncomeText = FormatMoneyInput(budgetPlan.MonthlyIncomeChf);
        _fixedCostsText = FormatMoneyInput(budgetPlan.FixedCostsChf);
        _savingsAllocationText = FormatMoneyInput(budgetPlan.SavingsAllocationChf);
        _variableSpendBudgetText = FormatMoneyInput(budgetPlan.VariableSpendBudgetChf);
        ForecastAssumptions = new ObservableCollection<ForecastAssumption>();
        SaveBudgetPlanCommand = new Command(SaveBudgetPlan);
        PushBudgetPlanCommand = new Command(async () => await PushBudgetPlanAsync());
        PullBudgetPlanCommand = new Command(async () => await PullBudgetPlanAsync());
        SaveForecastAssumptionCommand = new Command(SaveForecastAssumption);
        NewForecastAssumptionCommand = new Command(NewForecastAssumption);
        EditForecastAssumptionCommand = new Command<ForecastAssumption>(BeginEditForecastAssumption);
        DeleteForecastAssumptionCommand = new Command<ForecastAssumption>(DeleteForecastAssumption);
        PushForecastAssumptionsCommand = new Command(async () => await PushForecastAssumptionsAsync());
        PullForecastAssumptionsCommand = new Command(async () => await PullForecastAssumptionsAsync());
        SaveFirebaseSettingsCommand = new Command(() => SaveFirebaseSettings(true));
        PushCurrentTransactionsCommand = new Command(async () => await PushCurrentTransactionsAsync());
        ReloadTransactionsCommand = new Command(async () => await ReloadTransactionsAsync());
        ToggleStorageDetailsCommand = new Command(ToggleStorageDetails);
        SignInCommand = new Command(SignIn);
        CreateAccountCommand = new Command(CreateAccount);
        SignOutCommand = new Command(SignOut);
        _forecastPlanning.ForecastChanged += (_, _) => RefreshForecastAssumptions();
        RefreshForecastAssumptions();
    }

    public string WorkbookPath => WorkbookBaseline.WorkbookPath;
    public string StorageMode => _workspace.PersistenceStatus;
    public string TransactionStorePath => _workspace.StorePath;
    public string ExportMode => "Data portability later; Firebase is the primary persistence direction";
    public string BudgetPlanSource => _budgetPlanSettings.CurrentPlan.PlanSource;
    public string EffectiveVariableBudgetDisplay => _budgetPlanSettings.CurrentPlan.EffectiveVariableBudgetDisplay;
    public string BudgetSyncStatus => _budgetPlanSettings.SyncStatus;
    public ObservableCollection<ForecastAssumption> ForecastAssumptions { get; }
    public ICommand SaveBudgetPlanCommand { get; }
    public ICommand PushBudgetPlanCommand { get; }
    public ICommand PullBudgetPlanCommand { get; }
    public ICommand SaveForecastAssumptionCommand { get; }
    public ICommand NewForecastAssumptionCommand { get; }
    public ICommand EditForecastAssumptionCommand { get; }
    public ICommand DeleteForecastAssumptionCommand { get; }
    public ICommand PushForecastAssumptionsCommand { get; }
    public ICommand PullForecastAssumptionsCommand { get; }
    public ICommand SaveFirebaseSettingsCommand { get; }
    public ICommand PushCurrentTransactionsCommand { get; }
    public ICommand ReloadTransactionsCommand { get; }
    public ICommand ToggleStorageDetailsCommand { get; }
    public ICommand SignInCommand { get; }
    public ICommand CreateAccountCommand { get; }
    public ICommand SignOutCommand { get; }

    public string FirebaseDatabaseUrl
    {
        get => _firebaseDatabaseUrl;
        set
        {
            if (SetProperty(ref _firebaseDatabaseUrl, value))
            {
                OnPropertyChanged(nameof(FirebaseEndpointPreview));
            }
        }
    }

    public string FirebaseRootPath
    {
        get => _firebaseRootPath;
        set
        {
            if (SetProperty(ref _firebaseRootPath, value))
            {
                OnPropertyChanged(nameof(FirebaseEndpointPreview));
            }
        }
    }

    public string FirebaseWebApiKey
    {
        get => _firebaseWebApiKey;
        set => SetProperty(ref _firebaseWebApiKey, value);
    }

    public string AuthEmail
    {
        get => _authEmail;
        set => SetProperty(ref _authEmail, value);
    }

    public string AuthPassword
    {
        get => _authPassword;
        set => SetProperty(ref _authPassword, value);
    }

    public string MonthlyIncomeText
    {
        get => _monthlyIncomeText;
        set => SetProperty(ref _monthlyIncomeText, value);
    }

    public string FixedCostsText
    {
        get => _fixedCostsText;
        set => SetProperty(ref _fixedCostsText, value);
    }

    public string SavingsAllocationText
    {
        get => _savingsAllocationText;
        set => SetProperty(ref _savingsAllocationText, value);
    }

    public string VariableSpendBudgetText
    {
        get => _variableSpendBudgetText;
        set => SetProperty(ref _variableSpendBudgetText, value);
    }

    public string ForecastEditorTitle => _editingForecastAssumptionId is null
        ? "New Forecast Assumption"
        : "Edit Forecast Assumption";

    public string ForecastAssumptionSummary => ForecastAssumptions.Count == 1
        ? "1 forecast assumption"
        : $"{ForecastAssumptions.Count} forecast assumptions";

    public string ForecastStorePath => _forecastPlanning.StorePath;
    public string ForecastCloudStorePath => _forecastPlanning.CloudStorePath;
    public string ForecastSyncStatus => _forecastPlanning.SyncStatus;
    public bool HasForecastAssumptions => ForecastAssumptions.Count > 0;
    public bool HasNoForecastAssumptions => !HasForecastAssumptions;

    public string ForecastDriver
    {
        get => _forecastDriver;
        set => SetProperty(ref _forecastDriver, value);
    }

    public string ForecastValue
    {
        get => _forecastValue;
        set => SetProperty(ref _forecastValue, value);
    }

    public string ForecastUnit
    {
        get => _forecastUnit;
        set => SetProperty(ref _forecastUnit, value);
    }

    public string ForecastAppliesFromText
    {
        get => _forecastAppliesFromText;
        set => SetProperty(ref _forecastAppliesFromText, value);
    }

    public string ForecastAppliesToText
    {
        get => _forecastAppliesToText;
        set => SetProperty(ref _forecastAppliesToText, value);
    }

    public string ForecastSourceNotes
    {
        get => _forecastSourceNotes;
        set => SetProperty(ref _forecastSourceNotes, value);
    }

    public bool ForecastIsActive
    {
        get => _forecastIsActive;
        set => SetProperty(ref _forecastIsActive, value);
    }

    public bool UseFirebaseRealtimeDatabase
    {
        get => _useFirebaseRealtimeDatabase;
        set
        {
            if (SetProperty(ref _useFirebaseRealtimeDatabase, value))
            {
                OnPropertyChanged(nameof(FirebaseSecuritySummary));
                OnPropertyChanged(nameof(FirebaseEndpointPreview));
            }
        }
    }

    public bool UseAuthenticatedUserPath
    {
        get => _useAuthenticatedUserPath;
        set
        {
            if (SetProperty(ref _useAuthenticatedUserPath, value))
            {
                OnPropertyChanged(nameof(FirebaseEndpointPreview));
                OnPropertyChanged(nameof(FirebaseSecuritySummary));
            }
        }
    }

    public string FirebaseEndpointPreview
    {
        get
        {
            if (UseAuthenticatedUserPath && !_firebaseAuth.IsSignedIn)
            {
                return "Sign in to preview the user-scoped Firebase endpoint.";
            }

            return FirebaseRealtimeDatabaseSettings
                .BuildEndpoint(
                    FirebaseDatabaseUrl,
                    FirebaseRealtimeDatabaseSettings.ResolveRootPath(
                        FirebaseRootPath,
                        UseAuthenticatedUserPath,
                        _firebaseAuth.UserId))?
                .ToString()
                ?? "Paste a Firebase Realtime Database URL";
        }
    }

    public string FirebaseAuthStatus => _firebaseAuth.Status;
    public string FirebaseSecuritySummary
    {
        get
        {
            if (!UseFirebaseRealtimeDatabase)
            {
                return "Local JSON is active. Firebase sync is off.";
            }

            if (UseAuthenticatedUserPath && _firebaseAuth.IsSignedIn)
            {
                return "Firebase sync is user-scoped and requires your signed-in session.";
            }

            if (UseAuthenticatedUserPath)
            {
                return "Firebase sync is user-scoped. Sign in before pushing or reloading cloud data.";
            }

            return "Shared Firebase root path is enabled. Use only for temporary testing.";
        }
    }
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

    public string BudgetFeedback
    {
        get => _budgetFeedback;
        private set
        {
            if (SetProperty(ref _budgetFeedback, value))
            {
                OnPropertyChanged(nameof(HasBudgetFeedback));
            }
        }
    }

    public bool HasBudgetFeedback => !string.IsNullOrWhiteSpace(BudgetFeedback);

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

    public bool CanRunCloudSync => !IsCloudSyncing;

    public string SettingsFeedback
    {
        get => _settingsFeedback;
        private set
        {
            if (SetProperty(ref _settingsFeedback, value))
            {
                OnPropertyChanged(nameof(HasSettingsFeedback));
            }
        }
    }

    public bool HasSettingsFeedback => !string.IsNullOrWhiteSpace(SettingsFeedback);

    private void SaveBudgetPlan()
    {
        if (!TryParseMoney(MonthlyIncomeText, out var monthlyIncomeChf) ||
            !TryParseMoney(FixedCostsText, out var fixedCostsChf) ||
            !TryParseMoney(SavingsAllocationText, out var savingsAllocationChf) ||
            !TryParseMoney(VariableSpendBudgetText, out var variableSpendBudgetChf))
        {
            BudgetFeedback = "Use valid CHF amounts.";
            return;
        }

        if (monthlyIncomeChf < 0 ||
            fixedCostsChf < 0 ||
            savingsAllocationChf < 0 ||
            variableSpendBudgetChf < 0)
        {
            BudgetFeedback = "Plan amounts cannot be negative.";
            return;
        }

        _budgetPlanSettings.SavePlan(
            monthlyIncomeChf,
            fixedCostsChf,
            savingsAllocationChf,
            variableSpendBudgetChf);
        BudgetFeedback = "Budget plan saved.";
        RefreshBudgetProperties();
    }

    private async Task PushBudgetPlanAsync()
    {
        SaveFirebaseSettings(false);

        if (!TryBeginCloudSync(out var feedback))
        {
            BudgetFeedback = feedback;
            RefreshBudgetProperties();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                BudgetFeedback = feedback;
                return;
            }

            var success = _budgetPlanSettings.PushPlanToCloud();
            await Task.CompletedTask;
            BudgetFeedback = _budgetPlanSettings.SyncStatus;
            RecordSyncSuccess("Budget", "Push cloud", BudgetFeedback, success);
        }
        finally
        {
            EndCloudSync();
            RefreshBudgetProperties();
        }
    }

    private async Task PullBudgetPlanAsync()
    {
        SaveFirebaseSettings(false);

        if (!TryBeginCloudSync(out var feedback))
        {
            BudgetFeedback = feedback;
            RefreshBudgetProperties();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                BudgetFeedback = feedback;
                return;
            }

            var success = _budgetPlanSettings.PullPlanFromCloud();
            await Task.CompletedTask;
            BudgetFeedback = _budgetPlanSettings.SyncStatus;
            RecordSyncSuccess("Budget", "Pull cloud", BudgetFeedback, success);
        }
        finally
        {
            EndCloudSync();
            RefreshBudgetProperties();
        }
    }

    private async Task PushForecastAssumptionsAsync()
    {
        SaveFirebaseSettings(false);

        if (!TryBeginCloudSync(out var feedback))
        {
            ForecastFeedback = feedback;
            RefreshForecastAssumptions();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                ForecastFeedback = feedback;
                return;
            }

            var success = _forecastPlanning.PushAssumptionsToCloud();
            await Task.CompletedTask;
            ForecastFeedback = _forecastPlanning.SyncStatus;
            RecordSyncSuccess("Forecast", "Push cloud", ForecastFeedback, success);
        }
        finally
        {
            EndCloudSync();
            RefreshForecastAssumptions();
        }
    }

    private async Task PullForecastAssumptionsAsync()
    {
        SaveFirebaseSettings(false);

        if (!TryBeginCloudSync(out var feedback))
        {
            ForecastFeedback = feedback;
            RefreshForecastAssumptions();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                ForecastFeedback = feedback;
                return;
            }

            var success = _forecastPlanning.PullAssumptionsFromCloud();
            await Task.CompletedTask;
            ForecastFeedback = _forecastPlanning.SyncStatus;
            RecordSyncSuccess("Forecast", "Pull cloud", ForecastFeedback, success);
        }
        finally
        {
            EndCloudSync();
            RefreshForecastAssumptions();
        }
    }

    private void SaveForecastAssumption()
    {
        if (string.IsNullOrWhiteSpace(ForecastDriver))
        {
            ForecastFeedback = "Enter a forecast driver.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ForecastValue))
        {
            ForecastFeedback = "Enter a forecast value.";
            return;
        }

        if (!TryParseOptionalDate(ForecastAppliesFromText, out var appliesFrom) ||
            !TryParseOptionalDate(ForecastAppliesToText, out var appliesTo))
        {
            ForecastFeedback = "Use forecast dates as yyyy-MM-dd.";
            return;
        }

        if (appliesFrom is not null &&
            appliesTo is not null &&
            appliesFrom.Value > appliesTo.Value)
        {
            ForecastFeedback = "Forecast start date must be before end date.";
            return;
        }

        var savedAssumption = _forecastPlanning.SaveAssumption(
            _editingForecastAssumptionId,
            ForecastDriver,
            ForecastValue,
            ForecastUnit,
            appliesFrom,
            appliesTo,
            ForecastSourceNotes,
            ForecastIsActive);

        if (savedAssumption is null)
        {
            ForecastFeedback = "Forecast assumption could not be saved.";
            return;
        }

        ForecastFeedback = $"Saved {savedAssumption.Driver}.";
        NewForecastAssumption(clearFeedback: false);
        RefreshForecastAssumptions();
    }

    private void BeginEditForecastAssumption(ForecastAssumption? assumption)
    {
        if (assumption is null)
        {
            return;
        }

        _editingForecastAssumptionId = assumption.Id;
        ForecastDriver = assumption.Driver;
        ForecastValue = assumption.Value;
        ForecastUnit = assumption.Unit;
        ForecastAppliesFromText = assumption.AppliesFrom?.ToString("yyyy-MM-dd") ?? string.Empty;
        ForecastAppliesToText = assumption.AppliesTo?.ToString("yyyy-MM-dd") ?? string.Empty;
        ForecastSourceNotes = assumption.SourceNotes ?? string.Empty;
        ForecastIsActive = assumption.IsActive;
        ForecastFeedback = $"Editing {assumption.Driver}.";
        OnPropertyChanged(nameof(ForecastEditorTitle));
    }

    private void DeleteForecastAssumption(ForecastAssumption? assumption)
    {
        if (assumption is null)
        {
            return;
        }

        if (_forecastPlanning.DeleteAssumption(assumption.Id))
        {
            ForecastFeedback = $"Deleted {assumption.Driver}.";

            if (_editingForecastAssumptionId == assumption.Id)
            {
                NewForecastAssumption(clearFeedback: false);
            }

            RefreshForecastAssumptions();
        }
    }

    private void NewForecastAssumption()
    {
        NewForecastAssumption(clearFeedback: true);
    }

    private void NewForecastAssumption(bool clearFeedback)
    {
        _editingForecastAssumptionId = null;
        ForecastDriver = string.Empty;
        ForecastValue = string.Empty;
        ForecastUnit = string.Empty;
        ForecastAppliesFromText = string.Empty;
        ForecastAppliesToText = string.Empty;
        ForecastSourceNotes = string.Empty;
        ForecastIsActive = true;

        if (clearFeedback)
        {
            ForecastFeedback = string.Empty;
        }

        OnPropertyChanged(nameof(ForecastEditorTitle));
    }

    private void SaveFirebaseSettings(bool showFeedback)
    {
        _firebaseSettings.DatabaseUrl = FirebaseDatabaseUrl;
        _firebaseSettings.RootPath = FirebaseRootPath;
        _firebaseSettings.WebApiKey = FirebaseWebApiKey;
        _firebaseSettings.UseRealtimeDatabase = UseFirebaseRealtimeDatabase;
        _firebaseSettings.UseAuthenticatedUserPath = UseAuthenticatedUserPath;
        _firebaseAuth.ConfigureApiKey(FirebaseWebApiKey);
        FirebaseDatabaseUrl = _firebaseSettings.DatabaseUrl;
        FirebaseRootPath = _firebaseSettings.RootPath;
        FirebaseWebApiKey = _firebaseSettings.WebApiKey;

        if (showFeedback)
        {
            SettingsFeedback = UseFirebaseRealtimeDatabase switch
            {
                false => "Firebase disabled. Local JSON is active.",
                true when UseAuthenticatedUserPath && !_firebaseAuth.IsSignedIn => "Firebase settings saved. Sign in before cloud sync.",
                true when UseAuthenticatedUserPath => "Firebase settings saved with user-scoped sync.",
                _ => "Firebase settings saved with shared root path for testing."
            };
        }

        RefreshStorageProperties();
    }

    private async Task PushCurrentTransactionsAsync()
    {
        SaveFirebaseSettings(false);

        if (!_firebaseSettings.IsActive)
        {
            SettingsFeedback = "Add a Firebase database URL before pushing.";
            return;
        }

        if (!TryBeginCloudSync(out var feedback))
        {
            SettingsFeedback = feedback;
            RefreshStorageProperties();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                SettingsFeedback = feedback;
                return;
            }

            _workspace.PersistTransactions();
            await Task.CompletedTask;
            SettingsFeedback = _workspace.PersistenceStatus;
            RecordSyncSuccess(
                "Transactions",
                "Push cloud",
                SettingsFeedback,
                IsSuccessfulSyncStatus(SettingsFeedback));
        }
        finally
        {
            EndCloudSync();
            RefreshStorageProperties();
        }
    }

    private async Task ReloadTransactionsAsync()
    {
        SaveFirebaseSettings(false);

        if (!_firebaseSettings.IsActive)
        {
            SettingsFeedback = "Add a Firebase database URL before reloading.";
            return;
        }

        if (!TryBeginCloudSync(out var feedback))
        {
            SettingsFeedback = feedback;
            RefreshStorageProperties();
            return;
        }

        try
        {
            if (!CanUseFirebaseCloudAction(out feedback))
            {
                SettingsFeedback = feedback;
                return;
            }

            var loaded = _workspace.ReloadTransactions();
            await Task.CompletedTask;
            SettingsFeedback = loaded
                ? _workspace.PersistenceStatus
                : "No Firebase data loaded. Local data remains active.";
            RecordSyncSuccess("Transactions", "Pull cloud", SettingsFeedback, loaded);
        }
        finally
        {
            EndCloudSync();
            RefreshStorageProperties();
        }
    }

    private void SignIn()
    {
        SaveFirebaseSettings(false);
        SignInOrCreateAccount(createAccount: false);
    }

    private void CreateAccount()
    {
        SaveFirebaseSettings(false);
        SignInOrCreateAccount(createAccount: true);
    }

    private void SignInOrCreateAccount(bool createAccount)
    {
        var signedIn = createAccount
            ? _firebaseAuth.SignUpWithEmailPassword(AuthEmail, AuthPassword)
            : _firebaseAuth.SignInWithEmailPassword(AuthEmail, AuthPassword);

        if (signedIn)
        {
            AuthPassword = string.Empty;
            UseAuthenticatedUserPath = true;
            _firebaseSettings.UseAuthenticatedUserPath = true;
        }

        SettingsFeedback = _firebaseAuth.Status;
        RefreshStorageProperties();
    }

    private void SignOut()
    {
        _firebaseAuth.SignOut();
        SettingsFeedback = "Signed out of Firebase Auth.";
        RefreshStorageProperties();
    }

    private void ToggleStorageDetails()
    {
        ShowStorageDetails = !ShowStorageDetails;
    }

    private void RefreshStorageProperties()
    {
        OnPropertyChanged(nameof(StorageMode));
        OnPropertyChanged(nameof(TransactionStorePath));
        OnPropertyChanged(nameof(FirebaseEndpointPreview));
        OnPropertyChanged(nameof(FirebaseAuthStatus));
        OnPropertyChanged(nameof(FirebaseSecuritySummary));
    }

    private bool TryBeginCloudSync(out string feedback)
    {
        if (IsCloudSyncing)
        {
            feedback = "Cloud sync is already running.";
            return false;
        }

        feedback = string.Empty;
        IsCloudSyncing = true;
        return true;
    }

    private void EndCloudSync()
    {
        IsCloudSyncing = false;
    }

    private static void RecordSyncSuccess(
        string area,
        string operation,
        string detail,
        bool success)
    {
        if (success)
        {
            SyncMetadataService.Instance.RecordSuccess(area, operation, detail);
        }
    }

    private static bool IsSuccessfulSyncStatus(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Contains("saved", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("loaded", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("active", StringComparison.OrdinalIgnoreCase);
    }

    private bool CanUseFirebaseCloudAction(out string feedback)
    {
        feedback = string.Empty;

        if (!_firebaseSettings.IsActive)
        {
            feedback = "Turn on Firebase and add a database URL first.";
            return false;
        }

        if (_firebaseSettings.UseAuthenticatedUserPath && !_firebaseAuth.IsSignedIn)
        {
            feedback = "Sign in to Firebase Auth before using user-scoped cloud sync.";
            return false;
        }

        return true;
    }

    private void RefreshBudgetProperties()
    {
        var budgetPlan = _budgetPlanSettings.CurrentPlan;
        MonthlyIncomeText = FormatMoneyInput(budgetPlan.MonthlyIncomeChf);
        FixedCostsText = FormatMoneyInput(budgetPlan.FixedCostsChf);
        SavingsAllocationText = FormatMoneyInput(budgetPlan.SavingsAllocationChf);
        VariableSpendBudgetText = FormatMoneyInput(budgetPlan.VariableSpendBudgetChf);
        OnPropertyChanged(nameof(BudgetPlanSource));
        OnPropertyChanged(nameof(EffectiveVariableBudgetDisplay));
        OnPropertyChanged(nameof(BudgetSyncStatus));
    }

    private void RefreshForecastAssumptions()
    {
        ForecastAssumptions.Clear();

        foreach (var assumption in _forecastPlanning.Assumptions)
        {
            ForecastAssumptions.Add(assumption);
        }

        OnPropertyChanged(nameof(ForecastAssumptionSummary));
        OnPropertyChanged(nameof(ForecastStorePath));
        OnPropertyChanged(nameof(ForecastCloudStorePath));
        OnPropertyChanged(nameof(ForecastSyncStatus));
        OnPropertyChanged(nameof(HasForecastAssumptions));
        OnPropertyChanged(nameof(HasNoForecastAssumptions));
    }

    private static bool TryParseMoney(string value, out decimal amount)
    {
        value = value.Trim();

        if (string.IsNullOrWhiteSpace(value))
        {
            amount = 0m;
            return true;
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    private static bool TryParseOptionalDate(string value, out DateOnly? date)
    {
        date = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!DateOnly.TryParse(value.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed) &&
            !DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }

    private static string FormatMoneyInput(decimal value)
    {
        return value == 0
            ? string.Empty
            : value.ToString("0.##", CultureInfo.CurrentCulture);
    }
}
