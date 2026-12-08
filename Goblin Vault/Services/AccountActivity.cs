using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record BankEntry(DateOnly Date, string Name, decimal Change);
public sealed record StatementLine(BankEntry Entry, decimal Balance);

public static class AccountActivity
{
    public static IReadOnlyList<StatementLine> Lines(FinanceProfile profile, Guid? account, DateOnly through,
        IEnumerable<Transaction> transactions, PaymentBook book, IEnumerable<SavingsGoalMovement> goals)
    {
        var fund = account == null ? null : profile.FundAccounts.Single(a => a.Id == account);
        var bank = account == null ? profile.MainAccount : null;
        if (bank == null && fund == null) return [];
        var opening = bank?.OpeningDate ?? fund?.ClosingDate ?? DateOnly.MinValue;
        if (opening > through) return [];
        var afterClose = bank?.IsClosingBalance == true || fund?.ClosingDate != null;
        var start = afterClose ? opening.AddDays(1) : opening;
        var rows = new List<BankEntry>();
        void Post(DateOnly date, string name, decimal signed)
        {
            if (date >= start && date <= through && signed != 0) rows.Add(new(date, name, signed));
        }
        Guid? Resolve(Guid? id) => profile.FundAccounts.Any(f => f.Id == id) ? id : null;
        string Name(Guid? id) => profile.FundAccounts.FirstOrDefault(f => f.Id == id)?.Name ?? profile.MainAccount?.Name ?? L.T("Main bank account");
        if (account == null)
            foreach (var r in profile.IncomeReceipts) Post(r.ReceivedOn, r.Name, r.Amount);
        foreach (var p in profile.IncomingPayments.Where(p => p.AccountId == account))
            Post(p.Date, string.IsNullOrEmpty(p.Note) ? L.T(p.Kind.ToString()) : p.Note, p.Amount);
        var postedBills = book.History.Select(h => h.Id).ToHashSet();
        foreach (var t in transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && !postedBills.Contains(t.Id) && Resolve(t.AccountId) == account))
            Post(t.DateIsMonthOnly ? PaydayPlanning.OnDay(t.Date, 31) : t.Date, t.CounterpartyDisplay, -t.AmountChf);
        foreach (var b in book.Posted(transactions))
            Post(b.PaidDate, b.Name, -(b with { AccountId = Resolve(b.AccountId) }).Debit(account));
        foreach (var f in MonthlyFixedCosts.Postings(profile, account, start, through))
            Post(f.Date, f.Name, -f.Amount);
        foreach (var plan in book.Plans)
        foreach (var move in plan.SetAsides.Where(m => m.From == account || m.To == account))
            Post(move.Date, plan.Name, move.To == account ? move.Amount : -move.Amount);
        foreach (var g in goals) Post(g.Date, g.GoalName, g.BankChange(account));
        foreach (var transfer in profile.FundTransfers.Where(t => t.To == account || t.From == account))
        {
            var first = start == DateOnly.MinValue ? 0 : transfer.CountThrough(start.AddDays(-1));
            var count = transfer.CountThrough(through);
            for (var i = first; i < count; i++)
            {
                var date = transfer.Pattern?.At(transfer.First, i) ?? transfer.First.AddMonths(i);
                Post(date, Name(transfer.From) + " → " + Name(transfer.To), transfer.To == account ? transfer.Amount : -transfer.Amount);
            }
        }
        var running = bank?.OpeningBalance ?? fund!.OpeningBalance;
        if (fund?.Investment == true)
        {
            foreach (var trade in FundBalances.TradeCash(profile, fund.Id))
            {
                if (trade.Date is DateOnly date && date >= start) Post(date, trade.Name, trade.Amount);
                else running += trade.Amount;
            }
        }
        var lines = new List<StatementLine> { new(new(opening, L.T("Opening balance"), 0), running) };
        foreach (var row in rows.OrderBy(r => r.Date))
        {
            running += row.Change;
            lines.Add(new(row, running));
        }
        return lines;
    }
}
