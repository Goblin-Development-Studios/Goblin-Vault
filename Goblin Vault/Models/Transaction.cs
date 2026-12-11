namespace Goblin_Vault.Models;

public sealed class Transaction
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateOnly Date { get; init; }
    public bool DateIsMonthOnly { get; init; }
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<ExpenseItem> Items { get; init; } = Array.Empty<ExpenseItem>();
    public string Merchant { get; init; } = string.Empty;
    public decimal RoundingChf { get; init; }
    public OrderFees Fees { get; init; }
    public decimal AmountChf { get; init; }
    public Category? Category { get; init; }
    public Guid? AccountId { get; init; }
    public PaymentType PaymentType { get; init; } = PaymentType.Unknown;
    public SourceType SourceType { get; init; } = SourceType.Manual;
    public ReviewStatus ReviewStatus { get; init; } = ReviewStatus.Pending;
    public decimal? Confidence { get; init; }
    public Guid? ReceiptId { get; init; }
    public bool IsPlannedPayment { get; init; }
    public Guid? ImportBatchId { get; init; }
    public Guid? MonthPeriodId { get; init; }
    public string? OriginalSourceRef { get; init; }
    public string? OriginalRowHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public string AmountDisplay => Services.L.Money(AmountChf);
    public string CategoryName => Category?.DisplayName ?? Services.L.T("Uncategorized");
    public string CounterpartyDisplay => string.IsNullOrWhiteSpace(Merchant)
        ? Description
        : Merchant;
    public string GoalFundingDisplay => $"{DateDisplay} | {AmountDisplay} | {CounterpartyDisplay}";
    public string DateDisplay => DateIsMonthOnly ? Services.L.Month(Date) : Services.L.Date(Date);
    public string StatusLabel => ReviewStatus.ToString();
    public bool CanApprove => ReviewStatus is ReviewStatus.Pending or ReviewStatus.NeedsReview;
}
