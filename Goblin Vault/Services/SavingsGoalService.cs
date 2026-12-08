using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class SavingsGoalService : ISavingsGoalService
{
    private readonly ISavingsGoalRepository _localRepository;
    private readonly ISavingsGoalRepository _cloudRepository;
    private readonly ISavingsGoalMovementRepository _movementRepository;
    private readonly ISavingsGoalMovementRepository _cloudMovementRepository;
    private readonly List<SavingsGoal> _goals;
    private readonly List<SavingsGoalMovement> _movements;

    public static ISavingsGoalService Instance => Goblin_Vault.Services.AccountData.Get<ISavingsGoalService>(() => new SavingsGoalService(
        FinanceSeedDataService.Instance,
        JsonSavingsGoalRepository.Instance,
        FirebaseSavingsGoalRepository.Instance,
        JsonSavingsGoalMovementRepository.Instance,
        FirebaseSavingsGoalMovementRepository.Instance));

    public SavingsGoalService(
        IFinanceSeedDataService seedData,
        ISavingsGoalRepository repository)
        : this(seedData, repository, repository, JsonSavingsGoalMovementRepository.Instance)
    {
    }

    public SavingsGoalService(
        IFinanceSeedDataService seedData,
        ISavingsGoalRepository localRepository,
        ISavingsGoalRepository cloudRepository)
        : this(seedData, localRepository, cloudRepository, JsonSavingsGoalMovementRepository.Instance)
    {
    }

    public SavingsGoalService(
        IFinanceSeedDataService seedData,
        ISavingsGoalRepository localRepository,
        ISavingsGoalRepository cloudRepository,
        ISavingsGoalMovementRepository movementRepository)
        : this(seedData, localRepository, cloudRepository, movementRepository, movementRepository)
    {
    }

    public SavingsGoalService(
        IFinanceSeedDataService seedData,
        ISavingsGoalRepository localRepository,
        ISavingsGoalRepository cloudRepository,
        ISavingsGoalMovementRepository movementRepository,
        ISavingsGoalMovementRepository cloudMovementRepository)
    {
        _localRepository = localRepository;
        _cloudRepository = cloudRepository;
        _movementRepository = movementRepository;
        _cloudMovementRepository = cloudMovementRepository;
        _goals = localRepository.StoreExists
            ? localRepository.LoadSavingsGoals().Select(NormalizeGoal).ToList()
            : new List<SavingsGoal>();
        _movements = movementRepository.LoadMovements().Select(NormalizeMovement).ToList();

        if (!localRepository.StoreExists)
        {
            SaveGoals();
        }

        if (!movementRepository.StoreExists)
        {
            SaveMovements();
        }
    }

    public event EventHandler? GoalsChanged;
    public void Reload()
    {
        _goals.Clear(); _goals.AddRange(_localRepository.LoadSavingsGoals().Select(NormalizeGoal));
        _movements.Clear(); _movements.AddRange(_movementRepository.LoadMovements().Select(NormalizeMovement));
        GoalsChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<SavingsGoal> Goals => _goals;
    public IReadOnlyList<SavingsGoalMovement> Movements => _movements;
    public string StorePath => _localRepository.StorePath;
    public string MovementStorePath => _movementRepository.StorePath;
    public string LastError
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_localRepository.LastError))
            {
                return _localRepository.LastError;
            }

            if (!string.IsNullOrWhiteSpace(_movementRepository.LastError))
            {
                return _movementRepository.LastError;
            }

            return string.Empty;
        }
    }

    public string SyncStatus { get; private set; } = "Savings goals are saved locally.";

    public SavingsGoal? SaveGoal(
        Guid? goalId,
        string goalCode,
        string name,
        string goalType,
        decimal targetChf,
        decimal? fundedChf,
        decimal? openChf,
        DateOnly? dueDate,
        string notes)
    {
        var trimmedName = name.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName) || targetChf <= 0)
        {
            return null;
        }

        var existing = goalId.HasValue
            ? _goals.FirstOrDefault(goal => goal.Id == goalId.Value)
            : null;
        var savedGoalId = existing?.Id ?? Guid.NewGuid();
        var movementTotal = _movements
            .Where(movement => movement.SavingsGoalId == savedGoalId)
            .Sum(movement => movement.AmountChf);
        var effectiveFundedChf = fundedChf ??
            (openChf.HasValue ? targetChf - openChf.Value : null);
        var effectiveOpenChf = effectiveFundedChf.HasValue
            ? targetChf - effectiveFundedChf.Value
            : openChf;
        var fundingBaselineChf = effectiveFundedChf.HasValue
            ? effectiveFundedChf.Value - movementTotal
            : existing?.FundingBaselineChf;
        var savedGoal = new SavingsGoal
        {
            Id = savedGoalId,
            GoalCode = string.IsNullOrWhiteSpace(goalCode)
                ? CreateGoalCode()
                : goalCode.Trim(),
            Name = trimmedName,
            GoalType = string.IsNullOrWhiteSpace(goalType)
                ? "Other"
                : goalType.Trim(),
            TargetChf = targetChf,
            FundingBaselineChf = fundingBaselineChf,
            FundedChf = effectiveFundedChf,
            OpenChf = effectiveOpenChf,
            DueDate = dueDate,
            Status = ResolveStatus(effectiveOpenChf, dueDate),
            SourceRef = existing?.SourceRef ?? "App",
            Notes = string.IsNullOrWhiteSpace(notes)
                ? null
                : notes.Trim(),
            CreatedAt = existing?.CreatedAt ?? DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now
        };

        if (existing is not null)
        {
            var index = _goals.IndexOf(existing);
            _goals[index] = savedGoal;
        }
        else
        {
            _goals.Add(savedGoal);
        }

        SaveGoals();
        GoalsChanged?.Invoke(this, EventArgs.Empty);
        return savedGoal;
    }

    public bool DeleteGoal(Guid goalId)
    {
        var goal = _goals.FirstOrDefault(item => item.Id == goalId);

        if (goal is null)
        {
            return false;
        }

        _goals.Remove(goal);
        // Keep posted bank activity when the goal is removed.
        _movements.RemoveAll(movement => movement.SavingsGoalId == goalId && movement.ReservedInAccount);
        SaveGoals();
        SaveMovements();
        GoalsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public SavingsGoalMovement? AddMovement(
        Guid goalId,
        DateOnly date,
        decimal amountChf,
        string notes,
        Guid? transactionId = null, bool reservedInAccount = false, Guid? fromAccount = null, Guid? toAccount = null)
    {
        if (!reservedInAccount && fromAccount.HasValue && fromAccount == toAccount)
            throw new ArgumentException(L.T("Choose two different accounts."));
        if (amountChf == 0m)
        {
            return null;
        }

        if (transactionId.HasValue &&
            _movements.Any(movement => movement.TransactionId == transactionId.Value))
        {
            return null;
        }

        var goal = _goals.FirstOrDefault(item => item.Id == goalId);

        if (goal is null)
        {
            return null;
        }

        var now = DateTimeOffset.Now;
        var movement = new SavingsGoalMovement
        {
            Id = Guid.NewGuid(),
            SavingsGoalId = goal.Id,
            GoalName = goal.Name,
            Date = date,
            AmountChf = amountChf,
            TransactionId = transactionId,
            ReservedInAccount = reservedInAccount, FromAccount = fromAccount, ToAccount = toAccount,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        EnsureFundingBaseline(goal.Id, now);
        _movements.Add(movement);
        ReconcileGoalFromMovements(goal.Id, now);
        SaveGoals();
        SaveMovements();
        GoalsChanged?.Invoke(this, EventArgs.Empty);
        return movement;
    }

    public void AssignAccounts(SavingsGoalMovement expected, Guid? from, Guid? to, bool reserve)
    {
        var index = _movements.IndexOf(expected);
        if (index < 0 || expected.TransactionId != null || !reserve && from == to)
            throw new InvalidOperationException(L.T("Reopen the contribution and check the accounts."));
        _movements[index] = expected with { FromAccount = from, ToAccount = to, ReservedInAccount = reserve, UpdatedAt = DateTimeOffset.Now };
        SaveMovements(); GoalsChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool DeleteMovement(Guid movementId)
    {
        var movement = _movements.FirstOrDefault(item => item.Id == movementId);

        if (movement is null)
        {
            return false;
        }

        var now = DateTimeOffset.Now;
        EnsureFundingBaseline(movement.SavingsGoalId, now);
        _movements.Remove(movement);
        ReconcileGoalFromMovements(movement.SavingsGoalId, now);
        SaveGoals();
        SaveMovements();
        GoalsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool PushGoalsToCloud()
    {
        if (ReconcileGoalsFromMovements(DateTimeOffset.Now))
        {
            SaveGoals();
            SaveMovements();

            if (!string.IsNullOrWhiteSpace(LastError))
            {
                SyncStatus = LastError;
                return false;
            }
        }

        var snapshot = SortGoals(_goals);
        var movementSnapshot = SortMovements(_movements);
        _cloudRepository.SaveSavingsGoals(snapshot);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        _cloudMovementRepository.SaveMovements(movementSnapshot);

        if (!string.IsNullOrWhiteSpace(_cloudMovementRepository.LastError))
        {
            SyncStatus = _cloudMovementRepository.LastError;
            return false;
        }

        SyncStatus = $"{snapshot.Count} savings goals and {movementSnapshot.Count} funding movements pushed to Firebase.";
        return true;
    }

    public bool PullGoalsFromCloud()
    {
        var cloudGoals = _cloudRepository.LoadSavingsGoals();

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        var cloudMovements = _cloudMovementRepository.LoadMovements();

        if (!string.IsNullOrWhiteSpace(_cloudMovementRepository.LastError))
        {
            SyncStatus = _cloudMovementRepository.LastError;
            return false;
        }

        var mergedGoals = MergeGoals(_goals, cloudGoals);
        ReplaceGoals(mergedGoals);
        var mergedMovements = MergeMovements(_movements, cloudMovements);
        ReplaceMovements(mergedMovements);
        ReconcileGoalsFromMovements(DateTimeOffset.Now);
        SaveGoals();
        SaveMovements();

        if (!string.IsNullOrWhiteSpace(LastError))
        {
            SyncStatus = LastError;
            return false;
        }

        _cloudRepository.SaveSavingsGoals(_goals);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        _cloudMovementRepository.SaveMovements(_movements);

        if (!string.IsNullOrWhiteSpace(_cloudMovementRepository.LastError))
        {
            SyncStatus = _cloudMovementRepository.LastError;
            return false;
        }

        SyncStatus = cloudGoals.Count == 0 && cloudMovements.Count == 0
            ? "Firebase had no savings goal data; local goals and movements were kept and pushed."
            : $"{_goals.Count} savings goals and {_movements.Count} funding movements synced from Firebase.";
        GoalsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void SaveGoals()
    {
        _localRepository.SaveSavingsGoals(SortGoals(_goals));
        _goals.Clear();
        _goals.AddRange(SortGoals(_localRepository.LoadSavingsGoals().Select(NormalizeGoal)));
        SyncStatus = string.IsNullOrWhiteSpace(_localRepository.LastError)
            ? "Savings goals are saved locally."
            : _localRepository.LastError;
    }

    private void SaveMovements()
    {
        _movementRepository.SaveMovements(SortMovements(_movements));
        _movements.Clear();
        _movements.AddRange(SortMovements(_movementRepository.LoadMovements().Select(NormalizeMovement)));

        if (!string.IsNullOrWhiteSpace(_movementRepository.LastError))
        {
            SyncStatus = _movementRepository.LastError;
        }
    }

    private string CreateGoalCode()
    {
        var nextNumber = _goals
            .Select(goal => goal.GoalCode)
            .Select(ParseGoalNumber)
            .DefaultIfEmpty(0)
            .Max() + 1;
        return $"SG-{nextNumber:D3}";
    }

    private static int ParseGoalNumber(string goalCode)
    {
        if (goalCode.StartsWith("SG-", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(goalCode[3..], out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static SavingsGoal NormalizeGoal(SavingsGoal goal)
    {
        return new SavingsGoal
        {
            Id = goal.Id,
            GoalCode = goal.GoalCode,
            Name = goal.Name,
            GoalType = goal.GoalType,
            TargetChf = goal.TargetChf,
            FundingBaselineChf = goal.FundingBaselineChf,
            FundedChf = goal.FundedChf,
            OpenChf = goal.OpenChf,
            DueDate = goal.DueDate,
            Status = ResolveStatus(goal.OpenChf, goal.DueDate),
            SourceRef = goal.SourceRef,
            Notes = goal.Notes,
            CreatedAt = goal.CreatedAt == default ? DateTimeOffset.Now : goal.CreatedAt,
            UpdatedAt = goal.UpdatedAt == default ? DateTimeOffset.Now : goal.UpdatedAt
        };
    }

    private SavingsGoalMovement NormalizeMovement(SavingsGoalMovement movement)
    {
        var goalName = string.IsNullOrWhiteSpace(movement.GoalName)
            ? _goals.FirstOrDefault(goal => goal.Id == movement.SavingsGoalId)?.Name ?? string.Empty
            : movement.GoalName;

        return new SavingsGoalMovement
        {
            Id = movement.Id,
            SavingsGoalId = movement.SavingsGoalId,
            GoalName = goalName,
            Date = movement.Date == default
                ? DateOnly.FromDateTime(DateTime.Today)
                : movement.Date,
            AmountChf = movement.AmountChf,
            TransactionId = movement.TransactionId,
            ReservedInAccount = movement.ReservedInAccount, FromAccount = movement.FromAccount, ToAccount = movement.ToAccount,
            Notes = movement.Notes,
            CreatedAt = movement.CreatedAt == default ? DateTimeOffset.Now : movement.CreatedAt,
            UpdatedAt = movement.UpdatedAt == default ? DateTimeOffset.Now : movement.UpdatedAt
        };
    }

    private bool EnsureFundingBaseline(Guid goalId, DateTimeOffset updatedAt)
    {
        var goal = _goals.FirstOrDefault(item => item.Id == goalId);

        if (goal is null || goal.FundingBaselineChf.HasValue)
        {
            return false;
        }

        var currentFundedChf = ResolveCurrentFunded(goal);
        var movementTotal = _movements
            .Where(movement => movement.SavingsGoalId == goal.Id)
            .Sum(movement => movement.AmountChf);
        var updatedGoal = new SavingsGoal
        {
            Id = goal.Id,
            GoalCode = goal.GoalCode,
            Name = goal.Name,
            GoalType = goal.GoalType,
            TargetChf = goal.TargetChf,
            FundingBaselineChf = currentFundedChf - movementTotal,
            FundedChf = goal.FundedChf,
            OpenChf = goal.OpenChf,
            DueDate = goal.DueDate,
            Status = goal.Status,
            SourceRef = goal.SourceRef,
            Notes = goal.Notes,
            CreatedAt = goal.CreatedAt,
            UpdatedAt = updatedAt
        };
        var index = _goals.IndexOf(goal);
        _goals[index] = updatedGoal;
        return true;
    }

    private bool ReconcileGoalsFromMovements(DateTimeOffset updatedAt)
    {
        var changed = false;

        foreach (var goal in _goals.ToArray())
        {
            changed |= ReconcileGoalFromMovements(goal.Id, updatedAt);
        }

        return changed;
    }

    private bool ReconcileGoalFromMovements(Guid goalId, DateTimeOffset updatedAt)
    {
        var goal = _goals.FirstOrDefault(item => item.Id == goalId);

        if (goal is null)
        {
            return false;
        }

        var movementTotal = _movements
            .Where(movement => movement.SavingsGoalId == goal.Id)
            .Sum(movement => movement.AmountChf);

        if (!goal.FundingBaselineChf.HasValue && movementTotal == 0m && !_movements.Any(movement => movement.SavingsGoalId == goal.Id))
        {
            return false;
        }

        var baselineChf = goal.FundingBaselineChf ?? (ResolveCurrentFunded(goal) - movementTotal);
        var fundedChf = baselineChf + movementTotal;
        var openChf = goal.TargetChf - fundedChf;
        var status = ResolveStatus(openChf, goal.DueDate);

        if (goal.FundingBaselineChf == baselineChf &&
            goal.FundedChf == fundedChf &&
            goal.OpenChf == openChf &&
            goal.Status == status)
        {
            return false;
        }

        var updatedGoal = new SavingsGoal
        {
            Id = goal.Id,
            GoalCode = goal.GoalCode,
            Name = goal.Name,
            GoalType = goal.GoalType,
            TargetChf = goal.TargetChf,
            FundingBaselineChf = baselineChf,
            FundedChf = fundedChf,
            OpenChf = openChf,
            DueDate = goal.DueDate,
            Status = status,
            SourceRef = goal.SourceRef,
            Notes = goal.Notes,
            CreatedAt = goal.CreatedAt,
            UpdatedAt = updatedAt
        };
        var index = _goals.IndexOf(goal);
        _goals[index] = updatedGoal;
        return true;
    }

    private static decimal ResolveCurrentFunded(SavingsGoal goal)
    {
        if (goal.FundedChf.HasValue)
        {
            return goal.FundedChf.Value;
        }

        if (goal.OpenChf.HasValue)
        {
            return goal.TargetChf - goal.OpenChf.Value;
        }

        return 0m;
    }

    private static SavingsGoalStatus ResolveStatus(decimal? openChf, DateOnly? dueDate)
    {
        if (openChf is null)
        {
            return SavingsGoalStatus.MissingOpenBalance;
        }

        if (openChf.Value < 0)
        {
            return SavingsGoalStatus.OverfundedReview;
        }

        if (openChf.Value == 0)
        {
            return SavingsGoalStatus.Funded;
        }

        if (dueDate is not null && dueDate.Value < DateOnly.FromDateTime(DateTime.Today))
        {
            return SavingsGoalStatus.OpenPastDue;
        }

        return SavingsGoalStatus.InProgress;
    }

    private static IReadOnlyList<SavingsGoal> SortGoals(IEnumerable<SavingsGoal> goals)
    {
        return goals
            .OrderBy(goal => goal.DueDate ?? DateOnly.MaxValue)
            .ThenBy(goal => goal.GoalCode)
            .ThenBy(goal => goal.Name)
            .ToArray();
    }

    private static IReadOnlyList<SavingsGoalMovement> SortMovements(IEnumerable<SavingsGoalMovement> movements)
    {
        return movements
            .OrderByDescending(movement => movement.Date)
            .ThenByDescending(movement => movement.CreatedAt)
            .ToArray();
    }

    private void ReplaceGoals(IEnumerable<SavingsGoal> goals)
    {
        _goals.Clear();
        _goals.AddRange(SortGoals(goals.Select(NormalizeGoal)));
    }

    private void ReplaceMovements(IEnumerable<SavingsGoalMovement> movements)
    {
        _movements.Clear();
        _movements.AddRange(SortMovements(movements.Select(NormalizeMovement)));
    }

    private static IReadOnlyList<SavingsGoal> MergeGoals(
        IEnumerable<SavingsGoal> localGoals,
        IEnumerable<SavingsGoal> cloudGoals)
    {
        var merged = new Dictionary<Guid, SavingsGoal>();

        foreach (var goal in localGoals.Concat(cloudGoals).Select(NormalizeGoal))
        {
            if (!merged.TryGetValue(goal.Id, out var existing) ||
                goal.UpdatedAt > existing.UpdatedAt)
            {
                merged[goal.Id] = goal;
            }
        }

        return SortGoals(merged.Values);
    }

    private IReadOnlyList<SavingsGoalMovement> MergeMovements(
        IEnumerable<SavingsGoalMovement> localMovements,
        IEnumerable<SavingsGoalMovement> cloudMovements)
    {
        var merged = new Dictionary<Guid, SavingsGoalMovement>();

        foreach (var movement in localMovements.Concat(cloudMovements).Select(NormalizeMovement))
        {
            if (!merged.TryGetValue(movement.Id, out var existing) ||
                movement.UpdatedAt > existing.UpdatedAt)
            {
                merged[movement.Id] = movement;
            }
        }

        return SortMovements(merged.Values);
    }
}

