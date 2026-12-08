using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

internal static class HistoricalPlanChecks
{
    public static void Run(Action<bool,string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "history-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var july = new DateOnly(2025, 7, 1);
            var profile = new FinanceProfile { Categories = [new() { Name = "Other" }], HistoricalSavings = [
                new() { Id = Guid.NewGuid(), Month = july, Name = "Taxes", AmountChf = 250, WasSetAside = true, SourceRef = "2025!O15" },
                new() { Id = Guid.NewGuid(), Month = july.AddMonths(1), Name = "Taxes", AmountChf = 300, SourceRef = "2025!R15" },
                new() { Id = Guid.NewGuid(), Month = july.AddMonths(1), Name = "Insurance", AmountChf = 600, IsTarget = true, OpenChf = 50, SourceRef = "2025!R43" }
            ] };
            var path = Path.Combine(root, "profile.json");
            File.WriteAllText(path, JsonSerializer.Serialize(profile));
            var store = new FinanceProfileStore(path, new());
            check(store.Error == "" && store.Profile.HistoricalSavings.Count == 3, "historical savings snapshot survives profile loading");
            check(store.ForMonth(july).GoalSaving == 250 && store.ForMonth(july.AddMonths(1)).GoalSaving == 300
                && store.ForMonth(new(2026, 10, 1)).GoalSaving == 0, "historical allocations apply only to their own month and exclude target amounts");
            var year = YearReport.Build(store, new(), [], 2025);
            var tax = year.Single(r => r.IsSavingAllocation && r.Label == "Taxes");
            check(tax.Values[6] == 250 && tax.Paid![6] == true && tax.Values[7] == 300 && tax.Paid![7] == false,
                "year view preserves named saving allocations and their green set-aside marks");
            check(year.Single(r => r.Label == "Total fixed costs").Total == 0 && year.Single(r => r.Label == "Total expenses logged").Total == 0,
                "imported savings plans do not become fixed costs or logged purchases");
            check(year.Single(r => r.Label == "After saving set-asides").Values[6] == -250
                && year.Single(r => r.Label == "After saving set-asides").Values[7] == -300,
                "worksheet remainder subtracts each month's saving allocations once and excludes target balances");
            check(year.Single(r => r.Label == "Insurance").Values[7] == 600
                && year.Any(r => r.Values[7] == 50 && r.Label.StartsWith("Insurance")), "year view retains original saving target and remaining balance separately");
            check(!YearReport.Build(store, new(), [], 2026).Any(r => r.IsSavingAllocation), "historical plans never carry into another year");
            store.SaveName("Updated account");
            check(new FinanceProfileStore(path, new()).Profile.HistoricalSavings.Count == 3, "ordinary profile edits retain imported plan details");
            var unknown = new Transaction { Date = july, DateIsMonthOnly = true, AmountChf = 45.75m, Description = "Rest", ReviewStatus = ReviewStatus.Approved };
            var roundtrip = JsonSerializer.Deserialize<StoredTransactionRecord>(JsonSerializer.Serialize(StoredTransactionRecord.FromTransaction(unknown)))!.ToTransaction([]);
            check(roundtrip.DateIsMonthOnly && roundtrip.DateDisplay == L.Month(july), "month-only expense displays no invented day and survives storage");
            check(PersonalFinanceMath.EverydaySpend([roundtrip], july) == 45.75m
                && ProductSpending.Build([roundtrip]).UnitemizedAmount == 45.75m, "unknown monthly spending counts in the month without inventing a product");
            var old = JsonSerializer.Deserialize<StoredTransactionRecord>("{\"Date\":\"2025-07-25\"}")!.ToTransaction([]);
            check(!old.DateIsMonthOnly, "legacy expenses retain exact dates by default");

            var december = new DateOnly(2025, 12, 1);
            var january = december.AddMonths(1);
            var closed = YearReport.MonthEnds(store, new(), [roundtrip], 2025);
            check(!closed.ContainsKey(july.AddMonths(-1)) && closed[july].Remaining == -295.75m,
                "empty months stay blank and month-only expenses and saving allocations reduce the worksheet remainder");
            store.SaveItem(null, RecurringItemKind.Income, december, "Salary", 1200);
            store.SaveItem(null, RecurringItemKind.FixedCost, december, "Rent", 400);
            store.SetMainAccount(new("Bank", 5000, december));
            store.SavePreferences(january, 20, 150);
            var payment = new PaymentRecord { Name = "Tax", DueDate = january, PaidDate = january, AmountChf = 100, FromSavingsChf = 40 };
            var book = new PaymentBook { History = [payment], Plans = [new() { Name = "Phone", AmountChf = 30, FirstDueDate = january, RepeatMonths = 1 }] };
            var expenses = new[] {
                new Transaction { Date = january, AmountChf = 50, ReviewStatus = ReviewStatus.Approved },
                new Transaction { Id = payment.Id, Date = january, AmountChf = 100, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved }
            };
            var next = YearReport.MonthEnds(store, book, expenses, 2026);
            check(next[december].Remaining == 800 && next[january].Everyday == 50 && next[january].Commitments == 510
                && next[january].TotalAllocated == 560 && next[january].Remaining == 640,
                "January compares with December and deducts the unfunded bill, monthly bill, rent and set-asides once, excluding bank capital and budget limits");
            check(decimal.Round(WorksheetMonth.ComparisonRate(70.82m, 2.95m)!.Value, 6) == 0.958345m
                && decimal.Round(WorksheetMonth.ComparisonRate(70.57m, 70.82m)!.Value, 6) == -0.003543m
                && WorksheetMonth.ComparisonRate(50, 50) == 0 && WorksheetMonth.ComparisonRate(0, 50) == null
                && WorksheetMonth.ComparisonRate(70, -10) == null, "worksheet reproduces the Excel comparisons and handles flat, zero and negative amounts");
        }
        finally { Directory.Delete(root, true); }
    }
}
