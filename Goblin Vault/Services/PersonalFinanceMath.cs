using System.Globalization;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

// Pure calculations shared by the dashboard, payment calendar and regression checks.
public static class PersonalFinanceMath
{
    public static bool SameMonth(DateOnly a, DateOnly b) => a.Year == b.Year && a.Month == b.Month;
    public static string Money(decimal amount) => L.Money(amount);

    public static bool TryMoney(string? text, out decimal value)
    {
        // Accept Swiss thousands separators and either decimal separator; never interpret 12,50 as 1250.
        var normalized = (text ?? "").Trim().Replace("CHF", "", StringComparison.OrdinalIgnoreCase)
            .Replace("’", "").Replace("'", "").Replace(" ", "").Replace("\u00a0", "");
        if (normalized.Contains(',') && normalized.Contains('.')) { value = 0; return false; }
        return decimal.TryParse(normalized.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out value) && decimal.Round(value, 2) == value;
    }

    public static int SavingMonths(DateOnly today, DateOnly due) =>
        Math.Max(1, (due.Year - today.Year) * 12 + due.Month - today.Month + 1);

    public static decimal MonthlySaving(decimal target, decimal saved, DateOnly today, DateOnly due) =>
        decimal.Ceiling(Math.Max(0, target - saved) / SavingMonths(today, due) * 100) / 100;

    public static IEnumerable<PaymentOccurrence> Occurrences(PaymentPlan plan, DateOnly from, DateOnly through)
    {
        if (plan.ArchivedFrom <= from || plan.DueAt(plan.PaidOccurrences) is not DateOnly next) yield break;
        var pattern = plan.Pattern ?? (plan.RepeatMonths > 0 ? new RepeatPattern(ExpenseFrequency.Monthly, plan.RepeatMonths) : null);
        if (pattern is null)
        {
            if (next >= from && next <= through && !(next >= plan.ArchivedFrom)) yield return new(plan, next);
            yield break;
        }
        foreach (var due in pattern.Dates(plan.FirstDueDate, next > from ? next : from, through))
        {
            if (due >= plan.ArchivedFrom) yield break;
            yield return new(plan, due);
        }
    }

    public static decimal BillBudget(PaymentBook book, DateOnly month, IEnumerable<Transaction>? transactions = null)
    {
        var start = new DateOnly(month.Year, month.Month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        return BillBudget(book, start, end, transactions);
    }

    public static decimal BillBudget(PaymentBook book, DateOnly start, DateOnly end, IEnumerable<Transaction>? transactions) =>
        BillBudget(book, start, end, transactions, plan => Occurrences(plan, start, end));

    public static decimal BillBudget(PaymentBook book, SpendingPeriod period, IEnumerable<Transaction> transactions) =>
        BillBudget(book, period.Start, period.End, transactions, period.UnpaidBills);

    private static decimal BillBudget(PaymentBook book, DateOnly start, DateOnly end, IEnumerable<Transaction>? transactions,
        Func<PaymentPlan, IEnumerable<PaymentOccurrence>> outstanding)
    {
        var unpaid = book.Plans.Sum(p => outstanding(p).Sum(o =>
            Math.Max(0, o.AmountChf - (o.DueDate == p.NextDueDate ? p.Funded : 0))));
        var orphaned = (transactions ?? []).Where(t => t.IsPlannedPayment && t.ReviewStatus == ReviewStatus.Approved
            && book.History.All(h => h.Id != t.Id) && (t.DateIsMonthOnly ? PaydayPlanning.OnDay(t.Date, 31) : t.Date) >= start
            && (t.DateIsMonthOnly ? PaydayPlanning.OnDay(t.Date, 31) : t.Date) <= end).Sum(t => t.AmountChf);
        return unpaid + book.History.Where(p => p.PaidDate >= start && p.PaidDate <= end).Sum(p => p.AmountChf - p.FromSavingsChf) + orphaned;
    }

    public static decimal FutureBillSaving(PaymentBook book, DateOnly today) => book.Plans
        .Where(p => !p.IsFinished && p.RepeatMonths != 1 && p.NextDueDate > today && !SameMonth(p.NextDueDate, today)
            && !book.History.Any(h => h.PlanId == p.Id && SameMonth(h.PaidDate, today)))
        .Sum(p => MonthlySaving(p.AmountChf, p.Funded, today, p.NextDueDate));

    public static decimal EverydaySpend(IEnumerable<Transaction> transactions, DateOnly month) => transactions
        .Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment && SameMonth(t.Date, month))
        .Sum(t => t.AmountChf);

    public static decimal? SpendingProjection(IEnumerable<Transaction> transactions, DateOnly today)
    {
        var rows = transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment
            && SameMonth(t.Date, today) && t.Date <= today).ToArray();
        // Do not produce an apparently precise forecast from an empty or very young month.
        return today.Day < 7 || rows.Length < 3 ? null : decimal.Round(rows.Sum(t => t.AmountChf)
            / today.Day * DateTime.DaysInMonth(today.Year, today.Month), 2);
    }
}
