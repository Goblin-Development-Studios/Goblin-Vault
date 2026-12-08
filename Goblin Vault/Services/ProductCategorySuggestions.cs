using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal sealed class ProductCategorySuggestions
{
    private static readonly Regex Meal = Words("sandwich|panin[oi]|tramezzin[oi]|wrap|burger|fertigsalat|lunch bowl");
    private static readonly Regex Drink = Words("coca[ -]?cola|cola|coke|rivella|sprite|fanta|eistee|ice tea|red bull|mate");
    private static readonly Regex Pack = Words(@"six[ -]?pack|multipack|sechserpack|confezione da \d+|\d{1,2}\s*[x×]\s*\d+(?:[.,]\d+)?\s*(?:ml|cl|dl|l)|\d{1,2}[ -]?(?:pack|dosen|flaschen|lattine|bottiglie)");
    private static readonly Regex Grocery = Words("milk|milch|latte|eggs?|eier|uova|bread|brot|pane|rice|reis|riso|pasta|butter|burro|cheese|käse|formaggio|bananas?|bananen|banane|apples?|äpfel|mele|tomaten|pomodori");
    private static readonly Regex Tobacco = Words("cigarettes?|zigaretten?|sigarette|tabak|tobacco|tabacco|snus|marlboro|chesterfield|parisienne|winston|camel");
    private static readonly Regex Household = Words("pans?|frying pans?|pfannen?|bratpfannen?|padell[ae]|detergent|waschmittel|detersivo|toilet paper|toilettenpapier|carta igienica");
    private static readonly Regex Snack = Words("chips|crisps|chocolate|schokolade|cioccolat[ao]|popcorn|gum|kaugummi|mars(?: bar)?|snickers|twix|kit[ -]?kat");
    private static Regex Words(string pattern) => new($@"(?<!\p{{L}})(?:{pattern})(?!\p{{L}})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal sealed record Basket(int Count, bool HasMeal, bool HasStaples, bool OnlySnacksAndDrinks)
    {
        public static Basket From(IEnumerable<string> names)
        {
            var items = names.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            return new(items.Length, items.Any(Meal.IsMatch), items.Any(Grocery.IsMatch),
                items.Any(Snack.IsMatch) && items.All(i => Snack.IsMatch(i) || Drink.IsMatch(i)));
        }

        internal string Context(string name) => Pack.IsMatch(name) ? "pack"
            : HasMeal && !HasStaples && Count <= 5 ? "meal" : Count == 1 ? "single" : HasStaples ? "groceries"
            : OnlySnacksAndDrinks ? "snacks" : "mixed";
    }

    private sealed record Example(Guid Category, string Shop, string Context);
    private readonly Dictionary<string, List<Example>> choices = [];

    public ProductCategorySuggestions(IEnumerable<Transaction> history, Guid? editing = null)
    {
        foreach (var receipt in history.Where(t => t.Id != editing && !t.IsPlannedPayment && t.ReviewStatus == ReviewStatus.Approved
            && t.Items.Any(i => i.CategoryChosen && i.CategoryId.HasValue)))
        {
            var basket = Basket.From(receipt.Items.Select(i => i.ProductName));
            // One vote per receipt and product. Saving or reopening a receipt cannot multiply its evidence.
            foreach (var group in receipt.Items.Where(i => i.CategoryChosen && i.CategoryId.HasValue)
                .GroupBy(i => ProductSpending.Key(i.ProductName)))
            {
                var ids = group.Select(i => i.CategoryId!.Value).Distinct().ToArray();
                if (ids.Length != 1) continue;
                if (!choices.TryGetValue(group.Key, out var examples)) choices[group.Key] = examples = [];
                examples.Add(new(ids[0], ProductSpending.Key(receipt.Merchant), basket.Context(group.Key)));
            }
        }
    }

    public Category? Suggest(string name, Basket basket, string shop, IReadOnlyList<Category> categories)
    {
        var key = ProductSpending.Key(name);
        if (key.Length == 0) return null;
        var context = basket.Context(key);
        Category? usual = null;
        if (choices.TryGetValue(key, out var examples))
        {
            var store = ProductSpending.Key(shop);
            var activeIds = categories.Where(c => c.IsActive).Select(c => c.Id).ToHashSet();
            var activeExamples = examples.Where(e => activeIds.Contains(e.Category)).ToArray();
            var votes = activeExamples.Where(e => e.Context == context).GroupBy(e => e.Category)
                .Select(g => (Id: g.Key, Score: g.Sum(e => e.Shop == store && store.Length > 0 ? 2 : 1)))
                .OrderByDescending(v => v.Score).ToArray();
            if (votes.Length > 0)
                return votes.Length == 1 || votes[0].Score > votes.Skip(1).Sum(v => v.Score)
                    ? categories.First(c => c.Id == votes[0].Id) : null;
            if (activeExamples.Length >= 2 && activeExamples.All(e => e.Category == activeExamples[0].Category))
                usual = categories.First(c => c.Id == activeExamples[0].Category);
        }
        // Drinks and ready-made meals can change purpose with the basket. For other products,
        // consistent personal choices can carry across baskets even under an unfamiliar brand name.
        if (usual is not null && !Drink.IsMatch(key) && !Meal.IsMatch(key)) return usual;
        string[] names;
        if (Tobacco.IsMatch(key)) names = ["Tobacco", "Alcohol & tobacco", "Alcohol and tobacco", "Alkohol & Tabak", "Tabacco"];
        else if (Household.IsMatch(key)) names = ["Household", "Haushalt", "Casa"];
        else if ((Drink.IsMatch(key) && context is "pack" or "groceries") || Grocery.IsMatch(key))
            names = ["Groceries", "Lebensmittel", "Alimentari"];
        else if ((Meal.IsMatch(key) || Drink.IsMatch(key)) && context == "meal")
            names = ["Dining out", "Eating out", "Auswärts essen", "Essen (Auswärts)", "Essen", "Pasti fuori casa"];
        else if (Snack.IsMatch(key) || Drink.IsMatch(key) && context is "single" or "snacks") names = ["Snacks", "Snack"];
        else return usual;
        var active = categories.Where(c => c.IsActive).ToArray();
        return names.Select(n => StarterExpenseCategories.ByName(active, n)).FirstOrDefault(c => c is not null);
    }
}
