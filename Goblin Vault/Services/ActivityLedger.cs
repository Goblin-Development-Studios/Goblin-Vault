using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public enum MovementKind { Expense, Recurring, FixedCost, Subscription, Bill, Received, Salary, Transfer, Reserve, Goal, Investment }

// One event per real operation, including transfers and bills paid from two accounts.
// A null account on a leg denotes Main. Filters use Guid.Empty for Main and null for all.
public readonly record struct CashLeg(Guid? Account, decimal Amount);
public sealed record MoneyMovement(DateOnly Date, MovementKind Kind, string Name, decimal Amount, params CashLeg[] Legs)
{
    public Transaction? Purchase { get; init; }
    public IncomingPayment? Receipt { get; init; }
    public FixedCostStatus? Invoice { get; init; }
    public string Note { get; init; } = "";
    public bool MonthOnly { get; init; }
    internal string? SourceKey { get; init; }
    public decimal ChangeFor(Guid? selection) =>
        Legs.Where(l => selection == null || (l.Account ?? Guid.Empty) == selection).Sum(l => l.Amount);
}

public static class ActivityLedger
{
    public static IEnumerable<MoneyMovement> Events(FinanceProfile profile, IEnumerable<Transaction> transactions,
        PaymentBook book, IEnumerable<SavingsGoalMovement> goals, DateOnly start, DateOnly through)
    {
        bool InRange(DateOnly date) => date >= start && date <= through;
        var accounts = profile.FundAccounts.ToDictionary(f => f.Id);
        Guid? Resolve(Guid? id) => id is Guid key && accounts.ContainsKey(key) ? key : null;
        string Name(Guid? id) => id is Guid key && accounts.TryGetValue(key, out var a) ? a.Name
            : profile.MainAccount?.Name ?? L.T("Main bank account");

        foreach (var r in profile.IncomeReceipts.Where(r => InRange(r.ReceivedOn)))
            yield return new(r.ReceivedOn, MovementKind.Salary, r.Name, r.Amount, new CashLeg(null, r.Amount)) { SourceKey = r.Id };
        foreach (var p in profile.IncomingPayments.Where(p => InRange(p.Date)))
            yield return new(p.Date, MovementKind.Received, string.IsNullOrWhiteSpace(p.Note) ? L.T(p.Reason) : p.Note,
                p.Amount, new CashLeg(p.AccountId, p.Amount)) { Receipt = p, Note = L.T(p.Reason) };

        var bills = book.History.Select(h => h.Id).ToHashSet();
        foreach (var t in transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && !bills.Contains(t.Id)))
        {
            var date = t.DateIsMonthOnly ? PaydayPlanning.OnDay(t.Date, 31) : t.Date;
            if (!InRange(date)) continue;
            var kind = t.IsPlannedPayment ? MovementKind.Bill
                : t.OriginalSourceRef?.StartsWith("recurring-expense/", StringComparison.Ordinal) == true ? MovementKind.Recurring : MovementKind.Expense;
            yield return new(date, kind, t.CounterpartyDisplay, t.AmountChf, new CashLeg(Resolve(t.AccountId), -t.AmountChf))
                { Purchase = t, Note = t.Description, MonthOnly = t.DateIsMonthOnly };
        }
        foreach (var payment in book.Posted(transactions).Where(b => InRange(b.PaidDate)))
        {
            var bill = payment with { AccountId = Resolve(payment.AccountId) };
            var payers = bill.Reserve == null ? [bill.AccountId] : new[] { bill.AccountId, bill.Reserve.AccountId };
            var legs = payers.Distinct().Select(id => new CashLeg(id, -bill.Debit(id))).Where(l => l.Amount != 0).ToArray();
            yield return new(bill.PaidDate, MovementKind.Bill, bill.Name, bill.AmountChf, legs)
                { SourceKey = bill.Id.ToString("N"), Note = bill.DueMonthOnly ? L.F($"Due in {L.Month(bill.DueDate)}") : L.F($"Due {L.Date(bill.DueDate)}") };
        }
        foreach (var (date, cost, status) in MonthlyFixedCosts.PostedInvoices(profile, start, through))
        {
            if (cost.Amount == 0) continue;
            var label = L.F($"Invoice for {L.Month(cost.InvoiceMonth(status.Month))}");
            yield return new(date, cost.IsSubscription ? MovementKind.Subscription : MovementKind.FixedCost, cost.Name, cost.Amount, new CashLeg(status.AccountId, -cost.Amount))
                { Invoice = status, Note = cost.Note.Length == 0 ? label : label + " · " + cost.Note, MonthOnly = status.PaidOn == null };
        }
        foreach (var plan in book.Plans)
        foreach (var move in plan.SetAsides.Where(m => InRange(m.Date)))
            yield return new(move.Date, MovementKind.Reserve, plan.Name, move.Amount,
                new CashLeg(move.From, -move.Amount), new CashLeg(move.To, move.Amount)) { SourceKey = move.Id.ToString("N") };

