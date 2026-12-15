using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record ExpectedIncome(DateOnly Date, string Name, decimal Amount)
{
    public Guid ItemId { get; init; }
}
public sealed record SavingInstallment(DateOnly Date, decimal ExpectedIncome, decimal Amount);
public sealed record BillFundingPlan(decimal Remaining, IReadOnlyList<SavingInstallment> Installments,
    bool UsesPaydays, decimal MonthlyAmount)
{
    public bool NeedsNow => Remaining > 0 && UsesPaydays && Installments.Count == 0;
}

public static class PaydayPlanning
{
    public static DateOnly OnDay(DateOnly month, int day) => new(month.Year, month.Month,
        Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));

    public static IEnumerable<ExpectedIncome> Income(FinanceProfile profile, DateOnly from, DateOnly through)
    {
        if (through < from) yield break;
        var confirmed = profile.IncomeReceipts.Select(r => (r.ItemId, r.Month)).ToHashSet();
        var lastMonth = new DateOnly(through.Year, through.Month, 1);
        for (var month = new DateOnly(from.Year, from.Month, 1); ; month = month.AddMonths(1))
        {
            foreach (var income in MonthlyIncome.ForMonth(profile, month))
            {
                // A confirmed early deposit cannot fund a second installment on its usual date.
                if (income.Amount <= 0 || confirmed.Contains((income.ItemId, month))) continue;
                var day = income.ExpectedDay;
                if (profile.CycleOn(month).SalaryId == income.ItemId)
                    day ??= SpendingPeriod.UsualPayday(profile, income.ItemId, month);
                if (day == null) continue;
                var date = OnDay(month, day.Value);
                if (date >= from && date <= through) yield return new ExpectedIncome(date, income.Name, income.Amount) { ItemId = income.ItemId };
            }
            if (month == lastMonth) break;
        }
    }

    public static BillFundingPlan ForBill(PaymentPlan bill, FinanceProfile profile, DateOnly today) =>
        ForBill(bill, profile, today, bill.Funded);

    private static BillFundingPlan ForBill(PaymentPlan bill, FinanceProfile profile, DateOnly today, decimal alreadySaved)
    {
        var remaining = bill.IsFinished ? 0 : Math.Max(0, bill.AmountChf - alreadySaved);
        // A month-only bill is funded before that month starts. Same-day salary
        // is not counted: the bill may be debited before the salary arrives.
        var deadline = bill.NextDueDate;
        var hasSchedule = profile.Items.Any(i => i.Kind == RecurringItemKind.Income
            && i.Revisions.Any(r => r.Active && r.ExpectedDay.HasValue))
            || profile.CycleOn(today).SalaryId is Guid salary && SpendingPeriod.UsualPayday(profile, salary, today) != null;
        if (!hasSchedule)
        {
            var months = (deadline.Year - today.Year) * 12 + deadline.Month - today.Month;
            if (today.AddMonths(months) < deadline) months++;
            return new(remaining, [], false, decimal.Ceiling(100 * remaining / Math.Max(1, months)) / 100);
        }
        var paydays = deadline <= today ? [] : Income(profile, today, deadline.AddDays(-1))
            .GroupBy(i => i.Date).OrderBy(g => g.Key).Select(g => (Date: g.Key, Amount: g.Sum(i => i.Amount))).ToArray();
        var income = paydays.Sum(p => p.Amount);
        var installments = new List<SavingInstallment>();
        var unallocated = remaining;
        foreach (var payday in paydays)
        {
            // Weight by income, so a small side income is not treated as a full salary.
            var amount = Math.Min(unallocated, decimal.Ceiling(remaining * payday.Amount / income * 100) / 100);
            installments.Add(new(payday.Date, payday.Amount, amount));
            unallocated -= amount;
        }
        return new(remaining, installments, true, 0);
    }

    public static decimal SetAsideForPeriod(PaymentBook book, FinanceProfile profile, SpendingPeriod period, DateOnly today)
    {
        if (period.Calendar) return SetAsideThisMonth(book, profile, today);
        return book.Plans.Sum(bill => SetAsideForBill(bill, profile, period));
    }

    public static decimal SetAsideForBill(PaymentPlan bill, FinanceProfile profile, SpendingPeriod period)
    {
        if (bill.IsFinished || bill.RepeatMonths == 1 || bill.NextDueDate <= period.End) return 0;
        var next = period.End.AddDays(1);
        var cycle = profile.CycleOn(next);
        var payDay = cycle.SalaryId is Guid id
            ? SpendingPeriod.UsualPayday(profile, id, next) ?? period.Start.Day
            : cycle.StartDay;
        // The current period contributes now. A later payday on the due date
        // itself could arrive after the bill is debited.
        var installments = 1;
        if (next < bill.NextDueDate)
        {
            var due = bill.NextDueDate;
            var monthDifference = (due.Year - next.Year) * 12 + due.Month - next.Month;
            installments += monthDifference == 0 ? 1 : monthDifference + (OnDay(due, payDay) < due ? 1 : 0);
        }
        var moved = bill.SetAsideBetween(period.Start, period.End);
        var target = decimal.Ceiling(Math.Max(0, bill.AmountChf - bill.Funded + moved) * 100 / installments) / 100;
        return Math.Max(0, target - moved);
    }

    public static decimal SetAsideThisMonth(PaymentBook book, FinanceProfile profile, DateOnly today) => book.Plans
        .Where(p => !p.IsFinished && p.RepeatMonths != 1 && p.NextDueDate > today && !PersonalFinanceMath.SameMonth(p.NextDueDate, today))
        .Sum(p => RemainingThisMonth(p, profile, today));

    public static decimal RemainingThisMonth(PaymentPlan bill, FinanceProfile profile, DateOnly today)
    {
        var moved = bill.SetAsideBetween(SpendingPeriod.MonthOf(today), today);
        // Reconstruct this month's target before its recorded contributions.
        var plan = ForBill(bill, profile, today, bill.Funded - moved);
        var target = plan.UsesPaydays ? plan.NeedsNow ? plan.Remaining
            : plan.Installments.Where(i => PersonalFinanceMath.SameMonth(i.Date, today)).Sum(i => i.Amount) : plan.MonthlyAmount;
        return Math.Max(0, target - moved);
    }
}
