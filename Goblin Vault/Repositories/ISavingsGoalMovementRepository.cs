using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface ISavingsGoalMovementRepository
{
    string StorePath { get; }
    string LastError { get; }
    bool StoreExists { get; }

    IReadOnlyList<SavingsGoalMovement> LoadMovements();
    void SaveMovements(IEnumerable<SavingsGoalMovement> movements);
}
