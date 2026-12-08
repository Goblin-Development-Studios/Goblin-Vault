namespace Goblin_Vault.Models;

public sealed class CheckResult
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public CheckDefinition Definition { get; init; } = new();
    public Guid? MonthPeriodId { get; init; }
    public CheckStatus Status { get; init; }
    public decimal? Count { get; init; }
    public string? WhereToFix { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; } = DateTimeOffset.Now;
    public string? Notes { get; init; }

    public string StatusLabel => Status.ToString().ToUpperInvariant();
    public string CountDisplay => Count.HasValue ? Count.Value.ToString("0.##") : "-";
    public bool IsFailing => Status == CheckStatus.Fail;
}
