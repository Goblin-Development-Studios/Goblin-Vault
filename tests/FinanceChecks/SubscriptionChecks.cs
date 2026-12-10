using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class SubscriptionChecks
{
    internal static void Run(string root, Action<bool,string> check, Action<Action,string> throws)
    {
        var path = Path.Combine(root, "subscriptions-ledger.json");
        var start = new DateOnly(2025, 11, 1);
        var month = start.AddMonths(1);
        var store = new FinanceProfileStore(path, new() { Categories = [new() { Name = "Other" }], SpendingCycle = new(23) });
        var account = new FundAccount(Guid.NewGuid(), "Card", 100, false) { Spending = true };
        store.SaveFund(account);
        store.SaveItem(null, RecurringItemKind.FixedCost, start, "Rent", 900, expectedDay: 25);
        store.SaveItem(null, RecurringItemKind.FixedCost, start, "Plus", 25, expectedDay: 30, accountId: account.Id, billsPreviousMonth: true);
        var id = store.Profile.Items.Last().Id;
        store.SaveFixedCostMonth(start, [new(id, 19.4m)]);
        store.SetFixedCostPaid(id, start, true, month.AddDays(5));
        var before = MonthlySpendingMoney.Build(store, [], new(), [], month.AddDays(6));
        store.MoveSubscription(id, true);
        store.MoveSubscription(id, true);
        store = new FinanceProfileStore(path, new());
        var after = MonthlySpendingMoney.Build(store, [], new(), [], month.AddDays(6));
        var entry = MonthlyFixedCosts.ForMonth(store.Profile, start).Single(c => c.IsSubscription);
        check(after.Left == before.Left && after.Subscriptions == 19.4m && entry.ItemId == id && entry.AccountId == account.Id
            && entry.InvoiceMonth(start) == start.AddMonths(-1) && entry.IsAdjusted && store.Profile.FixedCostStatuses.Single().PaidOn == month.AddDays(5),
            "moving an invoice to subscriptions preserves payment date, adjustment, billing month, account and balance after reload");
        var posted = ActivityLedger.Events(store.Profile, [], new(), [], start, month.AddDays(6)).Single();
        check(posted.Kind == MovementKind.Subscription && posted.ChangeFor(account.Id) == -19.4m,
            "subscription posts once to the selected account and appears in its own Activity filter");
        var year = YearReport.Build(store, new(), [], month.Year);
        check(year.Single(r => r.Label == "Total fixed costs").Values[11] == 900
            && year.Single(r => r.Label == "Total subscriptions").Values[11] == 19.4m
            && year.Single(r => r.IsSubscription).Paid![11] == true && year.Single(r => r.IsSubscription).SourceMonths![11] == start
            && year.Single(r => r.IsSubscription).InvoiceMonths![11] == start.AddMonths(-1)
            && YearReport.MonthEnds(store, new(), [], month.Year)[month].Commitments == 919.4m,
            "worksheet separates fixed and subscription invoices and keeps a paid invoice editable by source month");
        throws(() => store.SaveItem(id, RecurringItemKind.FixedCost, start, "Plus", 240, expectedDay: 30, billing: new(12)),
            "cadence edits cannot hide a previously posted invoice");
        store.MoveSubscription(id, false);
        check(store.Profile.FixedCostStatuses.Single().Paid && !store.Profile.Items.Any(i => i.IsSubscription),
            "moving back preserves the original posting");

        var trial = month.AddMonths(2).AddDays(17);
        store.SaveItem(null, RecurringItemKind.FixedCost, month, "Music", 99, expectedDay: 18, billing: new(2, 7, trial));
        var music = store.Profile.Items.Last().Id;
        check(!MonthlyFixedCosts.ForMonth(store.Profile, month).Any(c => c.IsSubscription)
            && MonthlyFixedCosts.ForMonth(store.Profile, trial).Single(c => c.IsSubscription).Amount == 99
            && YearReport.Build(store, new(), [], trial.Year).Single(r => r.Label == "Total subscriptions").Total == 99,
            "a trial is free before its first charge, with an annual subscription appearing only in its renewal month");
        check(SubscriptionPlanner.Next(store.Profile, month).Single() is { Trial: true, Deadline: var deadline }
            && deadline == trial.AddDays(-7) && SubscriptionPlanner.Reminders(store.Profile, trial.AddDays(-10)).Count() == 1
            && !SubscriptionPlanner.Reminders(store.Profile, trial.AddDays(-16)).Any(),
            "renewal reminders use the cancellation deadline and trial date");
        check(SubscriptionPlanner.Forecast(store.Profile, month)[music] == 99
            && SubscriptionPlanner.Forecast(store.Profile, month, trial.AddDays(-6)).GetValueOrDefault(music) == 0,
            "potential savings exclude renewals past their cancellation deadline");
        throws(() => store.SetFixedCostPaid(music, month, true, month), "trial months cannot be accidentally marked paid");

        var future = new DateOnly(DateTime.Today.Year + 1, 1, 1);
        var repeat = new RecurringExpense { Id = Guid.NewGuid(), First = future, OriginalDate = future, Merchant = "Shop",
            Description = "Lunch", AmountChf = 10, Frequency = ExpenseFrequency.Weekly };
        var logged = new Transaction { Id = repeat.ExpenseId(future), OriginalSourceRef = repeat.SourceRef(), Merchant = "Shop",
            AmountChf = 8, ReviewStatus = ReviewStatus.Approved, Date = future.AddDays(1) };
        var oneOff = new Transaction { Merchant = "Shop", AmountChf = 4, Date = future, ReviewStatus = ReviewStatus.Approved };
        var data = new[] { logged, oneOff };
        var fresh = new FinanceProfileStore(Path.Combine(root, "repeat-report.json"), new() { Categories = [new() { Name = "Other" }] });
        var report = YearReport.Build(fresh, new(), data, future.Year, purchases: [repeat]);
        decimal January(string label) => report.Single(r => r.Label == label).Values[0] ?? 0;
        check(January("Everyday expenses") == 4 && January("Recurring expenses logged") == 8
            && January("Planned recurring expenses") == 40 && January("Total recurring expenses") == 48 && January("Total expenses logged") == 12,
            "a weekly repeat shows four estimates and its actual edited purchase without duplicating the bank debit");
        var close = YearReport.MonthEnds(fresh, new(), data, future.Year, purchases: [repeat])[future];
        check(close.Everyday == 4 && close.Recurring == 48 && close.TotalAllocated == 52,
            "month-end totals count each recorded or planned occurrence once");
        check(YearReport.Build(fresh, new(), data, future.Year).Single(r => r.Label == "Recurring expenses logged").Total == 8,
            "stopping a schedule retains its logged purchases in recurring history");
    }
}
