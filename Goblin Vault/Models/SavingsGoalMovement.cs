namespace Goblin_Vault.Models;

public sealed record SavingsGoalMovement
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SavingsGoalId { get; init; }
    public string GoalName { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public decimal AmountChf { get; init; }
    // Missing on pre-update records, whose cash left Main for an unspecified destination.
    public bool ReservedInAccount { get; init; }
    public Guid? FromAccount { get; init; }
    public Guid? ToAccount { get; init; }
    public decimal BankChange(Guid? account)
    {
        if (TransactionId.HasValue || ReservedInAccount) return 0;
        if (FromAccount == account) return -AmountChf;
        return ToAccount == account && (FromAccount.HasValue || ToAccount.HasValue) ? AmountChf : 0;
    }
    public Guid? TransactionId { get; init; }
    public string? Notes { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public string GoalDisplay => string.IsNullOrWhiteSpace(GoalName)
        ? SavingsGoalId.ToString("N")[..8]
        : GoalName;

    public string DateDisplay => Date.ToString("yyyy-MM-dd");
    public string DirectionDisplay => AmountChf >= 0m ? "Deposit" : "Withdrawal";
    public string SourceDisplay => TransactionId.HasValue ? "Linked transaction" : "Manual entry";
    public string AmountDisplay => AmountChf >= 0m
        ? $"+CHF {AmountChf:N2}"
        : $"-CHF {Math.Abs(AmountChf):N2}";
    public string NotesDisplay => string.IsNullOrWhiteSpace(Notes)
        ? "No notes"
        : Notes;
}
