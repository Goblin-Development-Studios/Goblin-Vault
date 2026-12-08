using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface ITransactionRepository
{
    string StorePath { get; }
    string Status { get; }
    string LastError { get; }

    IReadOnlyList<Transaction>? LoadTransactions(IReadOnlyList<Category> categories);
    void SaveTransactions(IEnumerable<Transaction> transactions);
}
