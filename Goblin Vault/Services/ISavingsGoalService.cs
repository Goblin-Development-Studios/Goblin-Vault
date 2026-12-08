using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface ISavingsGoalService
{
    event EventHandler? GoalsChanged;

    IReadOnlyList<SavingsGoal> Goals { get; }
    IReadOnlyList<SavingsGoalMovement> Movements { get; }
    string StorePath { get; }
    string MovementStorePath { get; }
    string LastError { get; }
    string SyncStatus { get; }

    SavingsGoal? SaveGoal(
        Guid? goalId,
        string goalCode,
        string name,
        string goalType,
        decimal targetChf,
        decimal? fundedChf,
        decimal? openChf,
        DateOnly? dueDate,
        string notes);

    bool DeleteGoal(Guid goalId);
    SavingsGoalMovement? AddMovement(
        Guid goalId,
        DateOnly date,
        decimal amountChf,
        string notes,
        Guid? transactionId = null, bool reservedInAccount = false, Guid? fromAccount = null, Guid? toAccount = null);
    void AssignAccounts(SavingsGoalMovement expected, Guid? from, Guid? to, bool reserve);
    bool DeleteMovement(Guid movementId);
    bool PushGoalsToCloud();
    bool PullGoalsFromCloud();
}
