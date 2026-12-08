namespace Goblin_Vault.Models;

public sealed class CloseLogEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid MonthPeriodId { get; init; }
    public string PeriodLabel { get; init; } = string.Empty;
    public DateTimeOffset ClosedAt { get; init; } = DateTimeOffset.Now;
    public string ClosedBy { get; init; } = "User";
    public int OpenCheckCount { get; init; }
    public CloseDecision Decision { get; init; }
    public string? Notes { get; init; }

    public string ClosedAtDisplay => ClosedAt.ToString("yyyy-MM-dd HH:mm");
    public string DecisionDisplay => Decision switch
    {
        CloseDecision.Closed => "Closed",
        CloseDecision.ClosedWithDocumentedIssues => "Closed with notes",
        CloseDecision.Reopened => "Reopened",
        _ => Decision.ToString()
    };
    public string OpenCheckDisplay => OpenCheckCount == 1
        ? "1 open signal"
        : $"{OpenCheckCount} open signals";
    public string NotesDisplay => string.IsNullOrWhiteSpace(Notes)
        ? "No notes"
        : Notes;
}
