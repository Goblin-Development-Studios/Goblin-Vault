using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface ISavingsGoalRepository
{
    string StorePath { get; }
    string LastError { get; }
    bool StoreExists { get; }

    IReadOnlyList<SavingsGoal> LoadSavingsGoals();
    void SaveSavingsGoals(IEnumerable<SavingsGoal> goals);
}
