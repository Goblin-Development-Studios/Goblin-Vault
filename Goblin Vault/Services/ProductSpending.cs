using System.Text;
using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record ProductPurchase(Transaction Expense, decimal Amount)
{
    public string CategoryName { get; init; } = Expense.CategoryName;
    public Guid? CategoryId { get; init; } = Expense.Category?.Id;
    public string CategoryKey => CategoryId?.ToString("N") ?? "name:" + CategoryName;
    public IReadOnlyList<ExpenseItem> Items { get; init; } = [];
}
public sealed record ProductTotal(string Key, string Name, decimal Amount, IReadOnlyList<ProductPurchase> Purchases);
public sealed record ProductReport(IReadOnlyList<ProductTotal> Products, IReadOnlyList<Transaction> Unitemized)
{
    public decimal TrackedAmount => Products.Sum(p => p.Amount);
    public decimal UnitemizedAmount => Unitemized.Sum(t => t.AmountChf);
}

public static class ProductSpending
{
    public static string CleanName(string name) => Regex.Replace(name.Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ");
    public static string Key(string name) => CleanName(name).ToUpperInvariant();

    public static IReadOnlyList<ExpenseItem> Validate(IEnumerable<ExpenseItem> items, decimal total, decimal rounding = 0, OrderFees fees = default)
    {
        if (decimal.Round(rounding, 2) != rounding) throw new ArgumentException(L.T("Enter the signed rounding amount."));
        if (fees.Service < 0 || fees.Delivery < 0 || decimal.Round(fees.Service, 2) != fees.Service ||
            decimal.Round(fees.Delivery, 2) != fees.Delivery || fees.Total > total - rounding && fees.Total > 0)
            throw new ArgumentException(L.T("Check the service and delivery fees. They must be positive or zero and fit within the total."));
        var cleaned = items.Select(i => i with { ProductName = CleanName(i.ProductName) }).ToArray();
        if (cleaned.Any(i => i.ProductName.Length is 0 or > 120))
            throw new ArgumentException(L.T("Enter a product or service name (up to 120 characters)."));
        if (cleaned.Any(i => i.AmountChf < 0 || decimal.Round(i.AmountChf, 2) != i.AmountChf))
            throw new ArgumentException(L.T("Product amounts must be zero or more, with at most two decimal places."));
        if (cleaned.Length > 0 && cleaned.Sum(i => i.AmountChf) + rounding + fees.Total != total)
            throw new ArgumentException(L.T("Products, fees and rounding must add up to the expense total."));
        return cleaned;
    }

    public static string CategoryOf(Transaction receipt, ExpenseItem item) => item.CategoryName is { Length: > 0 } name
        ? item.CategoryId is null && name == "Uncategorized" ? L.T(name) : StarterExpenseCategories.DisplayName(item.CategoryId, name)
        : receipt.CategoryName;

    public static IEnumerable<ProductPurchase> Groups(Transaction receipt)
    {
        if (receipt.Items.Count == 0) { yield return new(receipt, receipt.AmountChf); yield break; }
        // Separate stable category IDs even when two translated labels look identical.
        Guid? CategoryId(ExpenseItem item) => item.CategoryId ?? (string.IsNullOrEmpty(item.CategoryName) ? receipt.Category?.Id : null);
        var groups = receipt.Items.GroupBy(i => CategoryId(i)?.ToString("N") ?? "name:" + CategoryOf(receipt, i), StringComparer.CurrentCultureIgnoreCase);
        // Split order fees and rounding across categories without changing printed product prices.
        var gross = receipt.Items.Sum(i => i.AmountChf);
        decimal cumulative = 0, allocated = 0;
        foreach (var group in groups)
        {
            cumulative += group.Sum(i => i.AmountChf);
            var through = receipt.AmountChf == gross ? cumulative : gross == 0 ? receipt.AmountChf
                : decimal.Round(cumulative / gross * receipt.AmountChf, 2, MidpointRounding.AwayFromZero);
            yield return new(receipt, through - allocated) { CategoryName = CategoryOf(receipt, group.First()), CategoryId = CategoryId(group.First()), Items = group.ToArray() };
            allocated = through;
        }
    }

    public static IEnumerable<ProductPurchase> Filter(IEnumerable<Transaction> expenses, string? merchant, string? category, string? product)
    {
        var query = CleanName(product ?? "");
        foreach (var t in expenses.Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment))
        {
            if (merchant is not null && !StringComparer.CurrentCultureIgnoreCase.Equals(t.Merchant, merchant)) continue;
            foreach (var group in Groups(t))
            {
                if (category is not null && !StringComparer.CurrentCultureIgnoreCase.Equals(group.CategoryName, category)) continue;
                if (query.Length == 0) { yield return group; continue; }
                var matches = group.Items.Where(i => ProductGroups.Matches(i, query)).ToArray();
                if (matches.Length > 0) yield return group with { Amount = matches.Sum(i => i.AmountChf), Items = matches };
            }
        }
    }

    public static ProductReport Build(IEnumerable<Transaction> transactions) => BuildFiltered(Filter(transactions, null, null, null));

    public static ProductReport BuildFiltered(IEnumerable<ProductPurchase> purchases, bool byProductGroup = false)
    {
        var groups = purchases.OrderByDescending(p => p.Expense.Date).ThenByDescending(p => p.Expense.CreatedAt).ToArray();
        // Older descriptions may be notes, shops or product names. Never guess.
        var lines = groups.SelectMany(p => p.Items.Select(i => (p.Expense, Item: i)));
        string Label(ExpenseItem item) => byProductGroup && ProductGroups.For(item) is { Length: > 0 } group ? group : item.ProductName;
        var totals = lines.GroupBy(x => Key(Label(x.Item)))
            .Select(g => new ProductTotal(g.Key, CleanName(Label(g.First().Item)), g.Sum(x => x.Item.AmountChf),
                g.GroupBy(x => x.Expense.Id).Select(p => new ProductPurchase(p.First().Expense, p.Sum(x => x.Item.AmountChf))
                    { Items = p.Select(x => x.Item).ToArray() }).ToArray()))
            .OrderByDescending(p => p.Amount).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new(totals, groups.Where(p => p.Expense.Items.Count == 0).Select(p => p.Expense).ToArray());
    }
}
