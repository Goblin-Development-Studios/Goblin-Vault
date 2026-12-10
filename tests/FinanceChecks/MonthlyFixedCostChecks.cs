using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class MonthlyFixedCostChecks
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "artifacts"));
        var folder = Path.Combine(root, "monthly-fixed-cost-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "profile.json");
        try
        {
            CheckOverdueBills(folder, check);
            var store = new FinanceProfileStore(path, new() { Categories = [new() { Name = "Food" }] });
            var october = new DateOnly(2026, 10, 15);
            store.SaveItem(null, RecurringItemKind.FixedCost, new(2026, 1, 1), "Rent", 1200, expectedDay: 1);
            var rent = store.Profile.Items.Single().Id;
            store.SaveItem(null, RecurringItemKind.FixedCost, new(2026, 1, 1), "Phone", 50, expectedDay: 25);
            var phone = store.Profile.Items.Single(i => i.Id != rent).Id;
            store.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Salary", 3000);
            var salary = store.Profile.Items.Single(i => i.Kind == RecurringItemKind.Income).Id;
            check(store.ForMonth(october).FixedCosts == 1250 && store.Profile.FixedCostOverrides.Count == 0,
                "unedited fixed costs use the default template without monthly records");
            store.SaveFixedCostMonth(october, [new(rent, 1100, "One-off discount")]);
            check(store.ForMonth(october).FixedCosts == 1150 && store.ForMonth(october.AddMonths(-1)).FixedCosts == 1250
                && store.ForMonth(october.AddMonths(1)).FixedCosts == 1250,
                "a fixed-cost adjustment changes just its month without affecting another cost");
            check(store.Profile.Items.Single(i => i.Id == rent).At(october)!.AmountChf == 1200
                && store.Profile.FixedCostOverrides.Single().Month == new DateOnly(2026, 10, 1),
                "monthly fixed-cost edit leaves the template intact and uses a calendar month");
            var year = YearReport.Build(store, new(), [], 2026);
            check(year.Single(r => r.FixedCostId == rent).Values[9] == 1100
                && year.Single(r => r.FixedCostId == rent).FixedCostAdjusted![9]
                && !year.Single(r => r.FixedCostId == rent).FixedCostAdjusted![10]
                && year.Single(r => r.Label == "Total fixed costs").Total == 14900
                && year.Single(r => r.Label == "Fixed costs still unpaid").Values[9] == 1150
                && year.Single(r => r.Label == "Income − fixed costs − logged expenses").Values[9] == 1850,
                "year rows, annual totals, unpaid costs and monthly position use adjusted fixed costs");
            check(!store.IsFixedCostPaid(rent, october), "changing a monthly amount does not mark it paid");
            store.SetFixedCostPaid(rent, october, true);
            store.SaveFixedCostMonth(october, [new(rent, 1120)]);
            year = YearReport.Build(store, new(), [], 2026);
            check(store.IsFixedCostPaid(rent, october) && year.Single(r => r.Label == "Fixed costs still unpaid").Values[9] == 50
                && store.ForMonth(october).FixedCosts == 1170,
                "editing a paid cost preserves its paid status and does not double-count it");
            store.SetFixedCostPaid(rent, october, false);
            check(store.ForMonth(october).FixedCosts == 1170 && MonthlyFixedCosts.ForMonth(store.Profile, october).Single(i => i.ItemId == rent).Amount == 1120,
                "undoing paid status retains the adjusted amount");
            store.SaveFixedCostMonth(october, [new(rent, 0, "No charge this month")]);
            check(store.ForMonth(october).FixedCosts == 50 && store.Profile.FixedCostOverrides.Count == 1,
                "zero fixed cost is a valid override and repeated edits keep one record");
            store.SaveItem(rent, RecurringItemKind.FixedCost, new(2026, 11, 1), "Rent", 1300, expectedDay: 1);
            check(store.ForMonth(october).FixedCosts == 50 && store.ForMonth(october.AddMonths(1)).FixedCosts == 1350
                && store.ForMonth(october.AddMonths(-1)).FixedCosts == 1250,
                "a permanent cost increase preserves earlier months and saved monthly amounts");
            store.SaveFixedCostMonth(october, [new(rent, null)]);
            check(store.ForMonth(october).FixedCosts == 1250 && !MonthlyFixedCosts.ForMonth(store.Profile, october).Single(i => i.ItemId == rent).IsAdjusted
                && store.Profile.FixedCostOverrides.Single().Note == "",
                "restoring the fixed-cost default clears its monthly note and adjusted status");
            store.SaveFixedCostMonth(october, [new(rent, 1200)]);
            store.SaveItem(rent, RecurringItemKind.FixedCost, new(2026, 10, 1), "Rent", 1220, expectedDay: 1);
            check(store.ForMonth(october).FixedCosts == 1250, "saved fixed-cost amount survives a correction to its underlying template");
            store.SaveFixedCostMonth(october, [new(rent, 1100, "Discount"), new(phone, 75, "Extra usage")]);
            store = new FinanceProfileStore(path, new());
            check(store.ForMonth(october).FixedCosts == 1175 && store.Profile.FixedCostOverrides.Count == 2
                && MonthlyFixedCosts.ForMonth(store.Profile, october).Single(i => i.ItemId == phone).Note == "Extra usage",
                "monthly fixed costs and notes survive restart");
            void Reject(Action action, string label)
            {
                var before = File.ReadAllText(path); var rejected = false;
                try { action(); } catch (ArgumentException) { rejected = true; }
                check(rejected && File.ReadAllText(path) == before, label);
            }
            Reject(() => store.SaveFixedCostMonth(october, [new(rent, 1000), new(phone, -1)]), "invalid fixed-cost batches cannot partially save");
            Reject(() => store.SaveFixedCostMonth(october, [new(rent, 1.001m)]), "fixed-cost adjustments reject sub-cent amounts");
            Reject(() => store.SaveFixedCostMonth(october, [new(rent, 1), new(rent, 2)]), "fixed-cost adjustments reject duplicate edits");
            Reject(() => store.SaveFixedCostMonth(new(2025, 12, 1), [new(rent, 1)]), "a fixed cost cannot be adjusted before it starts");
            Reject(() => store.SaveFixedCostMonth(october, [new(salary, 1)]), "fixed-cost editor cannot change an income source");
            Reject(() => store.SaveFixedCostMonth(october, [new(rent, 1, new string('x', 301))]), "overlong fixed-cost notes leave saved data intact");
            var old = JsonSerializer.SerializeToNode(store.Profile)!.AsObject(); old.Remove("FixedCostOverrides");
            var legacy = old.Deserialize<FinanceProfile>()!; FinanceProfileStore.Validate(legacy);
            check(legacy.FixedCostOverrides.Count == 0 && MonthlyFixedCosts.ForMonth(legacy, october).Sum(i => i.Amount) == 1270,
                "older profiles keep their fixed-cost defaults after upgrading");
            var snapshot = store.Profile;
            var baseline = JsonSerializer.SerializeToNode(snapshot)!;
            store.SaveFixedCostMonth(new(2026, 11, 1), [new(rent, 1250)]);
            var local = JsonSerializer.SerializeToNode(store.Profile)!;
            store.ReplaceFromCloud(snapshot); store.SaveFixedCostMonth(new(2026, 12, 1), [new(rent, 0)]);
            var merged = AccountMerge.Merge(baseline, local, JsonSerializer.SerializeToNode(store.Profile))!.Deserialize<FinanceProfile>()!;
            check(MonthlyFixedCosts.ForMonth(merged, new(2026, 11, 1)).Single(i => i.ItemId == rent).Amount == 1250
                && MonthlyFixedCosts.ForMonth(merged, new(2026, 12, 1)).Single(i => i.ItemId == rent).Amount == 0,
                "different months' fixed-cost changes merge independently across devices");
            store.ReplaceFromCloud(snapshot); store.SaveFixedCostMonth(october, [new(rent, null)]);
            var reset = JsonSerializer.SerializeToNode(store.Profile)!;
            var resetMerged = AccountMerge.Merge(baseline, reset, baseline)!.Deserialize<FinanceProfile>()!;
            check(MonthlyFixedCosts.ForMonth(resetMerged, october).Single(i => i.ItemId == rent).Amount == 1220,
                "resetting a fixed-cost override propagates through account sync");
            store.ReplaceFromCloud(snapshot); store.SaveFixedCostMonth(october, [new(rent, 999)]);
            var conflict = false;
            try { AccountMerge.Merge(baseline, reset, JsonSerializer.SerializeToNode(store.Profile)); } catch (AccountConflictException) { conflict = true; }
            check(conflict, "resetting and changing the same fixed cost on two devices requires resolution");
            store.ReplaceFromCloud(snapshot); store.SetFixedCostPaid(rent, october, true);
            var paidMerge = AccountMerge.Merge(baseline, local, JsonSerializer.SerializeToNode(store.Profile))!.Deserialize<FinanceProfile>()!;
            check(paidMerge.FixedCostStatuses.Single().Paid && MonthlyFixedCosts.ForMonth(paidMerge, new(2026, 11, 1)).Single(i => i.ItemId == rent).Amount == 1250,
                "paid status and monthly amount changes merge independently");
        }
        finally
        {
            if (!Path.GetFullPath(folder).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test path");
            Directory.Delete(folder, true);
        }
    }

    private static void CheckOverdueBills(string folder, Action<bool, string> check)
    {
        var nov = new DateOnly(2025, 11, 1);
        var dec = nov.AddMonths(1);
        var store = new FinanceProfileStore(Path.Combine(folder, "invoice-periods.json"),
            new() { SpendingCycle = new(23), Categories = [new() { Name = "Other" }] });
        store.SaveItem(null, RecurringItemKind.FixedCost, nov, "Phone (previous month)", 28.95m, expectedDay: 31);
        var id = store.Profile.Items.Single().Id;
        store.SaveFixedCostMonth(nov, [new(id, 59.25m)]);
        store.SetFixedCostCarryFrom(nov.AddDays(22));
        MonthlyFixedCostEntry Charge(DateOnly month) => MonthlyFixedCosts.ForMonth(store.Profile, month).Single();
        decimal Reserved(DateOnly date) => MonthlySpendingMoney.Build(store, [], new(), [], date).FixedCosts;
        check(Charge(nov).Name == "Phone" && Charge(nov).InvoiceMonth(nov) == nov.AddMonths(-1)
            && Charge(nov).DueDate(nov) == nov.AddDays(29) && Charge(dec).DueDate(dec) == dec.AddDays(30),
            "previous-month invoices retain their original due-month keys and handle short months");
        var nextPeriod = dec.AddDays(24);
        check(Reserved(nextPeriod) == 88.20m && !MonthlyFixedCosts.Posted(store.Profile, null, nov, nextPeriod).Any(),
            "an unpaid invoice carries into the next payday period alongside its own bill without debiting capital");
        check(Reserved(dec.AddMonths(1).AddDays(24)) == 117.15m, "three outstanding instalments accumulate individually over consecutive pay periods");
        store.SetFixedCostPaid(id, nov, true, dec.AddDays(5));
        check(Reserved(dec.AddDays(8)) == 59.25m && Reserved(nextPeriod) == 28.95m,
            "a late October invoice paid in December leaves only the November invoice outstanding next period");
        var beforePayday = SpendingPeriod.For(store.Profile, dec.AddDays(9));
        var current = beforePayday.FixedCosts(store.Profile).Single();
        check(current.Cost.InvoiceMonth(current.Month) == nov.AddMonths(-1) && current.Cost.Amount == 59.25m,
            "Home shows the paid October invoice without covering it with next period’s unpaid bill");
        check(SpendingPeriod.For(store.Profile, nextPeriod).FixedCosts(store.Profile).Single().Month == dec,
            "the November invoice appears when its due period starts");
        var salary = Guid.NewGuid();
        var linked = store.Profile with {
            SpendingCycle = new(SalaryId: salary),
            IncomeReceipts = [new(salary, nov, "Salary", 2000, nov.AddDays(22))]
        };
        var received = linked with { IncomeReceipts = [.. linked.IncomeReceipts, new(salary, dec, "Salary", 2000, dec.AddDays(23))] };
        check(!SpendingPeriod.For(linked, dec.AddDays(22)).FixedCosts(linked).Any(r => r.Month == dec)
            && SpendingPeriod.For(received, dec.AddDays(23)).FixedCosts(received).Single().Month == dec,
            "a late salary starts the next bill period on actual receipt");
        store.SetFixedCostPaid(id, dec, true, dec.AddDays(9));
        check(beforePayday.FixedCosts(store.Profile).Count() == 2,
            "a bill actually paid ahead of its due period appears once alongside the previous paid bill");
        var debits = MonthlyFixedCosts.Posted(store.Profile, null, nov, nextPeriod).OrderBy(x => x.Date).ToArray();
        check(Reserved(dec.AddDays(9)) == 88.20m && Reserved(nextPeriod) == 0
            && debits.SequenceEqual(new[] { (dec.AddDays(5), 59.25m), (dec.AddDays(9), 28.95m) })
            && new ExpensePeriodLedger(store.Profile).FixedCosts(dec, dec).Count() == 2,
            "paying November early posts once on the chosen bank date alongside the October payment");
        store.SetFixedCostPaid(id, dec, false);
        store.EndItem(id, dec.AddMonths(1));
        check(Reserved(dec.AddMonths(1).AddDays(24)) == 28.95m, "a stopped subscription still carries an existing unpaid bill");
        store.SaveFixedCostMonth(dec, [new(id, 0)]);
        check(Reserved(dec.AddMonths(1).AddDays(24)) == 0, "removing one occurrence also removes its arrears");
        check(SpendingPeriod.For(store.Profile, nextPeriod).FixedCosts(store.Profile).All(r => r.Month != dec),
            "a removed invoice is absent from the checklist");
        store.SetFixedCostPaid(id, nov, false);
        store.SetFixedCostCarryFrom(dec);
        check(Reserved(nextPeriod) == 0, "older unchecked history before the tracking date cannot create a debt");
        store.SaveItem(id, RecurringItemKind.FixedCost, dec.AddMonths(2), "Phone", 30, expectedDay: 28, billsPreviousMonth: true);
        check(Charge(dec.AddMonths(2)).InvoiceMonth(dec.AddMonths(2)) == dec.AddMonths(1),
            "a renamed bill can explicitly cover the preceding month across year boundaries");
    }
}
