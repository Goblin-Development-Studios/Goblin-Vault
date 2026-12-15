using Goblin_Vault.Models;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Services;

public sealed record YearReportRow(string Label, decimal?[] Values, bool IsTotal = false, bool IsSection = false, bool IsBuiltIn = false)
{
    public decimal Total => Values.Sum(v => v ?? 0);
    public string DisplayLabel => IsTotal || IsSection || IsBuiltIn ? L.T(Label) : Label;
    public bool IsMonthlyPayment { get; init; }
    public Guid? FixedCostId { get; init; }
    public bool IsSubscription { get; init; }
    public Guid? RepeatId { get; init; }
    public bool IsEstimate { get; init; }
    public Guid? IncomeId { get; init; }
    public DateOnly?[]? SourceMonths { get; init; }
    public DateOnly?[]? InvoiceMonths { get; init; }
    public IncomeReceipt?[]? Deposits { get; init; }
    public bool[]? IncomeAdjusted { get; init; }
    public bool[]? FixedCostAdjusted { get; init; }
    public bool?[]? Paid { get; init; }
    public bool IsSavingAllocation { get; init; }
}

public sealed record WorksheetMonth(decimal Income, decimal Everyday, decimal Commitments)
{
    public decimal OpeningBalance { get; init; }
    public decimal Recurring { get; init; }
    public decimal TotalAllocated => Everyday + Recurring + Commitments;
    public decimal Remaining => OpeningBalance + Income - TotalAllocated;

    public decimal PendingIncome { get; init; }
    public decimal ConfirmedRemaining => Remaining - PendingIncome;

    public static decimal? ComparisonRate(decimal current, decimal previous) =>
        previous > 0 ? (current - previous) / previous : null;
}

