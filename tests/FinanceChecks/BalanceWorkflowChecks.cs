using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class BalanceWorkflowChecks
{
    internal static void Run(string root, Action<bool,string> check)
    {
        var day = new DateOnly(2026, 1, 8);
        var month = SpendingPeriod.MonthOf(day);
        var savings = new FundAccount(Guid.NewGuid(), "Savings", 0, false);
        var profile = new FinanceProfile { MainAccount = new("Main", 1000, day.AddDays(-1)) { IsClosingBalance = true },
            FundAccounts = [savings], Categories = [new() { Name = "Other" }] };
        var transfer = new SavingsGoalMovement { Date = day, AmountChf = 100, ToAccount = savings.Id, GoalName = "Holiday" };
        var reserved = transfer with { ReservedInAccount = true, ToAccount = null };
        foreach (var movement in new[] { transfer, reserved })
        {
            decimal Total(Guid? account) => AccountActivity.Lines(profile,account,day,[],new(),[movement])[^1].Balance;
            var main = MainAccountStatement.Build(profile, [], new(), [movement], day)!.Balance;
            var fund = FundBalances.Value(profile,savings,day,[],new(),[movement]);
            check(main + fund == 1000 && main == Total(null) && fund == Total(savings.Id), "goal funding reconciles both accounts and preserves total capital");
            check(fund == (movement.ReservedInAccount ? 0 : 100), "only a cash movement changes the destination balance");
        }
        var store = new FinanceProfileStore(Path.Combine(root,"balance-workflows.json"),profile);
        store.SaveItem(null, RecurringItemKind.Income, month, "Salary", 2200, expectedDay:3);
        var report = YearReport.MonthEnds(store,new(),[],day.Year)[month];
        check(report.ConfirmedRemaining == 0 && report.Remaining == 2200, "pending salary is separated from confirmed remaining");
        var start = new DateOnly(2026,2,1);
        store.SaveSpendingCycle(new(23), start);
        var ledger = new ExpensePeriodLedger(store.Profile);
        check(ledger.MonthForDate(new(2026,1,25)) == month && ledger.MonthForDate(new(2026,2,25)) == start.AddMonths(1),
            "changing the period preserves earlier purchases");
        var restored = new FinanceProfileStore(Path.Combine(root,"balance-workflows.json"),profile);
        check(restored.Profile.CycleOn(day).StartDay == 1 && restored.Profile.CycleOn(start).StartDay == 23, "payday revisions survive reopening");
        var broker = new FundAccount(Guid.NewGuid(),"Broker",500,true);
        store.SaveFund(broker);
        var holding = new InvestmentHolding(Guid.NewGuid(),broker.Id,HoldingKind.Stock,"Stock","ABC","SIX",4,100,30,day) { PurchasedOn = day.AddDays(-1) };
        store.SaveHolding(holding);
        var beforeSale = System.Text.Json.JsonSerializer.SerializeToNode(store.Profile)!.AsObject();
        store.SellHolding(holding,2,60,1,day);
        var localSale = System.Text.Json.JsonSerializer.SerializeToNode(store.Profile)!.AsObject();
        var secondSale = localSale.DeepClone().AsObject();
        secondSale["HoldingSales"]![0]!["Id"] = Guid.NewGuid();
        secondSale["HoldingSales"]![0]!["Gross"] = 65m;
        AccountConflictException? saleConflict = null;
        try { AccountSync.MergeProfile(beforeSale, localSale, secondSale, issue => { saleConflict = issue; return null; }); }
        catch (AccountConflictException) { }
        var selectedSale = AccountSync.MergeProfile(beforeSale, localSale, secondSale, issue => issue.SameEdits(saleConflict!) ? "remote" : null);
        check(saleConflict != null && selectedSale!["HoldingSales"]!.AsArray().Count == 1 &&
            (decimal?)selectedSale["HoldingSales"]![0]!["Gross"] == 65, "conflicting offline sales resolve the holding and proceeds together");
        var remaining = store.Profile.Holdings.Single();
        check(remaining.Units == 2 && remaining.Cost == 50 && FundBalances.Breakdown(store.Profile,broker,day,[]) == (459,60),
            "partial sale credits net proceeds and preserves cost on the unsold units");
        store.SellHolding(remaining,2,68,1,day);
        check(store.Profile.Holdings.Count == 0 && FundBalances.Value(store.Profile,broker,day,[]) == 526,
            "full sale leaves cash at actual proceeds after fees");
        var foreign = new ForeignStatement("EUR", 175.75m, .95m, day);
        var euro = savings with { StatementCurrency = foreign, OpeningBalance = foreign.Converted };
        store.SaveFund(euro);
        check(store.Profile.FundAccounts.Single(a => a.Id == euro.Id).StatementCurrency == foreign && foreign.Converted == 166.96m,
            "foreign statement keeps the signed original and exchange rate alongside the converted balance");
        var badRate = false;
        try { store.SaveFund(euro with { OpeningBalance = 166 }); } catch (ArgumentException) { badRate = true; }
        check(badRate, "mismatched statement conversion cannot change capital");
        var brokerRows = AccountActivity.Lines(store.Profile, broker.Id, day, [], new(), []);
        check(brokerRows.Count == 4 && brokerRows[^1].Balance == 526 && brokerRows[1].Entry.Change == -100,
            "broker cash statement posts one purchase and both net sale proceeds");
        ActivityChecks.Run(check);
        check(true, LedgerPerformanceCheck.Run(root));
        var expenses = Enumerable.Range(0,10_000).Select(i => new Transaction { Date = day, AmountChf = 1,
            ReviewStatus = ReviewStatus.Approved, Merchant = "Test shop", Description = "Synthetic purchase" }).ToArray();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var lines = AccountActivity.Lines(profile,null,day,expenses,new(),[]);
        timer.Stop();
        check(lines.Count == 10001 && lines[^1].Balance == -9000, $"10,000 synthetic purchases reconcile ({timer.ElapsedMilliseconds} ms on test host)");
    }
}
