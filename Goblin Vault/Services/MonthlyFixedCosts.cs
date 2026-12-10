using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record MonthlyFixedCostEntry(Guid ItemId, string Name, decimal DefaultAmount,
    decimal Amount, int? ExpectedDay, bool IsAdjusted, string Note, Guid? AccountId = null, bool BillsPreviousMonth = false)
{
    public bool IsSubscription { get; init; }
    public DateOnly InvoiceMonth(DateOnly dueMonth) =>
        BillsPreviousMonth && dueMonth > DateOnly.MinValue ? dueMonth.AddMonths(-1) : dueMonth;
    public DateOnly? DueDate(DateOnly dueMonth) => ExpectedDay is int day ? PaydayPlanning.OnDay(dueMonth, day) : null;
}

public static class MonthlyFixedCosts
{
    // Some existing schedules described the invoice offset in their display name.
    private const string PreviousMonthSuffix = " (previous month)";
    public static bool BillsPreviousMonth(RecurringRevision revision) =>
        revision.BillsPreviousMonth ?? revision.Name.EndsWith(PreviousMonthSuffix, StringComparison.OrdinalIgnoreCase);
    public static string DisplayName(RecurringRevision revision) =>
        revision.BillsPreviousMonth is null && revision.Name.EndsWith(PreviousMonthSuffix, StringComparison.OrdinalIgnoreCase)
            ? revision.Name[..^PreviousMonthSuffix.Length] : revision.Name;

    public static IReadOnlyList<MonthlyFixedCostEntry> ForMonth(FinanceProfile profile, DateOnly date)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var rows = new List<MonthlyFixedCostEntry>();
        foreach (var item in profile.Items.Where(i => i.Kind == RecurringItemKind.FixedCost))
        {
            if (item.At(month) is not { Active: true } template || !template.ChargesIn(month)) continue;
            var saved = profile.FixedCostOverrides.SingleOrDefault(o => o.Id == MonthlyFixedCostOverride.Key(item.Id, month));
            var adjusted = saved?.AmountChf is not null;
            var paid = profile.FixedCostStatuses.FirstOrDefault(s => s.ItemId == item.Id && s.Month == month && s.Paid);
            var source = saved?.OverridesAccount == true ? saved.AccountId : template.AccountId;
            rows.Add(new(item.Id, DisplayName(template), template.AmountChf, saved?.AmountChf ?? template.AmountChf,
                template.ExpectedDay, adjusted, adjusted ? saved!.Note : "", paid is null ? source : paid.AccountId, BillsPreviousMonth(template))
                { IsSubscription = item.IsSubscription });
        }
        return rows;
    }

    public static IEnumerable<(DateOnly Date, decimal Amount)> Posted(FinanceProfile profile, Guid? accountId, DateOnly start, DateOnly end) =>
        Postings(profile, accountId, start, end).Select(p => (p.Date, p.Amount));

    public static IEnumerable<(DateOnly Date, decimal Amount, string Name)> Postings(FinanceProfile profile, Guid? accountId, DateOnly start, DateOnly end) =>
        PostedInvoices(profile, start, end).Where(p => p.Status.AccountId == accountId)
            .Select(p => (p.Date, p.Cost.Amount, p.Cost.Name));

    internal static IEnumerable<(DateOnly Date, MonthlyFixedCostEntry Cost, FixedCostStatus Status)> PostedInvoices(
        FinanceProfile profile, DateOnly start, DateOnly end)
    {
        foreach (var group in profile.FixedCostStatuses.Where(s => s.Paid &&
            (s.PaidOn.HasValue ? s.PaidOn >= start && s.PaidOn <= end : s.Month >= SpendingPeriod.MonthOf(start) && s.Month <= SpendingPeriod.MonthOf(end))).GroupBy(s => s.Month))
        {
            var rows = ForMonth(profile, group.Key).ToDictionary(r => r.ItemId);
            foreach (var status in group)
            {
                if (!rows.TryGetValue(status.ItemId, out var row)) continue;
                var date = status.PaidOn ?? PaydayPlanning.OnDay(group.Key, row.ExpectedDay ?? 31);
                if (date >= start && date <= end) yield return (date, row, status);
            }
        }
    }
}
