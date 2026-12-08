using System.Security.Cryptography;
using System.Text;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class ShopNames
{
    private readonly string[] _names;

    public ShopNames(FinanceProfile profile, IEnumerable<Transaction> expenses)
    {
        _names = profile.Shops.Select(s => s.Name).Concat(expenses.Where(t => !t.IsPlannedPayment)
            .OrderByDescending(t => t.Date).Select(t => t.Merchant))
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(ProductSpending.CleanName)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static SavedShop Record(string name)
    {
        var clean = ProductSpending.CleanName(name);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clean.ToUpperInvariant())));
        return new(id, clean);
    }

    public string Canonical(string entered)
    {
        var clean = ProductSpending.CleanName(entered);
        return _names.FirstOrDefault(n => n.Equals(clean, StringComparison.OrdinalIgnoreCase)) ?? clean;
    }

    public string FromReceipt(string detected, string ocr)
    {
        var direct = Canonical(detected);
        if (_names.Contains(direct, StringComparer.OrdinalIgnoreCase)) return direct;
        if (ReceiptOcrParserService.KnownMerchant([detected]) is { } brand)
            return _names.FirstOrDefault(n => SearchKey(n) == SearchKey(brand)) ?? brand;
        foreach (var row in ocr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(5))
        {
            var header = ProductSpending.CleanName(row.Trim(' ', '|', '*', '-'));
            var match = _names.FirstOrDefault(n => n.Equals(header, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return direct;
    }

    private static string SearchKey(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static bool OneEditApart(string query, string name)
    {
        if (query.Length < 4 || Math.Abs(query.Length - name.Length) > 1) return false;
        if (query.Length > name.Length) (query, name) = (name, query);
        var i = 0;
        while (i < query.Length && query[i] == name[i]) i++;
        if (i == query.Length) return true;
        if (query.Length < name.Length) return query.AsSpan(i).SequenceEqual(name.AsSpan(i + 1));
        if (query.AsSpan(i + 1).SequenceEqual(name.AsSpan(i + 1))) return true;
        return i + 1 < query.Length && query[i] == name[i + 1] && query[i + 1] == name[i]
            && query.AsSpan(i + 2).SequenceEqual(name.AsSpan(i + 2));
    }

    public IEnumerable<string> Suggest(string entered)
    {
        var query = SearchKey(entered);
        if (query.Length == 0) return [];
        return _names.Where(n => n != entered).Select(n => (Name: n, Key: SearchKey(n)))
            .Select(n => (n.Name, Rank: n.Key.StartsWith(query, StringComparison.Ordinal) ? 0 :
                n.Key.Contains(query, StringComparison.Ordinal) ? 1 : OneEditApart(query, n.Key) ? 2 : 3))
            .Where(n => n.Rank < 3).OrderBy(n => n.Rank).Select(n => n.Name).Take(4);
    }
}
