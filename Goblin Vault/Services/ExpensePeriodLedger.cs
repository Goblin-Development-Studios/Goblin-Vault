using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

// A reporting key only. Transaction dates and bank postings always retain their original dates.
public sealed class ExpensePeriodLedger(FinanceProfile profile, DateOnly? asOf = null)
{
    private readonly Dictionary<DateOnly, DateOnly> _monthsByDate = [];
    private readonly DateOnly _today = asOf ?? DateOnly.FromDateTime(DateTime.Today);
    private SpendingPeriod? _current;

    public DateOnly MonthForDate(DateOnly date)
    {
        if (!_monthsByDate.TryGetValue(date, out var month))
            _monthsByDate[date] = month = SpendingPeriod.For(profile, date).ReportMonth;
        return month;
    }

    public DateOnly MonthFor(Transaction expense) => AssignedMonth(expense) ?? MonthForDate(expense.Date);

    private DateOnly PeriodForSchedule(DateOnly month)
    {
        var settings = profile.CycleOn(month);
        if (settings.SalaryId is not Guid salary) return SpendingPeriod.FundedMonth(month, settings.StartDay);
        if (!profile.IncomeReceipts.Any(r => r.ItemId == salary && r.Month <= month)) return month;
        return SpendingPeriod.UsualPayday(profile, salary, month) is int day ? SpendingPeriod.FundedMonth(month, day) : month;
    }

    public DateOnly MonthForDueDate(DateOnly date)
    {
        if (date <= _today || profile.CycleOn(date).SalaryId is not Guid salary) return MonthForDate(date);
        // An early confirmed deposit already owns the days before the usual payday.
        _current ??= SpendingPeriod.For(profile, _today);
        if (date <= _current.End) return _current.ReportMonth;
        var month = SpendingPeriod.MonthOf(date);
        if (SpendingPeriod.UsualPayday(profile, salary, month) is not int day) return MonthForDate(date);
        return PeriodForSchedule(date < PaydayPlanning.OnDay(month, day) ? month.AddMonths(-1) : month);
    }

    private (DateOnly Start, DateOnly End) DateRange(DateOnly first, DateOnly last)
    {
        var start = first.AddMonths(-1);
        var end = last.AddMonths(2).AddDays(-1);
        var receipts = profile.IncomeReceipts.Where(r => r.ItemId == profile.CycleOn(r.ReceivedOn).SalaryId).OrderBy(r => r.ReceivedOn).ToArray();
        for (var i = 0; i < receipts.Length; i++)
        {
            var funded = SpendingPeriod.SalaryMonth(profile, receipts[i]);
            if (funded < first || funded > last) continue;
            if (receipts[i].ReceivedOn < start) start = receipts[i].ReceivedOn;
            var until = i + 1 < receipts.Length ? receipts[i + 1].ReceivedOn.AddDays(-1) : _today;
            if (until > end) end = until;
        }
        return (start, end);
    }

    public IEnumerable<(DateOnly Period, DateOnly SourceMonth, MonthlyFixedCostEntry Entry, bool Paid)> FixedCosts(DateOnly first, DateOnly last)
    {
        var statuses = profile.FixedCostStatuses.Where(s => s.Paid).ToDictionary(s => s.Id);
        var sourceMonths = new SortedSet<DateOnly>(statuses.Values.Select(s => s.Month));
        var range = DateRange(first, last);
        for (var m = SpendingPeriod.MonthOf(range.Start); m <= range.End; m = m.AddMonths(1)) sourceMonths.Add(m);
        foreach (var month in sourceMonths)
        foreach (var item in MonthlyFixedCosts.ForMonth(profile, month))
        {
            if (item.Amount == 0) continue;
            statuses.TryGetValue(FixedCostStatus.Key(item.ItemId, month), out var paid);
            var funded = paid?.PaidOn is DateOnly date ? MonthForDate(date)
                : item.ExpectedDay is int day ? MonthForDueDate(PaydayPlanning.OnDay(month, day)) : month;
            if (funded >= first && funded <= last) yield return (funded, month, item, paid != null);
        }
    }

