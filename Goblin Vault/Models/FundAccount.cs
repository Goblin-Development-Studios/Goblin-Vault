namespace Goblin_Vault.Models;

public sealed record AccountAppearance(string Color, string Icon);
public sealed record SharedAccountStyle(Guid Id, AccountAppearance Appearance);

public sealed record CapitalCategory(Guid Id, string Name)
{
    public static readonly CapitalCategory Everyday = new(new("3ffa5dd3-40ef-4531-bc5b-20fe03601f11"), "Everyday");
    public static readonly CapitalCategory Savings = new(new("3ffa5dd3-40ef-4531-bc5b-20fe03601f12"), "Savings");
    public static readonly CapitalCategory Investments = new(new("3ffa5dd3-40ef-4531-bc5b-20fe03601f13"), "Investments");
    public static IReadOnlyList<CapitalCategory> BuiltIn { get; } = Array.AsReadOnly(new[] { Everyday, Savings, Investments });

    public static CapitalCategory Resolve(FinanceProfile profile, Guid? id, CapitalCategory fallback) =>
        BuiltIn.Concat(profile.AccountCategories).FirstOrDefault(c => c.Id == id) ?? fallback;
}

public sealed record ForeignStatement(string Currency, decimal Amount, decimal LedgerRate, DateOnly RateDate)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal Converted => decimal.Round(Amount * LedgerRate, 2, MidpointRounding.AwayFromZero);
}

public sealed record MainBankAccount(string Name, decimal OpeningBalance, DateOnly OpeningDate)
{
    public bool IsClosingBalance { get; init; }
    public ForeignStatement? StatementCurrency { get; init; }
    public AccountAppearance? Appearance { get; init; }
    public Guid? CategoryId { get; init; }
}

public sealed record FundAccount(Guid Id, string Name, decimal OpeningBalance, bool Investment)
{
    public DateOnly? ClosingDate { get; init; }
    public bool Spending { get; init; }
    public ForeignStatement? StatementCurrency { get; init; }
    public AccountAppearance? Appearance { get; init; }
    public Guid? CategoryId { get; init; }
}

// A null endpoint means the everyday spending account. Schedules are counted
// from their original day, so a January 31 schedule returns to March 31.
public sealed record FundTransfer(Guid Id, Guid? From, Guid? To, decimal Amount, DateOnly First, bool Monthly, DateOnly? Until)
{
    public RepeatPattern? Pattern { get; init; }
    public DateOnly? ArchivedOn { get; init; }
    public bool InArchive(DateOnly today) => ArchivedOn.HasValue || Until < today || (!Monthly && Pattern is null && First <= today);

    public int CountThrough(DateOnly date)
    {
        if (ArchivedOn is DateOnly archived && archived < date) date = archived;
        if (Until is DateOnly end && end < date) date = end;
        if (date < First) return 0;
        if (Pattern is not null) return Pattern.CountThrough(First, date);
        if (!Monthly) return 1;
        var months = (date.Year - First.Year) * 12 + date.Month - First.Month;
        return months + (First.AddMonths(months) <= date ? 1 : 0);
    }
    public decimal InMonth(DateOnly date)
    {
        var first = new DateOnly(date.Year, date.Month, 1);
        var last = new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));
        return Amount * (CountThrough(last) - (first == DateOnly.MinValue ? 0 : CountThrough(first.AddDays(-1))));
    }
}

public static class FundBalances
{
    public static bool IsSpending(FinanceProfile p, Guid? id) =>
        id is null || p.FundAccounts.Any(a => a.Id == id && a.Spending && !a.Investment);

    // Older expenses whose original account is missing already post to Main on the bank statement.
    public static bool UsesPeriodMoney(FinanceProfile profile, Guid? id) =>
        id is null || !profile.FundAccounts.Any(a => a.Id == id && (!a.Spending || a.Investment));

    public static int SpendingDirection(FinanceProfile p, FundTransfer t) =>
        (IsSpending(p, t.From) ? 1 : 0) - (IsSpending(p, t.To) ? 1 : 0);

