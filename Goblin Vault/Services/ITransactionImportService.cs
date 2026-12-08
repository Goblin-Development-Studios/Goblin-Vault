using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface ITransactionImportService
{
    IReadOnlyList<ImportSourcePreset> Presets { get; }

    Task<TransactionImportResult> ImportCsvAsync(
        Stream stream,
        string sourceName,
        ImportSourcePreset preset,
        IReadOnlyList<Category> categories,
        IReadOnlyCollection<Transaction> existingTransactions);
}
