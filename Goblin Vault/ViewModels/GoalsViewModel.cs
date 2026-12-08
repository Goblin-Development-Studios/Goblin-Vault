using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class GoalsViewModel : ViewModelBase
{
    private readonly ISavingsGoalService _savingsGoalService;
    private readonly IFinanceWorkspaceService _workspace;
    private Guid? _editingGoalId;
    private string _goalCode = string.Empty;
    private string _name = string.Empty;
    private string _goalType = string.Empty;
    private string _targetText = string.Empty;
    private string _fundedText = string.Empty;
    private string _openText = string.Empty;
    private string _dueDateText = string.Empty;
    private string _notes = string.Empty;
    private SavingsGoal? _selectedMovementGoal;
    private Transaction? _selectedApprovedTransaction;
    private string _movementDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
    private string _movementAmountText = string.Empty;
    private string _movementNotes = string.Empty;
    private string _linkedTransactionAmountText = string.Empty;
    private string _linkedTransactionNotes = string.Empty;
    private string _feedback = string.Empty;
    private bool _showStorageDetails;
    private bool _isCloudSyncing;

    public GoalsViewModel()
        : this(SavingsGoalService.Instance, FinanceWorkspaceService.Instance)
    {
    }

    public GoalsViewModel(ISavingsGoalService savingsGoalService)
        : this(savingsGoalService, FinanceWorkspaceService.Instance)
    {
    }

    public GoalsViewModel(
        ISavingsGoalService savingsGoalService,
        IFinanceWorkspaceService workspace)
    {
        _savingsGoalService = savingsGoalService;
        _workspace = workspace;
        SavingsGoals = new ObservableCollection<SavingsGoal>();
        Movements = new ObservableCollection<SavingsGoalMovement>();
        ApprovedTransactions = new ObservableCollection<Transaction>();
        SaveGoalCommand = new Command(SaveGoal);
        NewGoalCommand = new Command(NewGoal);
        EditGoalCommand = new Command<SavingsGoal>(BeginEdit);
        DeleteGoalCommand = new Command<SavingsGoal>(DeleteGoal);
        AddMovementCommand = new Command(AddMovement);
        LinkTransactionCommand = new Command(LinkTransaction);
        DeleteMovementCommand = new Command<SavingsGoalMovement>(DeleteMovement);
        PushGoalsCommand = new Command(async () => await PushGoalsAsync());
        PullGoalsCommand = new Command(async () => await PullGoalsAsync());
        ToggleStorageDetailsCommand = new Command(ToggleStorageDetails);
        savingsGoalService.GoalsChanged += (_, _) => RefreshGoals();
        workspace.TransactionsChanged += (_, _) => RefreshApprovedTransactions();
        RefreshGoals();
    }

    public ObservableCollection<SavingsGoal> SavingsGoals { get; }
    public ObservableCollection<SavingsGoalMovement> Movements { get; }
    public ObservableCollection<Transaction> ApprovedTransactions { get; }
    public ICommand SaveGoalCommand { get; }
    public ICommand NewGoalCommand { get; }
    public ICommand EditGoalCommand { get; }
    public ICommand DeleteGoalCommand { get; }
    public ICommand AddMovementCommand { get; }
    public ICommand LinkTransactionCommand { get; }
    public ICommand DeleteMovementCommand { get; }
    public ICommand PushGoalsCommand { get; }
    public ICommand PullGoalsCommand { get; }
    public ICommand ToggleStorageDetailsCommand { get; }

    public string EditorTitle => _editingGoalId is null ? "New Goal" : "Edit Goal";
    public string GoalSummary => SavingsGoals.Count == 1
        ? "1 savings goal"
        : $"{SavingsGoals.Count} savings goals";
    public string HealthSummary
    {
        get
        {
            var missing = SavingsGoals.Count(goal => goal.Status == SavingsGoalStatus.MissingOpenBalance);
            var overfunded = SavingsGoals.Count(goal => goal.Status == SavingsGoalStatus.OverfundedReview);
            var pastDue = SavingsGoals.Count(goal => goal.Status == SavingsGoalStatus.OpenPastDue);

            return $"{missing} missing, {overfunded} overfunded, {pastDue} past due";
        }
    }

    public string StorePath => _savingsGoalService.StorePath;
    public string MovementStorePath => _savingsGoalService.MovementStorePath;
    public string SyncStatus => _savingsGoalService.SyncStatus;
    public bool HasGoals => SavingsGoals.Count > 0;
    public bool HasNoGoals => !HasGoals;
    public bool HasMovements => Movements.Count > 0;
    public bool HasNoMovements => !HasMovements;
    public bool HasApprovedTransactions => ApprovedTransactions.Count > 0;
    public bool HasNoApprovedTransactions => !HasApprovedTransactions;
    public bool CanAddMovement => SelectedMovementGoal is not null;
    public bool CanLinkTransaction => SelectedMovementGoal is not null && SelectedApprovedTransaction is not null;
    public bool CanRunCloudSync => !IsCloudSyncing;
    public string EmptyGoalsMessage => "No savings goals yet.";
    public string EmptyMovementsMessage => "No funding movements yet.";
    public string EmptyApprovedTransactionsMessage => "No approved transactions available";
    public string MovementSummary => Movements.Count == 1
        ? "1 funding movement"
        : $"{Movements.Count} funding movements";
    public string ApprovedTransactionSummary => ApprovedTransactions.Count == 1
        ? "1 approved transaction available"
        : $"{ApprovedTransactions.Count} approved transactions available";

    public string GoalCode
    {
        get => _goalCode;
        set => SetProperty(ref _goalCode, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string GoalType
    {
        get => _goalType;
        set => SetProperty(ref _goalType, value);
    }

    public string TargetText
    {
        get => _targetText;
        set => SetProperty(ref _targetText, value);
    }

    public string FundedText
    {
        get => _fundedText;
        set => SetProperty(ref _fundedText, value);
    }

    public string OpenText
    {
        get => _openText;
        set => SetProperty(ref _openText, value);
    }

    public string DueDateText
    {
        get => _dueDateText;
        set => SetProperty(ref _dueDateText, value);
    }

    public string Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public SavingsGoal? SelectedMovementGoal
    {
        get => _selectedMovementGoal;
        set
        {
            if (SetProperty(ref _selectedMovementGoal, value))
            {
                OnPropertyChanged(nameof(CanAddMovement));
                OnPropertyChanged(nameof(CanLinkTransaction));
            }
        }
    }

    public Transaction? SelectedApprovedTransaction
    {
        get => _selectedApprovedTransaction;
        set
        {
            if (SetProperty(ref _selectedApprovedTransaction, value))
            {
                ApplySelectedApprovedTransaction();
                OnPropertyChanged(nameof(CanLinkTransaction));
            }
        }
    }

    public string MovementDateText
    {
        get => _movementDateText;
        set => SetProperty(ref _movementDateText, value);
    }

    public string MovementAmountText
    {
        get => _movementAmountText;
        set => SetProperty(ref _movementAmountText, value);
    }

    public string MovementNotes
    {
        get => _movementNotes;
        set => SetProperty(ref _movementNotes, value);
    }

    public string LinkedTransactionAmountText
    {
        get => _linkedTransactionAmountText;
        set => SetProperty(ref _linkedTransactionAmountText, value);
    }

    public string LinkedTransactionNotes
    {
        get => _linkedTransactionNotes;
        set => SetProperty(ref _linkedTransactionNotes, value);
    }

    public string Feedback
    {
        get => _feedback;
        private set
        {
            if (SetProperty(ref _feedback, value))
            {
                OnPropertyChanged(nameof(HasFeedback));
            }
        }
    }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(Feedback);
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

    private void RefreshGoals()
    {
        var selectedGoalId = SelectedMovementGoal?.Id;
        SavingsGoals.Clear();

        foreach (var goal in _savingsGoalService.Goals)
        {
            SavingsGoals.Add(goal);
        }

        SelectedMovementGoal = SavingsGoals.FirstOrDefault(goal => goal.Id == selectedGoalId)
            ?? SavingsGoals.FirstOrDefault();
        RefreshMovements();
        RefreshApprovedTransactions();
        OnPropertyChanged(nameof(GoalSummary));
        OnPropertyChanged(nameof(HealthSummary));
        OnPropertyChanged(nameof(HasGoals));
        OnPropertyChanged(nameof(HasNoGoals));
        OnPropertyChanged(nameof(CanAddMovement));
        OnPropertyChanged(nameof(CanLinkTransaction));
        OnPropertyChanged(nameof(EmptyGoalsMessage));
        OnPropertyChanged(nameof(StorePath));
        OnPropertyChanged(nameof(MovementStorePath));
        OnPropertyChanged(nameof(SyncStatus));
    }

    private void RefreshMovements()
    {
        Movements.Clear();

        foreach (var movement in _savingsGoalService.Movements)
        {
            Movements.Add(movement);
        }

        OnPropertyChanged(nameof(MovementSummary));
        OnPropertyChanged(nameof(HasMovements));
        OnPropertyChanged(nameof(HasNoMovements));
        OnPropertyChanged(nameof(EmptyMovementsMessage));
    }

    private void RefreshApprovedTransactions()
    {
        var selectedTransactionId = SelectedApprovedTransaction?.Id;
        var linkedTransactionIds = _savingsGoalService.Movements
            .Where(movement => movement.TransactionId.HasValue)
            .Select(movement => movement.TransactionId!.Value)
            .ToHashSet();

        ApprovedTransactions.Clear();

        foreach (var transaction in _workspace.Transactions
                     .Where(transaction => transaction.ReviewStatus == ReviewStatus.Approved)
                     .Where(transaction => !linkedTransactionIds.Contains(transaction.Id))
                     .OrderByDescending(transaction => transaction.Date)
                     .ThenBy(transaction => transaction.CounterpartyDisplay))
        {
            ApprovedTransactions.Add(transaction);
        }

        SelectedApprovedTransaction = ApprovedTransactions.FirstOrDefault(transaction => transaction.Id == selectedTransactionId);

        if (SelectedApprovedTransaction is null)
        {
            LinkedTransactionAmountText = string.Empty;
            LinkedTransactionNotes = string.Empty;
        }

        OnPropertyChanged(nameof(ApprovedTransactionSummary));
        OnPropertyChanged(nameof(HasApprovedTransactions));
        OnPropertyChanged(nameof(HasNoApprovedTransactions));
        OnPropertyChanged(nameof(CanLinkTransaction));
        OnPropertyChanged(nameof(EmptyApprovedTransactionsMessage));
    }

    private void ApplySelectedApprovedTransaction()
    {
        if (SelectedApprovedTransaction is null)
        {
            LinkedTransactionAmountText = string.Empty;
            LinkedTransactionNotes = string.Empty;
            return;
        }

        LinkedTransactionAmountText = FormatMoneyInput(SelectedApprovedTransaction.AmountChf);
        LinkedTransactionNotes = $"{SelectedApprovedTransaction.CounterpartyDisplay} | {SelectedApprovedTransaction.CategoryName}";
    }

    private void SaveGoal()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Feedback = "Enter a goal name.";
            return;
        }

        if (!TryParseRequiredMoney(TargetText, out var targetChf) || targetChf <= 0)
        {
            Feedback = "Enter a positive target amount.";
            return;
        }

        if (!TryParseOptionalMoney(FundedText, out var fundedChf) ||
            !TryParseOptionalMoney(OpenText, out var openChf))
        {
            Feedback = "Use valid CHF amounts.";
            return;
        }

        if (!TryParseOptionalDate(DueDateText, out var dueDate))
        {
            Feedback = "Use due date format yyyy-MM-dd.";
            return;
        }

        var savedGoal = _savingsGoalService.SaveGoal(
            _editingGoalId,
            GoalCode,
            Name,
            GoalType,
            targetChf,
            fundedChf,
            openChf,
            dueDate,
            Notes);

        if (savedGoal is null)
        {
            Feedback = "Goal could not be saved.";
            return;
        }

        Feedback = $"Saved {savedGoal.Name}.";
        NewGoal(clearFeedback: false);
        RefreshGoals();
    }

    private void BeginEdit(SavingsGoal? goal)
    {
        if (goal is null)
        {
            return;
        }

        _editingGoalId = goal.Id;
        GoalCode = goal.GoalCode;
        Name = goal.Name;
        GoalType = goal.GoalType;
        TargetText = FormatMoneyInput(goal.TargetChf);
        FundedText = goal.FundedChf.HasValue ? FormatMoneyInput(goal.FundedChf.Value) : string.Empty;
        OpenText = goal.OpenChf.HasValue ? FormatMoneyInput(goal.OpenChf.Value) : string.Empty;
        DueDateText = goal.DueDate?.ToString("yyyy-MM-dd") ?? string.Empty;
        Notes = goal.Notes ?? string.Empty;
        Feedback = $"Editing {goal.Name}.";
        OnPropertyChanged(nameof(EditorTitle));
    }

    private void DeleteGoal(SavingsGoal? goal)
    {
        if (goal is null)
        {
            return;
        }

        if (_savingsGoalService.DeleteGoal(goal.Id))
        {
            Feedback = $"Deleted {goal.Name}.";

            if (_editingGoalId == goal.Id)
            {
                NewGoal(clearFeedback: false);
            }

            RefreshGoals();
        }
    }

    private void AddMovement()
    {
        if (SelectedMovementGoal is null)
        {
            Feedback = "Create or select a goal first.";
            return;
        }

        if (!TryParseRequiredDate(MovementDateText, out var movementDate))
        {
            Feedback = "Use movement date format yyyy-MM-dd.";
            return;
        }

        if (!TryParseRequiredMoney(MovementAmountText, out var amountChf) || amountChf == 0m)
        {
            Feedback = "Enter a non-zero CHF movement.";
            return;
        }

        var movement = _savingsGoalService.AddMovement(
            SelectedMovementGoal.Id,
            movementDate,
            amountChf,
            MovementNotes);

        if (movement is null)
        {
            Feedback = "Movement could not be saved.";
            return;
        }

        Feedback = $"Saved {movement.DirectionDisplay.ToLowerInvariant()} for {movement.GoalDisplay}.";
        MovementAmountText = string.Empty;
        MovementNotes = string.Empty;
        MovementDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        RefreshGoals();
    }

    private void DeleteMovement(SavingsGoalMovement? movement)
    {
        if (movement is null)
        {
            return;
        }

        if (_savingsGoalService.DeleteMovement(movement.Id))
        {
            Feedback = $"Deleted {movement.DirectionDisplay.ToLowerInvariant()} for {movement.GoalDisplay}.";
            RefreshGoals();
        }
    }

    private void LinkTransaction()
    {
        if (SelectedMovementGoal is null)
        {
            Feedback = "Create or select a goal first.";
            return;
        }

        if (SelectedApprovedTransaction is null)
        {
            Feedback = "Choose an approved transaction.";
            return;
        }

        if (_savingsGoalService.Movements.Any(movement => movement.TransactionId == SelectedApprovedTransaction.Id))
        {
            Feedback = "That transaction is already linked.";
            RefreshApprovedTransactions();
            return;
        }

        if (!TryParseRequiredMoney(LinkedTransactionAmountText, out var amountChf) || amountChf == 0m)
        {
            Feedback = "Enter a non-zero CHF movement.";
            return;
        }

        var notes = string.IsNullOrWhiteSpace(LinkedTransactionNotes)
            ? SelectedApprovedTransaction.Description
            : LinkedTransactionNotes;
        var movement = _savingsGoalService.AddMovement(
            SelectedMovementGoal.Id,
            SelectedApprovedTransaction.Date,
            amountChf,
            notes,
            SelectedApprovedTransaction.Id);

        if (movement is null)
        {
            Feedback = "Transaction could not be linked.";
            RefreshApprovedTransactions();
            return;
        }

        Feedback = $"Linked {SelectedApprovedTransaction.CounterpartyDisplay} to {movement.GoalDisplay}.";
        SelectedApprovedTransaction = null;
        LinkedTransactionAmountText = string.Empty;
        LinkedTransactionNotes = string.Empty;
        RefreshGoals();
    }

    private async Task PushGoalsAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _savingsGoalService.PushGoalsToCloud();
            await Task.CompletedTask;
            Feedback = _savingsGoalService.SyncStatus;
            RecordSyncSuccess("Push cloud", success);
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    private async Task PullGoalsAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _savingsGoalService.PullGoalsFromCloud();
            await Task.CompletedTask;
            Feedback = _savingsGoalService.SyncStatus;
            RecordSyncSuccess("Pull cloud", success);
            RefreshGoals();
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    private bool TryBeginCloudSync()
    {
        if (IsCloudSyncing)
        {
            Feedback = "Cloud sync is already running.";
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
            SyncMetadataService.Instance.RecordSuccess("Goals", operation, _savingsGoalService.SyncStatus);
        }
    }

    private void ToggleStorageDetails()
    {
        ShowStorageDetails = !ShowStorageDetails;
    }

    private void NewGoal()
    {
        NewGoal(clearFeedback: true);
    }

    private void NewGoal(bool clearFeedback)
    {
        _editingGoalId = null;
        GoalCode = string.Empty;
        Name = string.Empty;
        GoalType = string.Empty;
        TargetText = string.Empty;
        FundedText = string.Empty;
        OpenText = string.Empty;
        DueDateText = string.Empty;
        Notes = string.Empty;

        if (clearFeedback)
        {
            Feedback = string.Empty;
        }

        OnPropertyChanged(nameof(EditorTitle));
    }

    private static bool TryParseRequiredMoney(string value, out decimal amount)
    {
        return TryParseMoney(value, allowBlank: false, out amount);
    }

    private static bool TryParseOptionalMoney(string value, out decimal? amount)
    {
        amount = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!TryParseMoney(value, allowBlank: false, out var parsed))
        {
            return false;
        }

        amount = parsed;
        return true;
    }

    private static bool TryParseMoney(string value, bool allowBlank, out decimal amount)
    {
        value = value.Trim();

        if (string.IsNullOrWhiteSpace(value))
        {
            amount = 0m;
            return allowBlank;
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) ||
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }

    private static bool TryParseOptionalDate(string value, out DateOnly? dueDate)
    {
        dueDate = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!DateOnly.TryParse(value.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed) &&
            !DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            return false;
        }

        dueDate = parsed;
        return true;
    }

    private static bool TryParseRequiredDate(string value, out DateOnly date)
    {
        date = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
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
        return value.ToString("0.##", CultureInfo.CurrentCulture);
    }
}
