using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class PayingAccountSuggestions
{
    private readonly Dictionary<string, Guid> _accounts = new();

    public PayingAccountSuggestions(FinanceProfile profile, IEnumerable<Transaction> transactions)
    {
        var available = profile.FundAccounts.Select(a => a.Id).ToHashSet();
        var purchases = transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved)
            .Select(t => (Name: t.Merchant, t.AccountId, t.Date, t.UpdatedAt, t.Id));
        var subscriptions = from status in profile.FixedCostStatuses
                            where status.Paid
                            join item in profile.Items on status.ItemId equals item.Id
                            let revision = item.At(status.Month)
                            where revision != null
                            select (Name: revision.Name, status.AccountId, Date: status.PaidOn ?? PaydayPlanning.OnDay(status.Month, revision.ExpectedDay ?? 31),
                                UpdatedAt: DateTimeOffset.MinValue, Id: item.Id);
        foreach (var shop in purchases.Concat(subscriptions).Where(t => !string.IsNullOrWhiteSpace(t.Name))
                     .GroupBy(t => ProductSpending.Key(t.Name)))
        {
            var recent = shop.OrderByDescending(t => t.Date).ThenByDescending(t => t.UpdatedAt).ThenBy(t => t.Id).Take(3).ToArray();
            if (recent[0].AccountId is Guid id && available.Contains(id) && recent.Count(t => t.AccountId == id) > recent.Length / 2)
                _accounts[shop.Key] = id;
        }
    }

    public Guid? For(string? merchant) => !string.IsNullOrWhiteSpace(merchant) && _accounts.TryGetValue(ProductSpending.Key(merchant), out var id) ? id : null;
}
