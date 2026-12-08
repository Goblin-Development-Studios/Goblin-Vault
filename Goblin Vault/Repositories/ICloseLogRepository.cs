using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface ICloseLogRepository
{
    string StorePath { get; }
    string LastError { get; }

    IReadOnlyList<CloseLogEntry> LoadCloseLog();
    void SaveCloseLog(IEnumerable<CloseLogEntry> entries);
}
