using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class ProductGroups
{
    private readonly Dictionary<(string Shop, string Product), string> choices = [];
    private readonly Dictionary<string, string> unambiguous = [];
    public string[] Names { get; }

    public ProductGroups(IEnumerable<Transaction> history)
    {
        foreach (var receipt in history.Where(t => t.ReviewStatus == ReviewStatus.Approved).OrderByDescending(t => t.UpdatedAt))
        foreach (var item in receipt.Items.Where(i => i.ProductGroup != null))
            choices.TryAdd((ProductSpending.Key(receipt.Merchant), ProductSpending.Key(item.ProductName)), item.ProductGroup!);
        foreach (var group in choices.GroupBy(p => p.Key.Product))
        {
            var values = group.Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (values.Length == 1) unambiguous[group.Key] = values[0];
        }
        Names = choices.Values.Append("Protein shake").Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public string? Suggest(string shop, string name)
    {
        var product = ProductSpending.Key(name);
        if (choices.TryGetValue((ProductSpending.Key(shop), product), out var choice)) return choice;
        return unambiguous.TryGetValue(product, out choice) ? choice : FromLabel(name);
    }

    public static string? For(ExpenseItem item)
    {
        var group = item.ProductGroup ?? FromLabel(item.ProductName);
        return string.Equals(group, "Proteinshake", StringComparison.OrdinalIgnoreCase) ? "Protein shake" : group;
    }

    public static bool Matches(ExpenseItem item, string query) =>
        item.ProductName.Contains(query, StringComparison.CurrentCultureIgnoreCase) || For(item) is { Length: > 0 } group
            && group.Replace(" ", "").Contains(query.Replace(" ", ""), StringComparison.CurrentCultureIgnoreCase);

    private static string? FromLabel(string name)
    {
        var label = ProductSpending.Key(name);
        if (Regex.IsMatch(label, @"\b(BAR|RIEGEL|POWDER|PULVER|PUDDING|YOGURT|JOGHURT)\b")) return null;
        bool shake = Regex.IsMatch(label, @"\bPROTEIN[\s-]*(SHAKE|DRINK)\b");
        bool abbreviatedDrink = Regex.IsMatch(label, @"\bHIGH\s+PROT(?:EIN)?\b")
            && Regex.IsMatch(label, @"\b(CHOC\w*|SCHOKO\w*|BANAN\w*|VANIL\w*|STRAWB\w*)\b")
            && Regex.IsMatch(label, @"\d\s*(ML|CL)\b");
        return shake || abbreviatedDrink ? "Protein shake" : null;
    }
}
