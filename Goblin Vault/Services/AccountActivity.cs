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
        var rows = ActivityLedger.Events(profile, transactions, book, goals, start, through)
            .Select(e => new BankEntry(e.Date, e.Name, e.ChangeFor(account ?? Guid.Empty)))
            .Where(e => e.Change != 0);
        var running = bank?.OpeningBalance ?? fund!.OpeningBalance;
        if (fund?.Investment == true)
            running += FundBalances.TradeCash(profile, fund.Id).Where(t => t.Date == null || t.Date < start).Sum(t => t.Amount);
        var lines = new List<StatementLine> { new(new(opening, L.T("Opening balance"), 0), running) };
        foreach (var row in rows.OrderBy(r => r.Date))
        {
            running += row.Change;
            lines.Add(new(row, running));
        }
        return lines;
    }
}
