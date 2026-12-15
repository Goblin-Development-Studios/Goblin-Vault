using Goblin_Vault.Models;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Services;

public sealed record MonthlySpendingMoney(decimal Received, decimal OpeningOverdraft, decimal Everyday,
    decimal FixedCosts, decimal Bills, decimal BillReserve, decimal GoalSaving, decimal Transfers, decimal PlannedPurchases = 0)
{
    // FixedCosts includes subscriptions for callers that budget all invoices together.
    public decimal Subscriptions { get; init; }
    public decimal OpeningCredit { get; init; }
    public decimal MoneyIn { get; init; }
    public decimal OneOffEarnings { get; init; }
    public decimal Left => OpeningCredit + Received + MoneyIn - OpeningOverdraft - Everyday - FixedCosts - Bills - BillReserve - GoalSaving - Transfers - PlannedPurchases;

    public decimal ProjectedLeft(SpendingPeriod period, DateOnly today)
    {
        if (period.AwaitingFirstSalary || today < period.Start || today >= period.End) return Left;
        var elapsed = today.DayNumber - period.Start.DayNumber + 1;
        // Left already accounts for past expenses and this period's commitments.
        // Only extend the daily spending rate over the days after today.
        var remaining = period.End.DayNumber - today.DayNumber;
        return Left - decimal.Round(Everyday * remaining / elapsed, 2, MidpointRounding.AwayFromZero);
    }

    public static MonthlySpendingMoney Build(FinanceProfileStore store, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null) =>
        Build(store.Profile, expenses, bills, movements, today, purchases);

    public static MonthlySpendingMoney Build(FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null)
        => Calculate(profile, expenses, bills, movements, today, purchases, null);

    // Use today's plan throughout the period. Bills, transfers and savings are already
    // reserved, so paying a reserved bill must not cause a second drop in the line.
    public static (DateOnly Date, decimal Left)[] SpendingHistory(FinanceProfile profile, IEnumerable<Transaction> expenses,
        PaymentBook bills, IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null)
        => WithHistory(profile, expenses, bills, movements, today, purchases).Points;

    public static (MonthlySpendingMoney Money, (DateOnly Date, decimal Left)[] Points) WithHistory(
        FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook bills, IEnumerable<SavingsGoalMovement> movements,
        DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null)
    {
        var start = SpendingPeriod.For(profile, today).Start;
        var daily = new Dictionary<DateOnly, decimal>();
        var money = Calculate(profile, expenses, bills, movements, today, purchases, daily);
        var left = money.Left - money.Received - money.MoneyIn + money.Everyday;
        var points = new (DateOnly Date, decimal Left)[today.DayNumber - start.DayNumber + 1];
        for (var i = 0; i < points.Length; i++)
        {
            var date = start.AddDays(i);
            left += daily.GetValueOrDefault(date);
            points[i] = (date, left);
        }
        return (money, points);
    }

    private static MonthlySpendingMoney Calculate(FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases,
        Dictionary<DateOnly, decimal>? daily)
    {
        var period = SpendingPeriod.For(profile, today);
        var first = period.Start;
        var planned = FinanceProfileStore.ForMonth(profile, period.ReportMonth);
        var monthRows = expenses.Where(t => period.Includes(t, today)).ToArray();
        decimal Track(DateOnly day, decimal amount, bool debit = false)
        {
            if (daily != null)
            {
                // Undated imports and purchases explicitly assigned to this worksheet
                // can fall outside the bank-date range. Include them at the start.
                if (day < first || day > today) day = first;
                daily[day] = daily.GetValueOrDefault(day) + (debit ? -amount : amount);
            }
            return amount;
        }
        var received = profile.IncomeReceipts.Where(r => r.ReceivedOn >= first && r.ReceivedOn <= today).Sum(r => Track(r.ReceivedOn, r.Amount));
        var saved = movements.Where(m => m.TransactionId is null && FundBalances.IsSpending(profile, m.FromAccount) && m.Date >= first && m.Date <= today).Sum(m => m.AmountChf);
        var outgoing = profile.FundTransfers.Where(t => FundBalances.SpendingDirection(profile, t) == 1).Sum(t =>
            t.Amount * (t.CountThrough(period.End) - (first == DateOnly.MinValue ? 0 : t.CountThrough(first.AddDays(-1)))));
        // Balance-based plans can also spend a withdrawal from savings once it arrives.
        // It is a transfer, so it never inflates earnings.
        var returned = profile.FundTransfers.Where(t => FundBalances.SpendingDirection(profile, t) == -1).Sum(t =>
            t.Amount * (t.CountThrough(today) - (first == DateOnly.MinValue ? 0 : t.CountThrough(first.AddDays(-1)))));

        var includeBalance = profile.CycleOn(today) is { SalaryId: null, IncludeMainBalance: true };
        var opening = MainOpening(profile, expenses, bills, movements, first, today, includeBalance);
        var spendingRows = monthRows.Where(t => FundBalances.UsesPeriodMoney(profile, t.AccountId)).ToArray();
        var spendingBills = bills.ForPeriodMoney(profile, expenses);
        var everyday = spendingRows.Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment)
            .Sum(t => Track(t.DateIsMonthOnly ? first : t.Date, t.AmountChf, debit: true));
        decimal reserved = 0;
        if (purchases is { Count: > 0 })
        {
            var logged = RecurringExpense.LoggedIds(expenses);
            reserved = purchases.Where(p => FundBalances.IsSpending(profile, p.AccountId)).Sum(p => p.AmountChf * p.Dates(first, period.End).Count(d => !logged.Contains(p.ExpenseId(d))));
        }
        var movedToReserves = bills.Plans.SelectMany(p => p.SetAsides)
            .Where(s => s.Date >= first && s.Date <= today && FundBalances.IsSpending(profile, s.From)).Sum(s => s.Amount);
        var costs = period.FixedCosts(profile).Where(r => FundBalances.IsSpending(profile, r.Cost.AccountId)).ToArray();
        var incoming = profile.IncomingPayments.Where(p => p.Date >= first && p.Date <= today && FundBalances.IsSpending(profile, p.AccountId)).ToArray();
        return new(received, Math.Max(0, -opening), everyday, costs.Sum(r => r.Cost.Amount),
            BillBudget(spendingBills, period, spendingRows), movedToReserves + PaydayPlanning.SetAsideForPeriod(spendingBills, profile, period, today),
            Math.Max(planned.GoalSaving, saved), includeBalance ? outgoing - returned : Math.Max(0, outgoing - returned), reserved) {
            Subscriptions = costs.Where(r => r.Cost.IsSubscription).Sum(r => r.Cost.Amount),
            OpeningCredit = includeBalance ? Math.Max(0, opening) : 0,
            OneOffEarnings = incoming.Where(p => p.IsEarnings).Sum(p => p.Amount),
            MoneyIn = incoming.Sum(p => Track(p.Date, p.Amount))
        };
    }

    internal static decimal MainOpening(FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly first, DateOnly today, bool includeBalance)
    {
        if (profile.MainAccount is not { } account || account.OpeningDate > today) return 0;
        if (account.OpeningDate < first)
            return MainAccountStatement.Build(profile, expenses, bills, movements, first.AddDays(-1))!.Balance;
        // A closing statement includes its own day's postings. Back out recorded
        // Main activity through the snapshot before adding period income and expenses.
        // The standard plan still ignores a mid-period closing.
        if (account.IsClosingBalance && !includeBalance) return 0;
        if (account.OpeningDate == first && !account.IsClosingBalance) return account.OpeningBalance;
        var through = account.IsClosingBalance ? account.OpeningDate : account.OpeningDate.AddDays(-1);
        var fromStart = profile with { MainAccount = account with { OpeningDate = first, OpeningBalance = 0, IsClosingBalance = false } };
        return account.OpeningBalance - MainAccountStatement.Build(fromStart, expenses, bills, movements, through)!.Balance;
    }
}
