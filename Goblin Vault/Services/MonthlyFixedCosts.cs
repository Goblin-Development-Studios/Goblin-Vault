using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record MonthlyFixedCostEntry(Guid ItemId, string Name, decimal DefaultAmount,
    decimal Amount, int? ExpectedDay, bool IsAdjusted, string Note, Guid? AccountId = null);

public static class MonthlyFixedCosts
{
    public static IReadOnlyList<MonthlyFixedCostEntry> ForMonth(FinanceProfile profile, DateOnly date)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var rows = new List<MonthlyFixedCostEntry>();
        foreach (var item in profile.Items.Where(i => i.Kind == RecurringItemKind.FixedCost))
        {
            if (item.At(month) is not { Active: true } template) continue;
            var saved = profile.FixedCostOverrides.SingleOrDefault(o => o.Id == MonthlyFixedCostOverride.Key(item.Id, month));
            var adjusted = saved?.AmountChf is not null;
            var paid = profile.FixedCostStatuses.FirstOrDefault(s => s.ItemId == item.Id && s.Month == month && s.Paid);
            var source = saved?.OverridesAccount == true ? saved.AccountId : template.AccountId;
            rows.Add(new(item.Id, template.Name, template.AmountChf, saved?.AmountChf ?? template.AmountChf,
                template.ExpectedDay, adjusted, adjusted ? saved!.Note : "", paid is null ? source : paid.AccountId));
        }
        return rows;
    }

    public static IEnumerable<(DateOnly Date, decimal Amount)> Posted(FinanceProfile profile, Guid? accountId, DateOnly start, DateOnly end) =>
        Postings(profile, accountId, start, end).Select(p => (p.Date, p.Amount));

    public static IEnumerable<(DateOnly Date, decimal Amount, string Name)> Postings(FinanceProfile profile, Guid? accountId, DateOnly start, DateOnly end)
    {
        foreach (var group in profile.FixedCostStatuses.Where(s => s.Paid && s.AccountId == accountId &&
            (s.PaidOn.HasValue ? s.PaidOn >= start && s.PaidOn <= end : s.Month >= SpendingPeriod.MonthOf(start) && s.Month <= SpendingPeriod.MonthOf(end))).GroupBy(s => s.Month))
        {
            var rows = ForMonth(profile, group.Key).ToDictionary(r => r.ItemId);
            foreach (var status in group)
            {
                if (!rows.TryGetValue(status.ItemId, out var row)) continue;
                var date = status.PaidOn ?? PaydayPlanning.OnDay(group.Key, row.ExpectedDay ?? 31);
                if (date >= start && date <= end) yield return (date, row.Amount, row.Name);
            }
        }
    }
}
