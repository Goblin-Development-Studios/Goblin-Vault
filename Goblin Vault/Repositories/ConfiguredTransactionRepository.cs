using Goblin_Vault.Models;
using Goblin_Vault.Services;
namespace Goblin_Vault.Repositories;
// The account sync service owns network I/O. Edits are always saved locally first.
public sealed class ConfiguredTransactionRepository : ITransactionRepository
{
    private readonly JsonTransactionRepository _local;
    public static ConfiguredTransactionRepository Instance => AccountData.Get(() => new ConfiguredTransactionRepository(
        JsonTransactionRepository.Instance, FirebaseRealtimeDatabaseTransactionRepository.Instance,
        FirebaseRealtimeDatabaseSettings.Instance, FirebaseAuthService.Instance));
    public ConfiguredTransactionRepository(JsonTransactionRepository localRepository, FirebaseRealtimeDatabaseTransactionRepository firebaseRepository,
        FirebaseRealtimeDatabaseSettings settings, IFirebaseAuthService authService) => _local = localRepository;
    public string StorePath => _local.StorePath;
    public string LastError => _local.LastError;
    public string Status => string.IsNullOrEmpty(LastError) ? L.T("Saved on this device.") : LastError;
    public IReadOnlyList<Transaction>? LoadTransactions(IReadOnlyList<Category> categories) => _local.LoadTransactions(categories) ?? [];
    public void SaveTransactions(IEnumerable<Transaction> transactions) => _local.SaveTransactions(transactions);
}
