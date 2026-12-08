using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface IImportBatchRepository
{
    string StorePath { get; }
    string LastError { get; }

    IReadOnlyList<ImportBatch> LoadImportBatches();
    void SaveImportBatches(IEnumerable<ImportBatch> importBatches);
}
