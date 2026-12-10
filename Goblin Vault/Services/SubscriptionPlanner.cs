using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public static class SubscriptionPlanner
{
    public sealed record Renewal(Guid Id, string Name, DateOnly Month, DateOnly? Date, DateOnly? Deadline, bool Trial);

    // Look beyond the next charge when it has already been paid early. A day
    // is never invented for older subscriptions which only have a due month.
    public static IEnumerable<Renewal> Next(FinanceProfile profile, DateOnly today)
    {
        var first = SpendingPeriod.MonthOf(today);
        var items = profile.Items.Where(i => i.IsSubscription).ToDictionary(i => i.Id);
        var paid = profile.FixedCostStatuses.Where(p => p.Paid).Select(p => p.Id).ToHashSet();
        for (var n = 0; n <= 12 && items.Count > 0; n++)
        {
            var month = first.AddMonths(n);
            foreach (var row in MonthlyFixedCosts.ForMonth(profile, month))
            {
                var due = row.DueDate(month);
                if (row.Amount <= 0 || !items.TryGetValue(row.ItemId, out var item) || due < today ||
                    paid.Contains(FixedCostStatus.Key(row.ItemId, month))) continue;
                var terms = item.At(month)!.Billing;
                var deadline = due?.AddDays(-(terms?.NoticeDays ?? 0));
                yield return new(row.ItemId, row.Name, month, due, deadline, due != null && terms?.FirstCharge == due);
                items.Remove(row.ItemId);
            }
        }
    }

    public static IEnumerable<string> Reminders(FinanceProfile profile, DateOnly today)
    {
        foreach (var next in Next(profile, today))
        {
            if (next.Deadline is not DateOnly deadline || deadline < today || deadline > today.AddDays(7)) continue;
            yield return next.Name + " · " + (next.Trial ? L.T("Free trial") + " · " : "") + L.F($"Cancel by {L.Date(deadline)}");
        }
    }

    public static Dictionary<Guid, decimal> Forecast(FinanceProfile profile, DateOnly month, DateOnly? cancelOn = null)
    {
        var result = new Dictionary<Guid, decimal>();
        var plans = profile.Items.Where(i => i.IsSubscription).ToDictionary(i => i.Id);
        var paid = profile.FixedCostStatuses.Where(s => s.Paid).Select(s => s.Id).ToHashSet();
        for (var i = 0; i < 12; i++)
        {
            var dueMonth = SpendingPeriod.MonthOf(month).AddMonths(i);
            foreach (var charge in MonthlyFixedCosts.ForMonth(profile, dueMonth).Where(c => c.IsSubscription))
            {
                if (cancelOn is DateOnly today)
                {
                    var deadline = (charge.DueDate(dueMonth) ?? dueMonth).AddDays(-(plans[charge.ItemId].At(dueMonth)!.Billing?.NoticeDays ?? 0));
                    if (deadline < today || paid.Contains(FixedCostStatus.Key(charge.ItemId, dueMonth))) continue;
                }
                result[charge.ItemId] = result.GetValueOrDefault(charge.ItemId) + charge.Amount;
            }
        }
        return result;
    }
}
