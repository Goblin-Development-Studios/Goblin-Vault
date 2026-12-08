using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

// End is the last day to provide for. An expected payday can shorten that planning
// horizon, but only a confirmed deposit starts a new salary period.
public sealed record SpendingPeriod(DateOnly Start, DateOnly End, DateOnly TemplateMonth, bool Calendar, bool AwaitingFirstSalary)
{
    public DateOnly ReportMonth { get; init; } = TemplateMonth;
    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    // A late-month payday funds the following month's worksheet. Use the nominal
    // payroll month so an early or delayed bank posting still has the same label.
    public static DateOnly FundedMonth(DateOnly payrollMonth, int usualDay) =>
        MonthOf(payrollMonth).AddMonths(usualDay >= 16 ? 1 : 0);

    public static DateOnly SalaryMonth(FinanceProfile profile, IncomeReceipt receipt)
    {
        var day = profile.Items.FirstOrDefault(i => i.Id == receipt.ItemId)?.At(receipt.Month)?.ExpectedDay;
        return FundedMonth(receipt.Month, day ?? receipt.ReceivedOn.Day);
    }

    public static SpendingPeriod For(FinanceProfile profile, DateOnly today)
    {
        var period = Segment(profile, today);
        if (profile.PastCycles.Count == 0) return period;
        // A rule change can divide one reporting month into two adjacent intervals.
        // Use the complete interval for Home as well as for the dated report.
        while (period.Start > DateOnly.MinValue && profile.PastCycles.Any(r => r.Until == period.Start.AddDays(-1)))
        {
            var prior = Segment(profile, period.Start.AddDays(-1));
            if (prior.ReportMonth != period.ReportMonth || prior.Start >= period.Start) break;
            period = period with { Start = prior.Start };
        }
        while (period.End < DateOnly.MaxValue && profile.PastCycles.Any(r => r.Until == period.End))
        {
            var next = Segment(profile, period.End.AddDays(1));
            if (next.ReportMonth != period.ReportMonth || next.End <= period.End) break;
            period = period with { End = next.End };
        }
        return period;
    }

    private static SpendingPeriod Segment(FinanceProfile profile, DateOnly today)
    {
        var period = UnderRule(profile, today, profile.CycleOn(today));
        var before = profile.PastCycles.Where(r => r.Until < today).MaxBy(r => r.Until);
        var during = profile.PastCycles.Where(r => r.Until >= today).MinBy(r => r.Until);
        if (before != null && period.Start <= before.Until) period = period with { Start = before.Until.AddDays(1) };
        if (during != null && period.End > during.Until) period = period with { End = during.Until };
        return period;
    }

    private static SpendingPeriod UnderRule(FinanceProfile profile, DateOnly today, SpendingCycleSettings settings)
    {
        var month = MonthOf(today);
        if (settings.SalaryId is not Guid id)
        {
            var anchor = PaydayPlanning.OnDay(month, settings.StartDay) > today ? month.AddMonths(-1) : month;
            return new(PaydayPlanning.OnDay(anchor, settings.StartDay), PaydayPlanning.OnDay(anchor.AddMonths(1), settings.StartDay).AddDays(-1),
                anchor, settings.StartDay == 1, false) { ReportMonth = FundedMonth(anchor, settings.StartDay) };
        }

        var receipts = profile.IncomeReceipts.Where(r => r.ItemId == id);
        var last = receipts.Where(r => r.ReceivedOn <= today).MaxBy(r => r.ReceivedOn);
        if (last is null) return new(month, month.AddMonths(1).AddDays(-1), month, false, true);
        var expectedMonth = last.Month.AddMonths(1);
        var day = profile.Items.FirstOrDefault(i => i.Id == id)?.At(expectedMonth)?.ExpectedDay ?? last.ReceivedOn.Day;
        var next = receipts.Where(r => r.ReceivedOn > today).MinBy(r => r.ReceivedOn)?.ReceivedOn
            ?? PaydayPlanning.OnDay(expectedMonth, day);
        var end = next > today ? next.AddDays(-1) : today;
        return new(last.ReceivedOn, end, last.Month, false, false) { ReportMonth = SalaryMonth(profile, last) };
    }

    public bool Includes(Transaction t, DateOnly through)
    {
        if (ExpensePeriodLedger.AssignedMonth(t) is DateOnly assigned)
            return assigned == ReportMonth && (t.DateIsMonthOnly || t.Date <= through);
        return t.Date >= Start && t.Date <= through && t.Date <= End;
    }

    public IEnumerable<(PaymentPlan Plan, DateOnly Due, PaymentRecord? Receipt)> MonthlyBills(PaymentBook payments)
    {
        var history = payments.History.Where(p => p.PaidDate >= Start && p.PaidDate <= End).ToLookup(p => p.PlanId);
        foreach (var plan in payments.Plans.Where(p => p.RepeatMonths == 1))
        {
            foreach (var receipt in history[plan.Id])
                yield return (plan, receipt.DueDate, receipt);
            var first = plan.DueMonthOnly ? ReportMonth : Start;
            var last = plan.DueMonthOnly ? ReportMonth.AddMonths(1).AddDays(-1) : End;
            foreach (var bill in PersonalFinanceMath.Occurrences(plan, first, last))
                yield return (plan, bill.DueDate, null);
        }
    }

    public IEnumerable<(DateOnly Month, MonthlyFixedCostEntry Cost)> FixedCosts(FinanceProfile p)
    {
        // Month-only costs already carry their worksheet month, just like month-only expenses.
        var months = new HashSet<DateOnly> { ReportMonth };
        for (var month = MonthOf(Start); month <= End; month = month.AddMonths(1)) months.Add(month);
        foreach (var status in p.FixedCostStatuses.Where(s => s.Paid && s.PaidOn >= Start && s.PaidOn <= End)) months.Add(status.Month);
        var paid = p.FixedCostStatuses.Where(s => s.Paid).ToDictionary(s => s.Id);
        foreach (var month in months.Order())
        foreach (var row in MonthlyFixedCosts.ForMonth(p, month))
        {
            if (row.Amount == 0) continue;
            paid.TryGetValue(FixedCostStatus.Key(row.ItemId, month), out var status);
            var date = status?.PaidOn ?? (row.ExpectedDay is int day ? PaydayPlanning.OnDay(month, day) : (DateOnly?)null);
            if (date.HasValue ? date >= Start && date <= End : month == ReportMonth) yield return (month, row);
        }
    }
}
