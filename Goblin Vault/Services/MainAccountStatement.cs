using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record MainAccountStatement(decimal CarriedIn, decimal Income, decimal Spending, decimal NetTransfersOut)
{
    public decimal Balance => CarriedIn + Income - Spending - NetTransfersOut;

    public static MainAccountStatement? Build(FinanceProfile profile, IEnumerable<Transaction> expenses, PaymentBook payments,
        IEnumerable<SavingsGoalMovement> contributions, DateOnly through)
    {
        if (profile.MainAccount is not { } account || through < account.OpeningDate) return null;
        if (account.IsClosingBalance && through == account.OpeningDate) return new(account.OpeningBalance, 0, 0, 0);
        var start = account.IsClosingBalance ? account.OpeningDate.AddDays(1) : account.OpeningDate;
        var lastMonth = new DateOnly(through.Year, through.Month, 1);
        var carried = account.OpeningBalance;
        decimal income = 0, spending = 0, transfers = 0;

        void Post(DateOnly date, decimal value, ref decimal current, int sign)
        {
            if (date < start || date > through) return;
            if (date < lastMonth) carried += sign * value;
            else current += value;
        }

        foreach (var receipt in profile.IncomeReceipts)
            Post(receipt.ReceivedOn, receipt.Amount, ref income, 1);
        foreach (var payment in profile.IncomingPayments.Where(p => p.AccountId == null))
            Post(payment.Date, payment.Amount, ref income, 1);

        foreach (var fixedCost in MonthlyFixedCosts.Posted(profile, null, start, through))
            Post(fixedCost.Date, fixedCost.Amount, ref spending, -1);

        var paidBills = payments.History.Select(b => b.Id).ToHashSet();
        foreach (var bill in payments.Posted(expenses))
        {
            var posted = bill.AccountId.HasValue && !profile.FundAccounts.Any(a => a.Id == bill.AccountId) ? bill with { AccountId = null } : bill;
            Post(posted.PaidDate, posted.Debit(null), ref spending, -1);
        }
        foreach (var move in payments.Plans.SelectMany(p => p.SetAsides).Where(s => s.From == null || s.To == null))
            Post(move.Date, move.From == null ? move.Amount : -move.Amount, ref transfers, -1);
        foreach (var row in expenses.Where(t => t.ReviewStatus == ReviewStatus.Approved && (t.AccountId is null || !profile.FundAccounts.Any(a => a.Id == t.AccountId)) && !paidBills.Contains(t.Id)))
            Post(row.DateIsMonthOnly ? PaydayPlanning.OnDay(row.Date, 31) : row.Date, row.AmountChf, ref spending, -1);
        foreach (var contribution in contributions.Where(m => m.TransactionId is null))
            Post(contribution.Date, -contribution.BankChange(null), ref transfers, -1);

        foreach (var transfer in profile.FundTransfers.Where(t => t.From is null || t.To is null))
        {
            var signedAmount = transfer.From is null ? transfer.Amount : -transfer.Amount;
            var countingFrom = lastMonth < start ? start : lastMonth;
            var before = transfer.CountThrough(start.AddDays(-1));
            var beforeMonth = transfer.CountThrough(countingFrom.AddDays(-1));
            carried -= signedAmount * (beforeMonth - before);
            transfers += signedAmount * (transfer.CountThrough(through) - beforeMonth);
        }
        return new(carried, income, spending, transfers);
    }
}
