using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

internal static class ExpenseCategoryChecks
{
    public static void Run(string root, Action<bool,string> check, Action<Action,string> throws)
    {
        var region = L.Current;
        try
        {
            L.Apply(region with { Language = "en" });
            var path = Path.Combine(root, "starter-categories.json");
            var initial = new FinanceProfile { Categories = StarterExpenseCategories.Create() };
            var store = new FinanceProfileStore(path, initial);
            var groceries = store.Profile.Categories[0];
            check(store.Profile.Categories.Any(c => c.Name == "Snacks") && store.Profile.Categories.Any(c => c.Name == "Tobacco")
                && groceries.DisplayName == "Groceries", "a fresh account has categories for mixed grocery receipts");
            var stable = JsonSerializer.Serialize(initial.Categories);
            var purchase = new StoredTransactionRecord { Date = "2025-11-23", CategoryId = groceries.Id, CategoryName = "Groceries", AmountChf = 12.95m };
            L.Apply(region with { Language = "de" });
            check(stable == JsonSerializer.Serialize(StarterExpenseCategories.Create()) && !stable.Contains("DisplayName")
                && purchase.ToTransaction(store.Profile.Categories).CategoryName == "Lebensmittel",
                "fresh devices share identical stored category IDs and localize the same purchase on screen");
            store.SaveCategory(groceries.Id, groceries.DisplayName);
            check(store.Profile.Categories[0].Name == "Groceries" && store.Profile.Categories[0].FormerNames.Count == 0,
                "saving an unchanged translated label retains its built-in translations");
            throws(() => store.SaveCategory(null, "Lebensmittel"), "custom categories cannot duplicate a displayed starter label");
            L.Apply(region with { Language = "it" });
            check(groceries.DisplayName == "Alimentari" && StarterExpenseCategories.Other(store.Profile.Categories)?.DisplayName == "Altro",
                "Italian localizes both groceries and the generic expense category");
            check(StarterExpenseCategories.ForKeyword(store.Profile.Categories, "Transportmittel", text => text.ToLowerInvariant())?.Name == "Transport",
                "the workbook public-transport rule resolves the broad starter transport category");
            store.SaveCategory(groceries.Id, "My market");
            store.SaveCategory(null, "Spese personali");
            L.Apply(region with { Language = "en" });
            var legacy = new StoredTransactionRecord { Date="2025-11-23", CategoryName="Lebensmittel", AmountChf=12.95m };
            check(legacy.ToTransaction(store.Profile.Categories).CategoryName == "My market" &&
                store.Profile.Categories.Last().DisplayName == "Spese personali",
                "renamed starters preserve old localized names and custom labels remain as entered");
            store.DeleteCategory(groceries.Id);
            var reloaded = new FinanceProfileStore(path, new FinanceProfile { Categories = StarterExpenseCategories.Create() });
            var historic = legacy.ToTransaction(reloaded.Profile.Categories);
            check(historic.Category is { IsActive:false } && historic.Category.Id == groceries.Id && historic.AmountChf == 12.95m,
                "reopening leaves a removed starter archived and preserves the purchase");
            var translated = new Category { Name="Dining out", FormerNames=["Essen (Auswärts)"] };
            var oldExpense = new StoredTransactionRecord { Date = "2025-04-01", CategoryName="Essen (Auswärts)", AmountChf=17.50m };
            check(oldExpense.ToTransaction([translated]).Category == translated &&
                StoredTransactionRecord.FromTransaction(oldExpense.ToTransaction([translated])).CategoryName == "Dining out",
                "a workbook purchase saved with only a German category name resolves to its English category");
            var existing = new FinanceProfile { Categories=[translated] };
            var oldPath = Path.Combine(root, "existing-categories.json");
            File.WriteAllText(oldPath, JsonSerializer.Serialize(existing));
            check(new FinanceProfileStore(oldPath, initial).Profile.Categories.Single().Id == translated.Id,
                "a returning account keeps its own list without new starters being inserted");
        }
        finally { L.Apply(region); }
    }
}