public static class YearReport
{
    public static IReadOnlyDictionary<DateOnly, WorksheetMonth> MonthEnds(FinanceProfileStore store, PaymentBook book,
        IEnumerable<Transaction> transactions, int year, IEnumerable<SavingsGoalMovement>? movements = null,
        IReadOnlyCollection<RecurringExpense>? purchases = null)
    {
        var january = new DateOnly(year, 1, 1);
        var start = january.AddMonths(-1);
        var end = january.AddYears(1);
        var ledger = new ExpensePeriodLedger(store.Profile);
        var byMonth = transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && FundBalances.UsesPeriodMoney(store.Profile, t.AccountId)).ToLookup(ledger.MonthFor);
        var repeats = ledger.Repeats(purchases ?? [], transactions, start, end.AddMonths(-1), DateOnly.FromDateTime(DateTime.Today))
            .Where(p => FundBalances.UsesPeriodMoney(store.Profile, p.Account)).ToLookup(p => p.Period);
        var income = ledger.Income(start, end.AddMonths(-1)).ToLookup(i => i.Period);
        var moneyIn = store.Profile.IncomingPayments.Where(p => FundBalances.IsSpending(store.Profile, p.AccountId)).ToLookup(p => ledger.MonthForDate(p.Date));
        var costs = ledger.FixedCosts(start, end.AddMonths(-1)).Where(i => FundBalances.IsSpending(store.Profile, i.Entry.AccountId)).ToLookup(i => i.Period);
        var payments = ledger.Bills(book.ForPeriodMoney(store.Profile, transactions), start, end.AddMonths(-1)).ToLookup(b => b.SpendingPeriod);
        var paidIds = book.History.Select(h => h.Id).ToHashSet();
        var transfersByPeriod = ledger.Transfers(start, end.AddMonths(-1));
        var setAsides = book.Plans.SelectMany(p => p.SetAsides).Where(s => FundBalances.IsSpending(store.Profile, s.From)).ToLookup(s => ledger.MonthForDate(s.Date), s => s.Amount);
        var goals = GoalSetAsides(store, ledger, movements);
        var results = new Dictionary<DateOnly, WorksheetMonth>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var current = SpendingPeriod.For(store.Profile, today).ReportMonth;
        decimal Opening(DateOnly month)
        {
            if (month > current) return 0;
            // The 15th belongs to its named month on both sides of the 16th cutoff.
            var anchor = month == current ? today : month.AddDays(14);
            var period = SpendingPeriod.For(store.Profile, anchor);
            var through = period.End < today ? period.End : today;
            if (period.ReportMonth != month || !store.Profile.CycleOn(through).IncludeMainBalance) return 0;
            return MonthlySpendingMoney.MainOpening(store.Profile, transactions, book, movements ?? [], period.Start, through, true);
        }
        for (var month = start; month < end; month = month.AddMonths(1))
        {
            var opening = Opening(month);
            var entries = byMonth[month];
            var amounts = store.ForMonth(month);
            var bills = payments[month].Sum(b => b.Unfunded) + entries.Where(t => t.IsPlannedPayment && !paidIds.Contains(t.Id)).Sum(t => t.AmountChf);
            var transfers = transfersByPeriod[month].Sum();
            var saving = Math.Max(amounts.GoalSaving, goals[month].Sum());
            var commitments = costs[month].Sum(i => i.Entry.Amount) + bills + saving + transfers + setAsides[month].Sum();
            if (opening != 0 || bills != 0 || transfers != 0 || setAsides[month].Any() || saving != 0 || entries.Any()
                || income[month].Any() || moneyIn[month].Any() || costs[month].Any()
                || payments[month].Any() || repeats[month].Any())
                results[month] = new(income[month].Sum(i => i.Deposit?.Amount ?? i.Entry.Amount) + moneyIn[month].Sum(p => p.Amount),
                    entries.Where(t => !t.IsPlannedPayment).Sum(t => t.AmountChf) - repeats[month].Where(p => p.ExpenseId != null).Sum(p => p.Amount), commitments) {
                        OpeningBalance = opening, Recurring = repeats[month].Sum(p => p.Amount),
                        PendingIncome = income[month].Where(i => i.Deposit == null).Sum(i => i.Entry.Amount) };
        }
        return results;
    }

    private static ILookup<DateOnly, decimal> GoalSetAsides(FinanceProfileStore store, ExpensePeriodLedger ledger,
        IEnumerable<SavingsGoalMovement>? movements) => (movements ?? []).Where(m => m.TransactionId == null &&
        FundBalances.IsSpending(store.Profile, m.FromAccount)).ToLookup(m => ledger.MonthForDate(m.Date), m => m.AmountChf);

    public static IReadOnlyList<YearReportRow> Build(FinanceProfileStore store, PaymentBook book, IEnumerable<Transaction> transactions, int year,
        IEnumerable<SavingsGoalMovement>? movements = null, IReadOnlyCollection<RecurringExpense>? purchases = null)
    {
        var months = Enumerable.Range(1, 12).Select(m => new DateOnly(year, m, 1)).ToArray();
        var ledger = new ExpensePeriodLedger(store.Profile);
        var logged = transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && ledger.MonthFor(t).Year == year).ToLookup(ledger.MonthFor);
        var reservePayments = book.History.Where(h => h.Reserve != null).ToDictionary(h => h.Id, h => h.FromSavingsChf);
        var bookedReserves = logged.SelectMany(m => m.Where(t => t.IsPlannedPayment && FundBalances.UsesPeriodMoney(store.Profile, t.AccountId))
            .Select(t => (m.Key, Amount: reservePayments.GetValueOrDefault(t.Id)))).ToLookup(p => p.Key, p => p.Amount);
        var incomes = ledger.Income(months[0], months[^1]).ToArray();
        var costs = ledger.FixedCosts(months[0], months[^1]).ToArray();
        var repeats = ledger.Repeats(purchases ?? [], transactions, months[0], months[^1], DateOnly.FromDateTime(DateTime.Today)).ToArray();
        var repeatedIds = repeats.Where(p => p.ExpenseId.HasValue).Select(p => p.ExpenseId!.Value).ToHashSet();
        var bills = ledger.Bills(book, months[0], months[^1]).ToLookup(b => b.DuePeriod);
        var transfers = ledger.Transfers(months[0], months[^1]);
        var setAsides = book.Plans.SelectMany(p => p.SetAsides).Where(s => FundBalances.IsSpending(store.Profile, s.From)).ToLookup(s => ledger.MonthForDate(s.Date), s => s.Amount);
        var rows = new List<YearReportRow>();
        void Section(string label) => rows.Add(new(label, new decimal?[12], IsSection: true));
        void Add(string label, Func<DateOnly, decimal?> value, bool total = false, bool builtIn = false) => rows.Add(new(label, months.Select(value).ToArray(), total, IsBuiltIn: builtIn));
        static IEnumerable<Dictionary<DateOnly,T>> Lines<T>(IEnumerable<T> entries, Func<T,DateOnly> period)
        {
            var groups = entries.GroupBy(period).Select(g => g.ToArray()).ToArray();
            for (var i = 0; i < groups.Max(g => g.Length); i++)
                yield return groups.Where(g => g.Length > i).Select(g => g[i]).ToDictionary(period);
        }
        Section("INCOME · defaults + monthly adjustments");
        foreach (var item in incomes.GroupBy(i => i.Entry.ItemId))
        {
            foreach (var entries in Lines(item, i => i.Period))
            {
                Add(item.Last().Entry.Name, m => entries.TryGetValue(m, out var i) ? i.Deposit?.Amount ?? i.Entry.Amount : null);
                rows[^1] = rows[^1] with { IncomeId = item.Key,
                    SourceMonths = months.Select(m => entries.TryGetValue(m, out var i) ? (DateOnly?)i.Payroll : null).ToArray(),
                    Deposits = months.Select(m => entries.GetValueOrDefault(m).Deposit).ToArray(),
                    IncomeAdjusted = months.Select(m => entries.TryGetValue(m, out var i) && i.Entry.IsAdjusted).ToArray() };
            }
        }
        var moneyIn = store.Profile.IncomingPayments.Where(p => FundBalances.IsSpending(store.Profile, p.AccountId)).ToLookup(p => ledger.MonthForDate(p.Date));
        foreach (var earnings in new[] { true, false })
        {
            var totals = moneyIn.Where(group => group.Any(p => p.IsEarnings == earnings))
                .ToDictionary(group => group.Key, group => group.Where(p => p.IsEarnings == earnings).Sum(p => p.Amount));
            if (months.Any(totals.ContainsKey))
                Add(earnings ? "Earnings" : "Money received", m => totals.TryGetValue(m, out var value) ? value : null, builtIn: true);
        }
        decimal Income(DateOnly m) => incomes.Where(i => i.Period == m).Sum(i => i.Deposit?.Amount ?? i.Entry.Amount) + moneyIn[m].Sum(p => p.Amount);
        Add("Total income", m => Income(m), true);
        foreach (var subscriptions in new[] { false, true })
        {
            Section(subscriptions ? "Subscriptions" : "FIXED COSTS · monthly payment checklist");
            var group = costs.Where(i => i.Entry.IsSubscription == subscriptions).ToArray();
            foreach (var item in group.GroupBy(i => i.Entry.ItemId))
            foreach (var entries in Lines(item, i => i.Period))
            {
                Add(item.Last().Entry.Name, m => entries.TryGetValue(m, out var i) ? i.Entry.Amount : null);
                rows[^1] = rows[^1] with { FixedCostId = item.Key, IsSubscription = subscriptions,
                    SourceMonths = months.Select(m => entries.TryGetValue(m, out var i) ? (DateOnly?)i.SourceMonth : null).ToArray(),
                    InvoiceMonths = months.Select(m => entries.TryGetValue(m, out var i) ? (DateOnly?)i.Entry.InvoiceMonth(i.SourceMonth) : null).ToArray(),
                    FixedCostAdjusted = months.Select(m => entries.TryGetValue(m, out var i) && i.Entry.IsAdjusted).ToArray(),
                    Paid = months.Select(m => entries.TryGetValue(m, out var i) ? (bool?)i.Paid : null).ToArray() };
            }
            Add(subscriptions ? "Total subscriptions" : "Total fixed costs", m => group.Where(i => i.Period == m).Sum(i => i.Entry.Amount), true);
            Add(subscriptions ? "Subscriptions still unpaid" : "Fixed costs still unpaid", m => group.Where(i => i.Period == m && !i.Paid).Sum(i => i.Entry.Amount), builtIn: true);
        }
        Section("Recurring expenses");
        foreach (var group in repeats.GroupBy(r => (r.Id, Planned: r.ExpenseId == null)).OrderBy(r => r.Key.Planned))
        {
            var byPeriod = group.ToLookup(r => r.Period);
            Add(group.First().Name, m => byPeriod[m].Any() ? byPeriod[m].Sum(r => r.Amount) : null);
            rows[^1] = rows[^1] with { RepeatId = group.Key.Id, IsEstimate = group.Key.Planned };
        }
        Add("Recurring expenses logged", m => repeats.Where(r => r.Period == m && r.ExpenseId != null).Sum(r => r.Amount), true);
        Add("Planned recurring expenses", m => repeats.Where(r => r.Period == m && r.ExpenseId == null).Sum(r => r.Amount), true);
        Add("Total recurring expenses", m => repeats.Where(r => r.Period == m).Sum(r => r.Amount), true);
        Section("BILLS · by due month, paid + upcoming");
        var billIds = book.Plans.Select(p => p.Id).Concat(book.History.Select(p => p.PlanId)).Distinct();
        foreach (var id in billIds)
        {
            var plan = book.Plans.FirstOrDefault(p => p.Id == id);
            var history = book.History.Where(p => p.PlanId == id).ToArray();
            var name = plan?.Name ?? history.Last().Name;
            Add(name, m => bills[m].Where(b => b.PlanId == id).Sum(b => b.Amount));
            rows[^1] = rows[^1] with { IsMonthlyPayment = plan?.RepeatMonths == 1, Paid = months.Select(m => {
                var due = bills[m].Where(b => b.PlanId == id);
                return due.Any() ? (bool?)due.All(b => b.Paid) : null;
            }).ToArray() };
        }
        Add("Total bills due", m => bills[m].Sum(b => b.Amount), true);
        Section("EXPENSES · recorded spending");
        var categorySpending = logged.SelectMany(month => month.Where(t => !t.IsPlannedPayment && !repeatedIds.Contains(t.Id))
            .SelectMany(ProductSpending.Groups).Select(p => (Month: month.Key, p.CategoryName, p.Amount))).ToArray();
        foreach (var group in categorySpending.GroupBy(p => p.CategoryName).OrderBy(g => g.Key))
            Add(group.Key, m => group.Where(p => p.Month == m).Sum(p => p.Amount));
        Add("Everyday expenses", m => logged[m].Where(t => !t.IsPlannedPayment && !repeatedIds.Contains(t.Id)).Sum(t => t.AmountChf), true);
        Add("Bills marked paid", m => logged[m].Where(t => t.IsPlannedPayment).Sum(t => t.AmountChf), builtIn: true);
        Add("Total expenses logged", m => logged[m].Sum(t => t.AmountChf), true);
        var savings = store.Profile.HistoricalSavings.Where(s => s.Month.Year == year).ToArray();
        if (savings.Length > 0)
        {
            Section("SAVING SET-ASIDES · imported yearly plan");
            foreach (var name in savings.Where(s => !s.IsTarget).Select(s => s.Name).Distinct())
            {
                var entries = savings.Where(s => !s.IsTarget && s.Name == name).ToArray();
                Add(name, m => entries.Any(s => s.Month == m) ? entries.Where(s => s.Month == m).Sum(s => s.AmountChf) : null);
                rows[^1] = rows[^1] with { IsSavingAllocation = true, Paid = months.Select(m => entries.Any(s => s.Month == m)
                    ? (bool?)entries.Where(s => s.Month == m).All(s => s.WasSetAside) : null).ToArray() };
            }
            Add("Total planned set-asides", m => savings.Where(s => !s.IsTarget && s.Month == m).Sum(s => s.AmountChf), true);
            Section("SAVING TARGETS · original workbook snapshot");
            foreach (var target in savings.Where(s => s.IsTarget))
            {
                Add(target.Name, m => m == target.Month ? target.AmountChf : null);
                Add(L.F($"{target.Name} · remaining in workbook"), m => m == target.Month ? target.OpenChf : null);
            }
        }
        if (months.Any(m => transfers[m].Sum() != 0))
            Add("Transfers from spending", m => transfers[m].Sum(), builtIn: true);
        if (months.Any(m => setAsides[m].Any())) Add("Bill set-asides", m => setAsides[m].Sum(), builtIn: true);
        Section("MONTHLY POSITION · based on recorded expenses");
        decimal PeriodPosition(DateOnly m) => Income(m) - costs.Where(i => i.Period == m && FundBalances.IsSpending(store.Profile, i.Entry.AccountId)).Sum(i => i.Entry.Amount)
            - logged[m].Where(t => FundBalances.UsesPeriodMoney(store.Profile, t.AccountId)).Sum(t => t.AmountChf)
            + bookedReserves[m].Sum() - setAsides[m].Sum();
        Add("Income − fixed costs − logged expenses", m => PeriodPosition(m), true);
        var goalAmounts = GoalSetAsides(store, new ExpensePeriodLedger(store.Profile), movements);
        decimal Saved(DateOnly m) => Math.Max(store.ForMonth(m).GoalSaving, goalAmounts[m].Sum());
        if (months.Any(m => Saved(m) > 0 || transfers[m].Sum() != 0) || savings.Any(s => !s.IsTarget))
            Add("After saving set-asides", m => PeriodPosition(m) - Saved(m) - transfers[m].Sum(), true);
        if (months.Any(m => store.ForMonth(m).GoalSaving > 0 || store.ForMonth(m).OptionalBudget > 0))
        {
            Section("OPTIONAL PLANS");
            Add("Goal-saving plan", m => store.ForMonth(m).GoalSaving, builtIn: true);
            Add("Everyday spending budget", m => store.ForMonth(m).OptionalBudget > 0 ? store.ForMonth(m).OptionalBudget : null, builtIn: true);
        }
        return rows;
    }

}
