namespace Goblin_Vault.Models;

public sealed class CategorySpendSummary
{
    public string CategoryName { get; init; } = string.Empty;
    public decimal AmountChf { get; init; }
    public int TransactionCount { get; init; }
    public decimal ShareOfSpend { get; init; }

    public string AmountDisplay => $"CHF {AmountChf:N2}";
    public string ShareDisplay => $"{ShareOfSpend:P0}";
    public string Detail => TransactionCount == 1
        ? "1 approved transaction"
        : $"{TransactionCount} approved transactions";
}