        foreach (var g in goals.Where(g => !g.TransactionId.HasValue && InRange(g.Date)))
        {
            var legs = g.ReservedInAccount || g.FromAccount == g.ToAccount
                ? new[] { new CashLeg(g.FromAccount, g.BankChange(g.FromAccount)) }
                : [new CashLeg(g.FromAccount, g.BankChange(g.FromAccount)), new CashLeg(g.ToAccount, g.BankChange(g.ToAccount))];
            yield return new(g.Date, MovementKind.Goal, g.GoalName, Math.Abs(g.AmountChf), legs) { SourceKey = g.Id.ToString("N"), Note = g.Notes ?? "" };
        }
        foreach (var transfer in profile.FundTransfers)
        {
            var first = start == DateOnly.MinValue ? 0 : transfer.CountThrough(start.AddDays(-1));
            var count = transfer.CountThrough(through);
            for (var i = first; i < count; i++)
            {
                var date = transfer.Pattern?.At(transfer.First, i) ?? transfer.First.AddMonths(i);
                yield return new(date, MovementKind.Transfer, Name(transfer.From) + " → " + Name(transfer.To), transfer.Amount,
                    new CashLeg(transfer.From, -transfer.Amount), new CashLeg(transfer.To, transfer.Amount)) { SourceKey = $"{transfer.Id:N}/{i}" };
            }
        }
        foreach (var fund in accounts.Values.Where(a => a.Investment))
        foreach (var trade in FundBalances.TradeCash(profile, fund.Id))
            if (trade.Date is DateOnly date && InRange(date) && trade.Amount != 0)
                yield return new(date, MovementKind.Investment, trade.Name, Math.Abs(trade.Amount), new CashLeg(fund.Id, trade.Amount));
    }

    // Index the attributes once. Product, group, category and budget must match
    // the same line of a mixed receipt. The result still represents the bank debit.
    public static ActivityRow[] Index(FinanceProfile profile, IEnumerable<MoneyMovement> events)
    {
        var ledger = new ExpensePeriodLedger(profile);
        var budgets = profile.Budgets.ToLookup(b => (b.Month, b.AccountId));
        var names = profile.FundAccounts.ToDictionary(a => a.Id, a => a.Name);
        names[Guid.Empty] = profile.MainAccount?.Name ?? L.T("Main bank account");
        ActivityRow Describe(MoneyMovement entry)
        {
            var tags = new List<PurchaseTag>();
            if (entry.Purchase is { IsPlannedPayment: false } t)
            {
                var options = budgets[(ledger.MonthFor(t), t.AccountId)];
                foreach (var group in ProductSpending.Groups(t))
                {
                    var category = PeriodBudgets.CategoryFor(profile, group);
                    var budget = category is Guid id ? options.FirstOrDefault(b => b.Categories.Contains(id))?.Name : null;
                    if (group.Items.Count == 0) tags.Add(new(group.CategoryName, budget, null, null));
                    foreach (var item in group.Items)
                        tags.Add(new(group.CategoryName, budget, item.ProductName, ProductGroups.For(item)));
                }
            }
            var accounts = string.Join(entry.Kind == MovementKind.Bill ? " + " : " → ",
                entry.Legs.Select(l => names.GetValueOrDefault(l.Account ?? Guid.Empty, L.T("Unknown account"))));
            var text = string.Join(" ", entry.Name, entry.Note, accounts, entry.Purchase?.Merchant,
                string.Join(" ", tags.Select(t => $"{t.Category} {t.Budget} {t.Product} {t.Group}")));
            return new(entry, accounts, tags.ToArray(), text);
        }
        return events.Select(Describe).OrderByDescending(row => row.Entry.Date)
            .ThenByDescending(row => row.Entry.Purchase?.CreatedAt).ToArray();
    }

    public static (DateOnly Date, decimal Change)[] DailyChanges(IEnumerable<ActivityMatch> matches)
    {
        decimal sum = 0;
        return matches.GroupBy(m => m.Row.Entry.Date).OrderBy(g => g.Key)
            .Select(g => (g.Key, sum += g.Sum(m => m.Change))).ToArray();
    }
}

