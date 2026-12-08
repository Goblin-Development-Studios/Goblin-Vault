using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class MonthlyCloseService : IMonthlyCloseService
{
    private readonly ICloseLogRepository _localCloseLogRepository;
    private readonly ICloseLogRepository _cloudCloseLogRepository;

    public static IMonthlyCloseService Instance { get; } = new MonthlyCloseService(
        JsonCloseLogRepository.Instance,
        FirebaseCloseLogRepository.Instance);

    public MonthlyCloseService(ICloseLogRepository closeLogRepository)
        : this(closeLogRepository, closeLogRepository)
    {
    }

    public MonthlyCloseService(
        ICloseLogRepository localCloseLogRepository,
        ICloseLogRepository cloudCloseLogRepository)
    {
        _localCloseLogRepository = localCloseLogRepository;
        _cloudCloseLogRepository = cloudCloseLogRepository;
    }

    public event EventHandler? CloseLogChanged;

    public string LastError { get; private set; } = string.Empty;
    public string SyncStatus { get; private set; } = "Close log is saved locally.";

    public IReadOnlyList<CloseLogEntry> LoadCloseLog()
    {
        var entries = _localCloseLogRepository.LoadCloseLog()
            .OrderByDescending(entry => entry.ClosedAt)
            .ToArray();
        LastError = _localCloseLogRepository.LastError;
        return entries;
    }

    public CloseLogEntry? CloseMonth(FinanceDashboardSnapshot snapshot, string notes)
    {
        LastError = string.Empty;
        var openSignals = snapshot.CloseSignals
            .Where(signal => signal.Status is CheckStatus.Fail or CheckStatus.Warn)
            .ToArray();
        var trimmedNotes = notes.Trim();

        if (openSignals.Length > 0 && string.IsNullOrWhiteSpace(trimmedNotes))
        {
            LastError = "Add notes before closing a month with open signals.";
            return null;
        }

        var existingEntries = LoadCloseLog();

        if (!string.IsNullOrWhiteSpace(LastError))
        {
            return null;
        }

        if (existingEntries.Any(entry => entry.MonthPeriodId == snapshot.MonthPeriodId))
        {
            LastError = $"{snapshot.PeriodLabel} already has a close entry.";
            return null;
        }

        var decision = openSignals.Length == 0
            ? CloseDecision.Closed
            : CloseDecision.ClosedWithDocumentedIssues;
        var entry = new CloseLogEntry
        {
            MonthPeriodId = snapshot.MonthPeriodId,
            PeriodLabel = snapshot.PeriodLabel,
            ClosedAt = DateTimeOffset.Now,
            ClosedBy = "Local user",
            OpenCheckCount = openSignals.Length,
            Decision = decision,
            Notes = string.IsNullOrWhiteSpace(trimmedNotes)
                ? null
                : trimmedNotes
        };
        var entries = existingEntries
            .Prepend(entry)
            .OrderByDescending(item => item.ClosedAt)
            .ToArray();
        _localCloseLogRepository.SaveCloseLog(entries);

        if (!string.IsNullOrWhiteSpace(_localCloseLogRepository.LastError))
        {
            LastError = _localCloseLogRepository.LastError;
            return null;
        }

        SyncStatus = "Close log is saved locally.";
        CloseLogChanged?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    public bool PushCloseLogToCloud()
    {
        var entries = LoadCloseLog();
        _cloudCloseLogRepository.SaveCloseLog(entries);

        if (!string.IsNullOrWhiteSpace(_cloudCloseLogRepository.LastError))
        {
            SyncStatus = _cloudCloseLogRepository.LastError;
            return false;
        }

        SyncStatus = entries.Count == 1
            ? "1 close entry pushed to Firebase."
            : $"{entries.Count} close entries pushed to Firebase.";
        return true;
    }

    public bool PullCloseLogFromCloud()
    {
        var cloudEntries = _cloudCloseLogRepository.LoadCloseLog();

        if (!string.IsNullOrWhiteSpace(_cloudCloseLogRepository.LastError))
        {
            SyncStatus = _cloudCloseLogRepository.LastError;
            return false;
        }

        var mergedEntries = MergeEntries(LoadCloseLog(), cloudEntries);
        _localCloseLogRepository.SaveCloseLog(mergedEntries);

        if (!string.IsNullOrWhiteSpace(_localCloseLogRepository.LastError))
        {
            SyncStatus = _localCloseLogRepository.LastError;
            return false;
        }

        _cloudCloseLogRepository.SaveCloseLog(mergedEntries);

        if (!string.IsNullOrWhiteSpace(_cloudCloseLogRepository.LastError))
        {
            SyncStatus = _cloudCloseLogRepository.LastError;
            return false;
        }

        SyncStatus = cloudEntries.Count == 0
            ? "Firebase had no close log; local close log was kept and pushed."
            : $"{mergedEntries.Count} close entries synced from Firebase.";
        CloseLogChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static IReadOnlyList<CloseLogEntry> MergeEntries(
        IEnumerable<CloseLogEntry> localEntries,
        IEnumerable<CloseLogEntry> cloudEntries)
    {
        return localEntries
            .Concat(cloudEntries)
            .GroupBy(entry => entry.MonthPeriodId)
            .Select(group => group
                .OrderByDescending(entry => entry.ClosedAt)
                .First())
            .OrderByDescending(entry => entry.ClosedAt)
            .ToArray();
    }
}