    public static decimal Balance(FinanceProfile p, FundAccount account, DateOnly through, IEnumerable<Transaction>? expenses = null, PaymentBook? bills = null, IEnumerable<SavingsGoalMovement>? goals = null)
    {
        var closing = account.ClosingDate;
        if (through < closing) return 0;
        bool Posted(DateOnly date) => date <= through && (closing == null || date > closing);
        var paidIds = bills?.History.Select(h => h.Id).ToHashSet();
        var spent = (expenses ?? []).Where(t => t.AccountId == account.Id && t.ReviewStatus == ReviewStatus.Approved && paidIds?.Contains(t.Id) != true &&
            Posted(t.DateIsMonthOnly ? new DateOnly(t.Date.Year, t.Date.Month, DateTime.DaysInMonth(t.Date.Year, t.Date.Month)) : t.Date)).Sum(t => t.AmountChf);
        spent += bills?.Posted(expenses ?? []).Where(h => Posted(h.PaidDate)).Sum(h => h.Debit(account.Id)) ?? 0;
        spent += Services.MonthlyFixedCosts.Posted(p, account.Id, closing ?? DateOnly.MinValue, through).Where(f => Posted(f.Date)).Sum(f => f.Amount);
        var received = p.IncomingPayments.Where(r => r.AccountId == account.Id && Posted(r.Date)).Sum(r => r.Amount);
        var transfers = p.FundTransfers.Where(t => t.To == account.Id || t.From == account.Id)
            .Sum(t => (t.To == account.Id ? t.Amount : -t.Amount) * (t.CountThrough(through) - (closing is DateOnly d ? t.CountThrough(d) : 0)));
        var setAsides = bills?.Plans.SelectMany(b => b.SetAsides).Where(s => Posted(s.Date))
            .Sum(s => s.To == account.Id ? s.Amount : s.From == account.Id ? -s.Amount : 0) ?? 0;
        return account.OpeningBalance + received - spent + transfers + setAsides
            + (goals?.Where(g => Posted(g.Date)).Sum(g => g.BankChange(account.Id)) ?? 0);
    }

    internal static IEnumerable<(DateOnly? Date, string Name, decimal Amount)> TradeCash(FinanceProfile profile, Guid account)
    {
        var sales = profile.HoldingSales.Where(s => s.AccountId == account).ToArray();
        var costs = profile.Holdings.Where(h => h.AccountId == account).Select(h => (h.Id, h.PurchasedOn, h.Name, h.Cost))
            .Concat(sales.Select(s => (s.HoldingId, s.PurchasedOn, s.Name, s.ReleasedCost)));
        foreach (var purchase in costs.GroupBy(c => (c.Item1, c.PurchasedOn)))
            yield return (purchase.Key.PurchasedOn, purchase.First().Name, -purchase.Sum(c => c.Item4));
        foreach (var sale in sales) yield return (sale.Date, sale.Name, sale.Gross - sale.Fees);
    }

    public static (decimal Cash, decimal Holdings) Breakdown(FinanceProfile profile, FundAccount account,
        DateOnly through, IEnumerable<Transaction> expenses, PaymentBook? bills = null, IEnumerable<SavingsGoalMovement>? goals = null)
    {
        var positions = profile.Holdings.Where(h => h.AccountId == account.Id).ToList();
        var trades = account.Investment ? TradeCash(profile, account.Id).Where(p => p.Date == null || p.Date <= through).Sum(p => p.Amount) : 0;
        var cash = Balance(profile, account, through, expenses, bills, goals) + trades;
        return (cash, positions.Sum(h => decimal.Round(h.Units * h.UnitValue, 2)));
    }

    public static decimal Value(FinanceProfile profile, FundAccount account, DateOnly through, IEnumerable<Transaction> expenses, PaymentBook? bills = null, IEnumerable<SavingsGoalMovement>? goals = null)
    {
        var (cash, holdings) = Breakdown(profile, account, through, expenses, bills, goals);
        return cash + holdings;
    }

    public static decimal FromSpending(FinanceProfile p, DateOnly month) => p.FundTransfers.Sum(t =>
        SpendingDirection(p, t) * t.InMonth(month));
}
