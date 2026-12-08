namespace Goblin_Vault.Models;

public sealed class MonthPeriod
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public int Year { get; init; }
    public int Month { get; init; }
    public PeriodStatus Status { get; init; }
    public bool IsPaused { get; init; }
    public string? SourceLabel { get; init; }
    public DateOnly? CloseDueDate { get; init; }
    public DateTimeOffset? ClosedAt { get; init; }
    public string? CloseNotes { get; init; }

    public string PeriodLabel => $"{Year:D4}-{Month:D2}";
}
