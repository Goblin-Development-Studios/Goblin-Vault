using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

internal static class ProductChecks
{
    public static void Run(Action<bool, string> check)
    {
        void Reject(Action action, string name)
        {
            try { action(); check(false, name); }
            catch (ArgumentException) { check(true, name); }
        }
        var date = new DateOnly(2026, 10, 15);
        var fees = new OrderFees(3.84m, 2.50m);
        ExpenseItem[] food = [new() { ProductName = "Meal", AmountChf = 48, CategoryName = "Meals" },
            new() { ProductName = "Tea", AmountChf = 16, CategoryName = "Drinks" }];
        var delivery = new Transaction { Date = date, Merchant = "Kitchen", ReviewStatus = ReviewStatus.Approved,
            AmountChf = 70.35m, Items = ProductSpending.Validate(food, 70.35m, .01m, fees), RoundingChf = .01m, Fees = fees };
        var json = JsonSerializer.Serialize(StoredTransactionRecord.FromTransaction(delivery));
        var savedOrder = JsonSerializer.Deserialize<StoredTransactionRecord>(json)!.ToTransaction([]);
        check(savedOrder.Fees == fees && savedOrder.RoundingChf == .01m && savedOrder.AmountChf == 70.35m
            && JsonDocument.Parse(json).RootElement.GetProperty("RoundingChf").GetDecimal() == 6.35m,
            "new readers recover separate fees and rounding while old vaults can reconcile the receipt");
        check(ProductSpending.Groups(savedOrder).Select(g => g.Amount).SequenceEqual(new[] {52.76m,17.59m}) &&
            ProductSpending.Build([savedOrder]) is { TrackedAmount: 64, Products.Count: 2 },
            "fees count in category budgets exactly once and leave individual product prices unchanged");
        Reject(() => ProductSpending.Validate(food, 64m, fees: fees), "fees cannot be silently added above the amount paid");
        Reject(() => ProductSpending.Validate([], 12m, fees: new(-1, 2)), "negative service fees rejected");
        Reject(() => ProductSpending.Validate([], 12m, fees: new(0, 1.004m)), "fractional cent delivery fees rejected");
        Reject(() => ProductSpending.Validate([], 2m, fees: fees), "fees cannot exceed a total-only expense");
        Transaction Expense(decimal total, params ExpenseItem[] items) => new()
        {
            Date = date, Merchant = "Volg", Description = "After lunch", AmountChf = total,
            Items = ProductSpending.Validate(items, total), ReviewStatus = ReviewStatus.Approved,
            ReceiptId = Guid.NewGuid(), ImportBatchId = Guid.NewGuid(), OriginalSourceRef = "test receipt"
        };
        var first = Expense(2.85m, new ExpenseItem { ProductName = "  Cola   Zero 500 ml ", AmountChf = 2.85m });
        var chocolate = new ExpenseItem { ProductName = "High Prot Choc 500ml", AmountChf = 3.20m };
        var banana = new ExpenseItem { ProductName = "Proteinshake Banane 330ml", AmountChf = 1.80m };
        Transaction Shop(string name, ExpenseItem item) => new() { Merchant = name, Date = date, AmountChf = item.AmountChf,
            ReviewStatus = ReviewStatus.Approved, Items = [item] };
        var shakes = new[] { Shop("Denner", chocolate), Shop("Lidl", banana) };
        var shakeLines = ProductSpending.Filter(shakes, null, null, "Protein shake").ToArray();
        var group = ProductSpending.BuildFiltered(shakeLines, byProductGroup: true).Products.Single();
        check(group.Amount == 5 && group.Purchases.SelectMany(p => p.Items).ToHashSet().SetEquals([chocolate, banana])
            && ProductSpending.BuildFiltered(shakeLines).Products.Count == 2
            && ProductSpending.Filter(shakes, null, null, "Proteinshake").Count() == 2,
            "group report combines Denner and Lidl shakes but keeps both receipt labels, shops and prices");
        check(ProductGroups.For(chocolate with { ProductName = "High Prot Choc Bar 50g" }) == null
            && ProductGroups.For(banana with { ProductGroup = "" }) == "",
            "protein snacks and explicitly ungrouped drinks stay out of shake totals");
        var assigned = Shop("Denner", chocolate with { ProductGroup = "After training" });
        var splitChoices = new ProductGroups([assigned, Shop("Lidl", chocolate with { ProductGroup = "" })]);
        check(splitChoices.Suggest("Denner", chocolate.ProductName) == "After training"
            && splitChoices.Suggest("Lidl", chocolate.ProductName) == ""
            && new ProductGroups([assigned]).Suggest("New shop", chocolate.ProductName) == "After training",
            "confirmed product groups and explicit clears are reused for matching receipt labels");
        var wire = new TreeVault(new byte[32], "product-group-test");
        var encoded = wire.Create(new System.Text.Json.Nodes.JsonObject { ["v1"] = new System.Text.Json.Nodes.JsonObject {
            ["transactions"] = new System.Text.Json.Nodes.JsonObject { [assigned.Id.ToString("N")] = JsonSerializer.SerializeToNode(StoredTransactionRecord.FromTransaction(assigned)) } } });
        var decoded = wire.ReadFull(encoded)["v1"]!["transactions"]![assigned.Id.ToString("N")]!.Deserialize<StoredTransactionRecord>()!;
        check(!encoded.ToString().Contains("After training") && decoded.ToTransaction([]).Items.Single() == assigned.Items.Single(),
            "account sync encrypts and restores optional product groups alongside receipt names");
        check(first.Items.Single().ProductName == "Cola Zero 500 ml", "product whitespace is cleaned without changing notes");
        var second = Expense(8m, new() { ProductName = "cola zero 500 ml", AmountChf = 5.70m },
            new() { ProductName = "Bread", AmountChf = 2.30m });
        var legacy = Expense(20);
        var draft = new Transaction { Date = date, AmountChf = 999, Items = [new() { ProductName = "Cola Zero 500 ml", AmountChf = 999 }] };
        var bill = new Transaction { Date = date, AmountChf = 999, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved,
            Items = [new() { ProductName = "Cola Zero 500 ml", AmountChf = 999 }] };
        var report = ProductSpending.Build([first, second, legacy, draft, bill]);
        check(report.Products.Count == 2 && report.Products[0].Amount == 8.55m && report.Products[0].Purchases.Count == 2,
            "product totals combine repeated purchases across spelling case without counting a whole basket");
        check(report.TrackedAmount == 10.85m && report.UnitemizedAmount == 20 && report.Unitemized.Count == 1,
            "tracked plus unitemized totals reconcile to approved everyday spending, excluding drafts and bills");
        check(report.Products.Single(p => p.Name == "Bread").Amount == 2.30m, "a receipt's other product has only its own amount");
        check(ProductSpending.Key("Cola Zero 330 ml") != ProductSpending.Key("Cola Zero 500 ml"), "different package sizes stay separate");
        check(ProductSpending.Key("Ｃola\u00a0Zero") == ProductSpending.Key("Cola Zero"), "Unicode width and nonbreaking spaces do not split product totals");
        var duplicate = Expense(4, new() { ProductName = "Milk", AmountChf = 2 }, new() { ProductName = "milk", AmountChf = 2 });
        check(ProductSpending.Build([duplicate]).Products.Single().Purchases.Count == 1
            && ProductSpending.Build([duplicate]).Products.Single().Amount == 4, "repeated receipt lines count as one purchase with their combined amount");
        var roundTrip = JsonSerializer.Deserialize<StoredTransactionRecord>(JsonSerializer.Serialize(StoredTransactionRecord.FromTransaction(second)))!.ToTransaction([]);
        check(roundTrip.Items.SequenceEqual(second.Items) && roundTrip.Description == "After lunch" && roundTrip.AmountChf == 8
            && roundTrip.ReceiptId == second.ReceiptId && roundTrip.ImportBatchId == second.ImportBatchId,
            "product lines, notes, receipt and import metadata survive persisted record serialization");
        var old = JsonSerializer.Deserialize<StoredTransactionRecord>("{\"Description\":\"Milk\",\"Merchant\":\"Shop\",\"AmountChf\":5}")!.ToTransaction([]);
        check(old.Items.Count == 0 && old.Description == "Milk", "old descriptions remain intact and are not silently relabeled as products");
        Reject(() => ProductSpending.Validate([new() { ProductName = " ", AmountChf = 5 }], 5), "blank product name rejected");
        Reject(() => ProductSpending.Validate([new() { ProductName = new string('a', 121), AmountChf = 5 }], 5), "overlong product name rejected");
        Reject(() => ProductSpending.Validate([new() { ProductName = "Milk", AmountChf = -1 }], -1), "negative product amount rejected");
        Reject(() => ProductSpending.Validate([new() { ProductName = "Milk", AmountChf = 1.001m }], 1.001m), "fractional cent product amount rejected");
        Reject(() => ProductSpending.Validate([new() { ProductName = "Milk", AmountChf = 4 }], 5), "incomplete product split rejected");
        Reject(() => ProductSpending.Validate([new() { ProductName = "Milk", AmountChf = 6 }], 5), "overallocated product split rejected");
        check(ProductSpending.Validate([new() { ProductName = "Free sample", AmountChf = 0 }, new() { ProductName = "Milk", AmountChf = 2 }], 2).Count == 2,
            "free product lines are accepted without inflating spending");
        check(ProductSpending.Validate([], 20).Count == 0, "explicit total-only expenses remain supported without fabricated products");
        check(ProductSpending.Build([]).Products.Count == 0, "empty product report does not invent spending");
        CheckCategories(check);
    }