public sealed record PurchaseTag(string Category, string? Budget, string? Product, string? Group);
public sealed record ActivityRow(MoneyMovement Entry, string Accounts, PurchaseTag[] Tags, string SearchText);
public sealed record ActivityMatch(ActivityRow Row, decimal Change);

// A missing anchor follows today, including when a new deposit starts a period.
// Move by the actual boundary, since salary periods can span different numbers of days.
public sealed record ActivityRange(bool Calendar = false, DateOnly? Anchor = null)
{
    public SpendingPeriod Resolve(FinanceProfile profile, DateOnly today)
    {
        var date = Anchor is DateOnly chosen && chosen < today ? chosen : today;
        if (Calendar)
        {
            var month = SpendingPeriod.MonthOf(date);
            return new(month, month.AddMonths(1).AddDays(-1), month, true, false);
        }
        // Going forward to a late salary period must reach today even if its
        // estimated payday has passed and the next deposit is still unconfirmed.
        var current = SpendingPeriod.For(profile, today);
        if (date >= current.Start) return current;
        var period = SpendingPeriod.For(profile, date);
        if (period.AwaitingFirstSalary && profile.CycleOn(date).SalaryId is Guid id &&
            profile.IncomeReceipts.Where(r => r.ItemId == id).MinBy(r => r.ReceivedOn) is { } first &&
            first.ReceivedOn > date && first.ReceivedOn <= period.End)
            return period with { End = first.ReceivedOn.AddDays(-1) };
        return period;
    }

    public ActivityRange Move(SpendingPeriod period, DateOnly today, int direction)
    {
        var date = direction < 0 ? period.Start.AddDays(-1) : period.End.AddDays(1);
        return this with { Anchor = date >= today ? null : date };
    }
}

public sealed record ActivityFilter
{
    public string Search { get; init; } = "";
    public DateOnly? From { get; init; }
    public DateOnly? Until { get; init; }
    public Guid? Account { get; init; }
    public IReadOnlySet<MovementKind> Kinds { get; init; } = new HashSet<MovementKind>();
    public string? Shop { get; init; }
    public string? Category { get; init; }
    public string? Budget { get; init; }
    public string? Product { get; init; }
    public string? Group { get; init; }
    public decimal? Minimum { get; init; }
    public decimal? Maximum { get; init; }

    public IEnumerable<ActivityMatch> Apply(IEnumerable<ActivityRow> rows)
    {
        bool Fits(string? filter, string? actual) => filter == null || string.Equals(filter, actual, StringComparison.CurrentCultureIgnoreCase);
        var terms = Search.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var row in rows)
        {
            var entry = row.Entry;
            if (entry.Date < From || entry.Date > Until || Kinds.Count > 0 && !Kinds.Contains(entry.Kind)) continue;
            if (Account != null && !entry.Legs.Any(l => (l.Account ?? Guid.Empty) == Account)) continue;
            if (terms.Any(term => !row.SearchText.Contains(term, StringComparison.CurrentCultureIgnoreCase))) continue;
            if (!Fits(Shop, entry.Purchase?.Merchant)) continue;
            if ((Category != null || Product != null || Group != null || Budget != null)
                && !row.Tags.Any(t => Fits(Category, t.Category) && Fits(Budget, t.Budget) && Fits(Product, t.Product) && Fits(Group, t.Group))) continue;
            var change = entry.ChangeFor(Account);
            var amount = change == 0 ? entry.Amount : Math.Abs(change);
            if (amount < Minimum || amount > Maximum) continue;
            yield return new(row, change);
        }
    }
}
