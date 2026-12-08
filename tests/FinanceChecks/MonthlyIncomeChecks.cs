using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class MonthlyIncomeChecks
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "artifacts"));
        var folder = Path.Combine(root, "monthly-income-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "profile.json");
        try
        {
            var store = new FinanceProfileStore(path, new() { Categories = [new() { Name = "Food" }] });
            var october = new DateOnly(2026, 10, 15);
            store.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Salary", 1000, expectedDay: 25);
            var salary = store.Profile.Items.Single().Id;
            store.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Side income", 200, expectedDay: 23);
            var side = store.Profile.Items.Single(i => i.Id != salary).Id;
            check(store.ForMonth(october).Income == 1200 && store.Profile.IncomeOverrides.Count == 0,
                "unedited months inherit usual income without creating monthly records");
            store.SaveIncomeMonth(october, [new(salary, 800, "Military service")]);
            check(store.ForMonth(october).Income == 1000 && store.ForMonth(october.AddMonths(-1)).Income == 1200
                && store.ForMonth(october.AddMonths(1)).Income == 1200,
                "a salary adjustment changes only its calendar month and leaves other income intact");
            check(store.Profile.Items.Single(i => i.Id == salary).At(october)!.AmountChf == 1000
                && store.Profile.IncomeOverrides.Single().Month == new DateOnly(2026, 10, 1),
                "monthly entry preserves the template and normalizes its month");
            store.SaveItem(salary, RecurringItemKind.Income, new(2026, 11, 1), "Salary", 1100, expectedDay: 25);
            check(store.ForMonth(october).Income == 1000 && store.ForMonth(october.AddMonths(1)).Income == 1300
                && store.ForMonth(october.AddMonths(-1)).Income == 1200,
                "a permanent raise affects later defaults without replacing saved monthly income");
            var year = YearReport.Build(store, new(), [], 2026);
            check(year.Single(r => r.IncomeId == salary).Values[9] == 800
                && year.Single(r => r.IncomeId == salary).IncomeAdjusted![9]
                && !year.Single(r => r.IncomeId == salary).IncomeAdjusted![10]
                && year.Single(r => r.Label == "Total income").Total == 14400
                && year.Single(r => r.Label == "Income − fixed costs − logged expenses").Values[9] == 1000,
                "yearly income rows, adjustment labels, totals and monthly position use monthly amounts");
            var tax = new PaymentPlan { Name = "Tax", AmountChf = 2300, FirstDueDate = new(2026, 12, 1), DueMonthOnly = true };
            var plan = PaydayPlanning.ForBill(tax, store.Profile, october);
            check(plan.Installments.Sum(i => i.ExpectedIncome) == 2300
                && plan.Installments.Single(i => i.Date == new DateOnly(2026, 10, 25)).Amount == 800,
                "payday planning weights contributions using the adjusted monthly salary");
            store.SaveIncomeMonth(october, [new(salary, 0, "Unpaid leave")]);
            check(store.ForMonth(october).Income == 200
                && PaydayPlanning.Income(store.Profile, new(2026, 10, 1), new(2026, 10, 31)).Single().Amount == 200,
                "zero salary is an explicit amount and is not counted as an available payday");
            check(store.Profile.IncomeOverrides.Count == 1, "editing the same month replaces one stable record");
            store.SaveIncomeMonth(october, [new(salary, null)]);
            check(store.ForMonth(october).Income == 1200 && !MonthlyIncome.ForMonth(store.Profile, october).Single(i => i.ItemId == salary).IsAdjusted
                && store.Profile.IncomeOverrides.Single().Note == "",
                "restoring usual income clears the monthly note and retains a syncable reset");
            store.SaveIncomeMonth(october, [new(salary, 1000)]);
            store.SaveItem(salary, RecurringItemKind.Income, new(2026, 10, 1), "Salary", 1050, expectedDay: 25);
            check(store.ForMonth(october).Income == 1200 && MonthlyIncome.ForMonth(store.Profile, october).Single(i => i.ItemId == salary).DefaultAmount == 1050,
                "a saved monthly amount remains fixed even when that month's template is corrected");
            store.SaveIncomeMonth(october, [new(salary, 800, "Sick days"), new(side, 50)]);
            store = new FinanceProfileStore(path, new());
            check(store.ForMonth(october).Income == 850 && store.Profile.IncomeOverrides.Count == 2
                && MonthlyIncome.ForMonth(store.Profile, october).Single(i => i.ItemId == salary).Note == "Sick days",
                "multiple monthly amounts and notes survive restart");
            void Reject(Action action, string label)
            {
                var before = File.ReadAllText(path); var rejected = false;
                try { action(); } catch (ArgumentException) { rejected = true; }
                check(rejected && File.ReadAllText(path) == before, label);
            }
            Reject(() => store.SaveIncomeMonth(october, [new(salary, 900), new(side, -1)]), "invalid multi-income changes cannot partially save");
            Reject(() => store.SaveIncomeMonth(october, [new(salary, 1.001m)]), "monthly income rejects sub-cent amounts");
            Reject(() => store.SaveIncomeMonth(october, [new(salary, 1), new(salary, 2)]), "monthly income rejects duplicate source edits");
            Reject(() => store.SaveIncomeMonth(new(2025, 12, 1), [new(salary, 1)]), "income before its starting month cannot be adjusted");
            Reject(() => store.SaveIncomeMonth(october, [new(Guid.NewGuid(), 1)]), "unknown income source cannot be adjusted");
            Reject(() => store.SaveIncomeMonth(october, [new(salary, 1, new string('x', 301))]), "overlong income notes cannot overwrite saved data");
            var old = JsonSerializer.SerializeToNode(store.Profile)!.AsObject(); old.Remove("IncomeOverrides");
            var legacy = old.Deserialize<FinanceProfile>()!;
            FinanceProfileStore.Validate(legacy);
            check(legacy.IncomeOverrides.Count == 0 && MonthlyIncome.ForMonth(legacy, october).Sum(i => i.Amount) == 1250,
                "existing profiles without monthly records keep their recurring defaults");
            var baseline = JsonSerializer.SerializeToNode(store.Profile)!;
            var snapshot = store.Profile;
            store.SaveIncomeMonth(new(2026, 11, 1), [new(salary, 950)]);
            var local = JsonSerializer.SerializeToNode(store.Profile)!;
            store.ReplaceFromCloud(snapshot);
            store.SaveIncomeMonth(new(2026, 12, 1), [new(salary, 700)]);
            var remote = JsonSerializer.SerializeToNode(store.Profile)!;
            var merged = AccountMerge.Merge(baseline, local, remote)!.Deserialize<FinanceProfile>()!;
            check(MonthlyIncome.ForMonth(merged, new(2026, 11, 1)).Single(i => i.ItemId == salary).Amount == 950
                && MonthlyIncome.ForMonth(merged, new(2026, 12, 1)).Single(i => i.ItemId == salary).Amount == 700,
                "monthly edits on two devices merge independently by month");
            store.ReplaceFromCloud(snapshot); store.SaveIncomeMonth(october, [new(salary, null)]);
            var reset = JsonSerializer.SerializeToNode(store.Profile)!;
            var resetMerged = AccountMerge.Merge(baseline, reset, baseline)!.Deserialize<FinanceProfile>()!;
            check(MonthlyIncome.ForMonth(resetMerged, october).Single(i => i.ItemId == salary).Amount == 1050,
                "restoring the default propagates through the account merge");
            store.ReplaceFromCloud(snapshot); store.SaveIncomeMonth(october, [new(salary, 999)]);
            var conflict = false;
            try { AccountMerge.Merge(baseline, reset, JsonSerializer.SerializeToNode(store.Profile)); }
            catch (AccountConflictException) { conflict = true; }
            check(conflict, "resetting and changing the same month's income on different devices requires resolution");
            var variableStore = new FinanceProfileStore(Path.Combine(folder, "variable.json"), new() { Categories = store.Profile.Categories });
            variableStore.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Variable pay", 0, expectedDay: 25);
            variableStore.SaveIncomeMonth(october, [new(variableStore.Profile.Items.Single().Id, 500)]);
            var variablePlan = PaydayPlanning.ForBill(tax, variableStore.Profile, october);
            check(variablePlan.UsesPaydays && variablePlan.Installments.Single().ExpectedIncome == 500,
                "a positive monthly entry with a zero default still participates in payday planning");
        }
        finally
        {
            if (!Path.GetFullPath(folder).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected test path");
            Directory.Delete(folder, true);
        }
    }
}
