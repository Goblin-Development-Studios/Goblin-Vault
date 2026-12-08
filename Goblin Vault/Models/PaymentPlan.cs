namespace Goblin_Vault.Models;

public sealed record BillReserve(Guid? AccountId);
public sealed record BillSetAside(Guid Id, Guid Cycle, Guid? From, Guid? To, DateOnly Date, decimal Amount);

public sealed record PaymentPlan
{
    public Guid? AccountId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public decimal AmountChf { get; init; }
    public decimal SavedChf { get; init; }
    public BillReserve? Reserve { get; init; }
    public Guid FundingCycle { get; init; }
    public List<BillSetAside> SetAsides { get; init; } = [];
    public decimal SetAsideBetween(DateOnly start, DateOnly end) => SetAsides
        .Where(s => s.Cycle == FundingCycle && s.Date >= start && s.Date <= end).Sum(s => s.Amount);
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal Funded => SavedChf + SetAsides.Where(s => s.Cycle == FundingCycle).Sum(s => s.Amount);
    public DateOnly FirstDueDate { get; init; }
    public bool DueMonthOnly { get; init; }
    // Zero is a one-off bill; otherwise the interval is in calendar months.
    public int RepeatMonths { get; init; }
    public int PaidOccurrences { get; init; }
    public DateOnly? ArchivedFrom { get; init; }
    public RepeatPattern? Pattern { get; init; }
    public DateOnly? DueAt(int index) => Pattern is not null ? Pattern.At(FirstDueDate, index)
        : RepeatMonths > 0 ? new RepeatPattern(ExpenseFrequency.Monthly, RepeatMonths).At(FirstDueDate, index)
        : index == 0 ? FirstDueDate : null;
    public bool IsFinished => ArchivedFrom.HasValue || DueAt(PaidOccurrences) is null;
    public DateOnly NextDueDate => DueAt(PaidOccurrences) ?? FirstDueDate;
    public string RepeatLabel => Pattern?.Unit.ToString() ?? (RepeatMonths switch { 1 => "Monthly", 3 => "Quarterly", 12 => "Yearly", _ => "Once" });
}

public sealed record PaymentRecord
{
    public Guid? AccountId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid PlanId { get; init; }
    public string Name { get; init; } = "";
    public DateOnly DueDate { get; init; }
    public bool DueMonthOnly { get; init; }
    public DateOnly PaidDate { get; init; }
    public decimal AmountChf { get; init; }
    public decimal FromSavingsChf { get; init; }
    public decimal? FromSetAsides { get; init; }
    public BillReserve? Reserve { get; init; }
    public Guid FundingCycle { get; init; }
    public decimal Debit(Guid? account)
    {
        var reserved = Reserve is null ? 0 : FromSavingsChf;
        return (AccountId == account ? AmountChf - reserved : 0) + (Reserve?.AccountId == account && Reserve != null ? reserved : 0);
    }
}

public sealed record PaymentOccurrence(PaymentPlan Plan, DateOnly DueDate)
{
    public decimal AmountChf => Plan.AmountChf;
}

public sealed class PaymentBook
{
    public List<PaymentPlan> Plans { get; init; } = [];
    public List<PaymentRecord> History { get; init; } = [];

    // A posted expense can subsequently be moved to another account. Its payment
    // record supplies the original account while the expense is still syncing.
    public IEnumerable<PaymentRecord> Posted(IEnumerable<Transaction> expenses)
    {
        var accounts = expenses.Where(t => t.IsPlannedPayment && t.ReviewStatus == ReviewStatus.Approved).ToDictionary(t => t.Id, t => t.AccountId);
        return History.Select(h => (h.Reserve == null || h.FromSavingsChf < h.AmountChf) && accounts.TryGetValue(h.Id, out var account)
            ? h with { AccountId = account } : h);
    }

    public PaymentBook ForPeriodMoney(FinanceProfile profile, IEnumerable<Transaction> expenses) => new() {
        Plans = Plans.Where(p => FundBalances.IsSpending(profile, p.AccountId)).ToList(),
        History = Posted(expenses).Where(p => FundBalances.UsesPeriodMoney(profile, p.AccountId)).ToList()
    };
}
