using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IMonthlyCloseService
{
    event EventHandler? CloseLogChanged;

    string LastError { get; }
    string SyncStatus { get; }
    IReadOnlyList<CloseLogEntry> LoadCloseLog();
    CloseLogEntry? CloseMonth(FinanceDashboardSnapshot snapshot, string notes);
    bool PushCloseLogToCloud();
    bool PullCloseLogFromCloud();
}