    public sealed record Repeat(Guid Id, string Name, DateOnly Period, decimal Amount, Guid? Account, Guid? ExpenseId);

    // Use the same occurrence IDs as Home. A confirmed purchase replaces its estimate,
    // even if its final price, account or posting date differs from the schedule.
    public IEnumerable<Repeat> Repeats(IReadOnlyCollection<RecurringExpense> plans, IEnumerable<Transaction> transactions,
        DateOnly first, DateOnly last, DateOnly today)
    {
        var templates = plans.ToDictionary(p => p.Id);
        var approved = transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved).ToArray();
        foreach (var t in approved.Where(t => !t.IsPlannedPayment))
        {
            var id = RecurringExpense.ScheduleId(t, templates);
            if (id is null) continue;
            var period = MonthFor(t);
            if (period < first || period > last) continue;
            var plan = templates.GetValueOrDefault(id.Value);
            var name = !string.IsNullOrWhiteSpace(plan?.Description) ? plan.Description : plan?.Merchant ?? t.CounterpartyDisplay;
            yield return new(id.Value, name, period, t.AmountChf, t.AccountId, t.Id);
        }

        var current = SpendingPeriod.For(profile, today);
        if (last < current.ReportMonth || plans.Count == 0) yield break;
        var range = DateRange(first, last);
        var logged = RecurringExpense.LoggedIds(approved);
        foreach (var plan in plans)
        foreach (var due in plan.Dates(range.Start > current.Start ? range.Start : current.Start, range.End))
        {
            var period = MonthForDueDate(due);
            if (period < first || period > last || logged.Contains(plan.ExpenseId(due))) continue;
            yield return new(plan.Id, string.IsNullOrWhiteSpace(plan.Description) ? plan.Merchant : plan.Description,
                period, plan.AmountChf, plan.AccountId, null);
        }
    }

    public sealed record Bill(Guid PlanId, DateOnly DuePeriod, DateOnly SpendingPeriod, decimal Amount, decimal Unfunded, bool Paid);

    public IEnumerable<Bill> Bills(PaymentBook book, DateOnly first, DateOnly last)
    {
        var range = DateRange(first, last);
        DateOnly DuePeriod(DateOnly date, bool monthOnly) => monthOnly ? SpendingPeriod.MonthOf(date) : MonthForDueDate(date);
        foreach (var h in book.History)
            yield return new(h.PlanId, DuePeriod(h.DueDate, h.DueMonthOnly), MonthForDate(h.PaidDate), h.AmountChf, h.AmountChf - h.FromSavingsChf, true);
        foreach (var plan in book.Plans)
        foreach (var occurrence in PersonalFinanceMath.Occurrences(plan, range.Start, range.End))
        {
            var period = DuePeriod(occurrence.DueDate, plan.DueMonthOnly);
            var saved = occurrence.DueDate == plan.NextDueDate ? plan.Funded : 0;
            yield return new(plan.Id, period, period, occurrence.AmountChf, Math.Max(0, occurrence.AmountChf - saved), false);
        }
    }

    public ILookup<DateOnly, decimal> Transfers(DateOnly first, DateOnly last)
    {
        var range = DateRange(first, last);
        var amounts = new List<(DateOnly Period, decimal Amount)>();
        foreach (var t in profile.FundTransfers)
        {
            var direction = FundBalances.SpendingDirection(profile, t);
            if (direction == 0) continue;
            var end = t.CountThrough(range.End);
            for (int i = t.CountThrough(range.Start.AddDays(-1)); i < end; i++)
            {
                var due = t.Pattern?.At(t.First, i) ?? t.First.AddMonths(i);
                amounts.Add((MonthForDueDate(due), direction * t.Amount));
            }
        }
        return amounts.ToLookup(t => t.Period, t => t.Amount);
    }

    public string DatesLabel(DateOnly month)
    {
        if (profile.PastCycles.Count > 0)
        {
            // Find this named period on either side of an effective-date boundary.
            foreach (var candidate in new[] { month, month.AddDays(14), month.AddMonths(1).AddDays(-1), month.AddDays(-1) })
            {
                var span = SpendingPeriod.For(profile, candidate);
                if (span.ReportMonth == month)
                    return $"{L.Date(span.Start)} – {L.Date(span.End)}";
            }
        }
        if (profile.CycleOn(month).SalaryId is Guid salary)
        {
            var receipts = profile.IncomeReceipts.Where(r => r.ItemId == salary).OrderBy(r => r.ReceivedOn);
            var start = receipts.FirstOrDefault(r => SpendingPeriod.SalaryMonth(profile, r) == month);
            if (start == null) return "";
            var next = receipts.FirstOrDefault(r => r.ReceivedOn > start.ReceivedOn);
            return next == null ? L.F($"From {L.Date(start.ReceivedOn)}")
                : $"{L.Date(start.ReceivedOn)} – {L.Date(next.ReceivedOn.AddDays(-1))}";
        }
        var day = profile.CycleOn(month).StartDay;
        if (day == 1) return "";
        var anchor = day >= 16 ? month.AddMonths(-1) : month;
        return $"{L.Date(PaydayPlanning.OnDay(anchor, day))} – {L.Date(PaydayPlanning.OnDay(anchor.AddMonths(1), day).AddDays(-1))}";
    }

    internal static DateOnly? AssignedMonth(Transaction expense)
    {
        if (expense.SourceType == SourceType.WorkbookImport && expense.OriginalSourceRef is { } source)
        {
            var separator = source.IndexOf('!');
            var sheet = (separator < 0 ? source : source[..separator]).ToUpperInvariant();
            int month = sheet switch {
                "AUSGABEN_JAN" => 1, "AUSGABEN_FEB" => 2, "AUSGABEN_MÄR" or "AUSGABEN_MAR" or "AUSGABEN_MRZ" => 3,
                "AUSGABEN_APR" => 4, "AUSGABEN_MAI" => 5, "AUSGABEN_JUN" => 6, "AUSGABEN_JUL" => 7,
                "AUSGABEN_AUG" => 8, "AUSGABEN_SEP" => 9, "AUSGABEN_OKT" => 10, "AUSGABEN_NOV" => 11, "AUSGABEN_DEZ" => 12,
                _ => 0
            };
            var datedMonth = SpendingPeriod.MonthOf(expense.Date);
            if (month == datedMonth.Month) return datedMonth;
            if (month == datedMonth.AddMonths(1).Month) return datedMonth.AddMonths(1);
        }
        return expense.DateIsMonthOnly ? SpendingPeriod.MonthOf(expense.Date) : null;
    }

    public IEnumerable<(DateOnly Period, DateOnly Payroll, MonthlyIncomeEntry Entry, IncomeReceipt? Deposit)> Income(DateOnly first, DateOnly last)
    {
        var deposits = profile.IncomeReceipts.ToDictionary(r => (r.ItemId, r.Month));
        var payrollMonths = new SortedSet<DateOnly>(profile.IncomeReceipts.Select(r => r.Month));
        for (var month = first.AddMonths(-1); month <= last.AddMonths(1); month = month.AddMonths(1))
            payrollMonths.Add(month);
        foreach (var payroll in payrollMonths)
        {
            var entries = MonthlyIncome.ForMonth(profile, payroll).ToDictionary(i => i.ItemId);
            foreach (var r in profile.IncomeReceipts.Where(r => r.Month == payroll))
                entries.TryAdd(r.ItemId, new(r.ItemId, r.Name, r.Amount, r.Amount, null, false, ""));
            foreach (var item in entries.Values)
            {
                deposits.TryGetValue((item.ItemId, payroll), out var receipt);
                var funded = payroll;
                if (receipt != null)
                    funded = MonthForDate(receipt.ReceivedOn);
                else if (profile.CycleOn(payroll).SalaryId is not Guid salary || item.ItemId == salary)
                    funded = PeriodForSchedule(payroll);
                if (funded >= first && funded <= last)
                    yield return (funded, payroll, item, receipt);
            }
        }
    }
}
