using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface IReceiptRepository
{
    string StorePath { get; }
    string LastError { get; }
    bool StoreExists { get; }

    IReadOnlyList<Receipt> LoadReceipts();
    void SaveReceipts(IEnumerable<Receipt> receipts);
}
