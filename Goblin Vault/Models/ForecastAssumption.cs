namespace Goblin_Vault.Models;

public sealed class ForecastAssumption
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Driver { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public DateOnly? AppliesFrom { get; init; }
    public DateOnly? AppliesTo { get; init; }
    public string? SourceNotes { get; init; }
    public bool IsActive { get; init; } = true;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public string ValueDisplay => string.IsNullOrWhiteSpace(Unit)
        ? Value
        : $"{Value} {Unit}";

    public string PeriodDisplay
    {
        get
        {
            if (AppliesFrom is null && AppliesTo is null)
            {
                return "Always active";
            }

            var from = AppliesFrom?.ToString("yyyy-MM-dd") ?? "Start";
            var to = AppliesTo?.ToString("yyyy-MM-dd") ?? "Open ended";
            return $"{from} to {to}";
        }
    }

    public string StatusDisplay => IsActive ? "Active" : "Paused";
    public string NotesDisplay => string.IsNullOrWhiteSpace(SourceNotes)
        ? "No notes"
        : SourceNotes;
}
