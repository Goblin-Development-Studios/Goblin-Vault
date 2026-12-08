using Goblin_Vault.Services;
using Goblin_Vault.Models;

internal static class FundChecks
{
    public static void Run(Action<bool,string> check)
    {
        var savings = new FundAccount(Guid.NewGuid(), "Reserve", 150, false);
        var btc = new FundAccount(Guid.NewGuid(), "Bitcoin", 0, true);
        var monthly = new FundTransfer(Guid.NewGuid(), null, savings.Id, 20, new(2026,1,31), true, null);
        var invest = new FundTransfer(Guid.NewGuid(), null, btc.Id, 100, new(2026,2,1), true, null);
        var move = new FundTransfer(Guid.NewGuid(), savings.Id, btc.Id, 10, new(2026,2,12), false, null);
        var profile = new FinanceProfile { FundAccounts = [savings,btc], FundTransfers = [monthly, invest, move] };
        check(FundBalances.Balance(profile, savings, new(2026,2,27)) == 160 && FundBalances.Balance(profile, savings, new(2026,2,28)) == 180
            && FundBalances.Balance(profile, savings, new(2026,3,30)) == 180, "standing orders count once, clamp in February and return to their original payday");
        check(FundBalances.Balance(profile,btc,new(2026,3,1)) == 210 && FundBalances.FromSpending(profile,new(2026,2,5)) == 120,
            "target-free investments accumulate at cost and an internal transfer does not reduce monthly spending money twice");
        check((monthly with { Until = new(2026,2,20) }).CountThrough(new(2028,1,1)) == 1 && monthly.CountThrough(new(2025,12,31)) == 0, "ended schedules retain only past transfers and future schedules do not affect balances");
        var groceries = new Category { Name = "Food" };
        Transaction Receipt(string shop) => new() { Merchant=shop, Category=groceries, ReviewStatus=ReviewStatus.Approved,
            Items=[new() { ProductName="Banana",AmountChf=.32m },new(){ProductName="Sandwich",AmountChf=2.5m}],AmountChf=2.80m,RoundingChf=-.02m };
        var purchases=new[]{Receipt("Denner"),Receipt("Coop")};
        check(ProductSpending.Filter(purchases,"denner","Food","banan").Single().Amount==.32m
            && ProductSpending.Filter(purchases,"Coop",null,null).Single().Amount==2.80m
            && !ProductSpending.Filter(purchases,null,"Travel","Banana").Any(), "store, category and item filters intersect; product totals preserve prices before receipt rounding");
    }
}