    private static void CheckCategories(Action<bool, string> check)
    {
        var categories = StarterExpenseCategories.Create();
        Category Named(string name) => categories.Single(c => c.Name == name);
        ExpenseItem Item(string name, decimal amount, string category, bool chosen = false) => new() {
            ProductName = name, AmountChf = amount, CategoryId = Named(category).Id, CategoryName = category, CategoryChosen = chosen
        };
        Transaction Receipt(decimal rounding, params ExpenseItem[] items) => new() {
            Date = new(2026, 10, 15), Merchant = "Lidl", ReviewStatus = ReviewStatus.Approved, Category = Named("Other"),
            Items = items, AmountChf = items.Sum(i => i.AmountChf) + rounding, RoundingChf = rounding
        };
        var mixed = Receipt(-.02m, Item("Eggs", 12.40m, "Groceries"), Item("Cigarettes", 9.50m, "Tobacco"), Item("Pan", 24.90m, "Household", true));
        var groups = ProductSpending.Filter([mixed], null, null, null).ToArray();
        check(groups.Length == 3 && groups.Sum(p => p.Amount) == 46.78m && groups.All(p => p.Expense.Id == mixed.Id),
            "three Lidl categories including rounding reconcile to one charged receipt");
        var household = ProductSpending.BuildFiltered(ProductSpending.Filter([mixed], "Lidl", Named("Household").DisplayName, null));
        check(household.Products.Single().Name == "Pan" && household.TrackedAmount == 24.90m &&
            !ProductSpending.Filter([mixed], "Lidl", Named("Household").DisplayName, "egg").Any(),
            "combined category, store and item filters keep only matching receipt lines at their printed price");
        var legacy = Receipt(0, new ExpenseItem { ProductName = "Old product", AmountChf = 5 });
        check(ProductSpending.Groups(legacy).Single().CategoryName == legacy.CategoryName &&
            ProductSpending.Groups(legacy).Single().Amount == 5, "older itemized receipts inherit their recorded category");
        var roundTrip = JsonSerializer.Deserialize<StoredTransactionRecord>(JsonSerializer.Serialize(StoredTransactionRecord.FromTransaction(mixed)))!;
        var renamed = new Category { Id = Named("Household").Id, Name = "Kitchen", IsActive = false };
        var updated = roundTrip.ToTransaction([renamed]);
        check(ProductSpending.Groups(updated).Any(p => p.CategoryName == "Kitchen") && updated.Items.Last().CategoryChosen &&
            updated.Items.First() == mixed.Items.First(), "renaming or archiving a category preserves its lines and explicit choice across storage");

        var classifier = new ProductCategorySuggestions([]);
        Category? Suggest(ProductCategorySuggestions predictor, string name, params string[] others) =>
            predictor.Suggest(name, ProductCategorySuggestions.Basket.From(others.Prepend(name)), "Lidl", categories);
        check(Suggest(classifier, "mars bar", "Coca Cola Zero")?.Name == "Snacks" &&
            Suggest(classifier, "Coca Cola Zero", "mars bar")?.Name == "Snacks",
            "a chocolate bar and a single soft drink both get snack suggestions in a snack basket");
        check(Suggest(classifier, "Coke", "Sandwich")?.Name == "Dining out" && Suggest(classifier, "Coke")?.Name == "Snacks" &&
            Suggest(classifier, "Coca-Cola 6 x 330 ml", "Sandwich")?.Name == "Groceries",
            "a lunchtime basket, a single drink and a multipack use different suggestions");
        check(Suggest(classifier, "Cigarettes", "Pan", "Bread")?.Name == "Tobacco" && Suggest(classifier, "Bratpfanne", "Brot")?.Name == "Household"
            && Suggest(classifier, "Mystery 123") is null, "mixed shops suggest known products and leave unknown products open for review");
        var corrected = Receipt(0, Item("Coke", 2, "Leisure", true), Item("Sandwich", 4, "Dining out"));
        var guessed = Receipt(0, Item("Mystery", 4, "Household"));
        var trained = new ProductCategorySuggestions([corrected, guessed]);
        check(Suggest(trained, "Coke", "Sandwich")?.Name == "Leisure" && Suggest(trained, "Coke")?.Name == "Snacks"
            && Suggest(trained, "Mystery") is null, "only a user's explicit choices teach the corresponding basket context");
        var otherChoice = Receipt(0, Item("Coke", 2, "Health", true), Item("Sandwich", 4, "Dining out"));
        var firstBrand = Receipt(0, Item("XY Classic", 4, "Tobacco", true));
        var nextBrand = Receipt(0, Item("XY Classic", 4, "Tobacco", true), Item("Pan", 3, "Household"));
        check(Suggest(new([firstBrand, nextBrand]), "XY Classic", "Eggs")?.Name == "Tobacco",
            "repeated explicit choices for an unfamiliar brand can carry over to a different basket");
        check(Suggest(new([corrected, otherChoice]), "Coke", "Sandwich") is null &&
            Suggest(new([corrected], corrected.Id), "Coke", "Sandwich")?.Name == "Dining out",
            "tied choices ask for review and editing an expense excludes its old vote");
        var store = new FinanceProfileStore(Path.Combine(Path.GetTempPath(), $"goblin-mixed-{Guid.NewGuid():N}.json"), new FinanceProfile());
        var year = YearReport.Build(store, new PaymentBook(), [mixed], 2026);
        check(year.Single(r => r.Label == Named("Household").DisplayName).Values[9] == groups.Single(p => p.CategoryName == Named("Household").DisplayName).Amount
            && year.Single(r => r.Label == "Everyday expenses").Values[9] == mixed.AmountChf,
            "Year shows each receipt category while monthly spending deducts the whole payment exactly once");
    }
}
