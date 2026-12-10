using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class PostedChargesView
{
    internal static View Build(FinanceProfile profile, PaymentBook book, Guid source, string name)
    {
        var charges = new List<(DateOnly SortDate, string Date, string Name, decimal Amount, Guid? Account)>();
        bool Matches(Guid id, string other) => id == source || string.Equals(name.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);
        foreach (var group in profile.FixedCostStatuses.Where(s => s.Paid).GroupBy(s => s.Month))
        {
            var monthly = MonthlyFixedCosts.ForMonth(profile, group.Key).ToDictionary(r => r.ItemId);
            foreach (var paid in group)
            {
                if (!monthly.TryGetValue(paid.ItemId, out var cost) || !Matches(paid.ItemId, cost.Name)) continue;
                var date = paid.PaidOn is DateOnly posted ? L.Date(posted) : L.Month(group.Key);
                if (cost.BillsPreviousMonth) date = MonthlyFixedCostEditor.InvoiceDetails(cost, group.Key) +
                    (paid.PaidOn.HasValue ? " · " + L.F($"Paid on {date}") : "");
                charges.Add((paid.PaidOn ?? group.Key, date, cost.Name, cost.Amount, paid.AccountId));
            }
        }
        foreach (var paid in book.History.Where(r => Matches(r.PlanId, r.Name)))
            charges.Add((paid.PaidDate, L.Date(paid.PaidDate), paid.Name, paid.AmountChf, paid.AccountId));
        var rows = charges.OrderByDescending(c => c.SortDate).ThenBy(c => c.Name).ToArray();
        var list = Stack();
        var pager = new PagingFooter();
        var index = 0;
        void Render()
        {
            list.Clear();
            if (rows.Length == 0) list.Add(Text(L.T("No posted charges yet."), 15, Muted));
            foreach (var row in rows.Skip(index).Take(5))
            {
                var account = profile.FundAccounts.FirstOrDefault(a => a.Id == row.Account)?.Name ?? profile.MainAccount?.Name ?? L.T("Main bank account");
                list.Add(Card(Text($"{row.Name} · {L.Money(row.Amount)}", 16, bold: true), Text($"{row.Date} · {account}", 14, Muted)));
            }
            pager.UpdateRange(index, Math.Min(5, rows.Length - index), rows.Length);
        }
        pager.PageRequested += change => { index += change * 5; Render(); };
        Render();
        return Stack(Text(L.T("Posted charges"), 18, bold: true), list, pager);
    }
}
