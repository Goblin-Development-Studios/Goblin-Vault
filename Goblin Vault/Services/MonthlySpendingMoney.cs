using Goblin_Vault.Models;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Services;

public sealed record MonthlySpendingMoney(decimal Received, decimal OpeningOverdraft, decimal Everyday,
    decimal FixedCosts, decimal Bills, decimal BillReserve, decimal GoalSaving, decimal Transfers, decimal PlannedPurchases = 0)
{
    public decimal MoneyIn { get; init; }
    public decimal Left => Received + MoneyIn - OpeningOverdraft - Everyday - FixedCosts - Bills - BillReserve - GoalSaving - Transfers - PlannedPurchases;

    public static MonthlySpendingMoney Build(FinanceProfileStore store, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null) =>
        Build(store.Profile, expenses, bills, movements, today, purchases);

    public static MonthlySpendingMoney Build(FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook bills,
        IEnumerable<SavingsGoalMovement> movements, DateOnly today, IReadOnlyCollection<RecurringExpense>? purchases = null)
    {
        var period = SpendingPeriod.For(profile, today);
        var first = period.Start;
        var planned = FinanceProfileStore.ForMonth(profile, period.ReportMonth);
        var monthRows = expenses.Where(t => period.Includes(t, today)).ToArray();
        var received = profile.IncomeReceipts.Where(r => r.ReceivedOn >= first && r.ReceivedOn <= today).Sum(r => r.Amount);
        var saved = movements.Where(m => m.TransactionId is null && FundBalances.IsSpending(profile, m.FromAccount) && m.Date >= first && m.Date <= today).Sum(m => m.AmountChf);
        var outgoing = profile.FundTransfers.Where(t => FundBalances.SpendingDirection(profile, t) == 1).Sum(t =>
            t.Amount * (t.CountThrough(period.End) - (first == DateOnly.MinValue ? 0 : t.CountThrough(first.AddDays(-1)))));
        // A return can offset this month's transfers, but withdrawing old capital is not income.
        var returned = profile.FundTransfers.Where(t => FundBalances.SpendingDirection(profile, t) == -1).Sum(t =>
            t.Amount * (t.CountThrough(today) - (first == DateOnly.MinValue ? 0 : t.CountThrough(first.AddDays(-1)))));

        decimal opening = 0;
        if (profile.MainAccount is { } account && account.OpeningDate <= today)
        {
            if (account.OpeningDate < first)
            {
                opening = MainAccountStatement.Build(profile, expenses, bills, movements, first.AddDays(-1))!.Balance;
            }
            // A closing statement first supplied inside this period establishes capital from that
            // date. Earlier bank activity may be missing, so it cannot establish a starting debt.
            else if (!account.IsClosingBalance)
            {
                opening = account.OpeningBalance;
                if (account.OpeningDate > first)
                {
                    // A mid-month bank opening already includes posted activity before that date.
                    // Reconstruct the month's opening so those entries are counted exactly once.
                    var fromMonthStart = profile with { MainAccount = account with { OpeningDate = first, OpeningBalance = 0 } };
                    opening -= MainAccountStatement.Build(fromMonthStart, expenses, bills, movements, account.OpeningDate.AddDays(-1))!.Balance;
                }
            }
        }
        var spendingRows = monthRows.Where(t => FundBalances.UsesPeriodMoney(profile, t.AccountId)).ToArray();
        var spendingBills = bills.ForPeriodMoney(profile, expenses);
        var everyday = spendingRows.Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment).Sum(t => t.AmountChf);
        decimal reserved = 0;
        if (purchases is { Count: > 0 })
        {
            var logged = RecurringExpense.LoggedIds(expenses);
            reserved = purchases.Where(p => FundBalances.IsSpending(profile, p.AccountId)).Sum(p => p.AmountChf * p.Dates(first, period.End).Count(d => !logged.Contains(p.ExpenseId(d))));
        }
        var movedToReserves = bills.Plans.SelectMany(p => p.SetAsides)
            .Where(s => s.Date >= first && s.Date <= today && FundBalances.IsSpending(profile, s.From)).Sum(s => s.Amount);
        return new(received, Math.Max(0, -opening), everyday, period.FixedCosts(profile).Where(r => FundBalances.IsSpending(profile, r.Cost.AccountId)).Sum(r => r.Cost.Amount),
            BillBudget(spendingBills, first, period.End, spendingRows), movedToReserves + PaydayPlanning.SetAsideForPeriod(spendingBills, profile, period, today),
            Math.Max(planned.GoalSaving, saved), Math.Max(0, outgoing - returned), reserved) {
            MoneyIn = profile.IncomingPayments.Where(p => p.Date >= first && p.Date <= today && FundBalances.IsSpending(profile, p.AccountId)).Sum(p => p.Amount)
        };
    }
}
