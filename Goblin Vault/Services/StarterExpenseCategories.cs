using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal static class StarterExpenseCategories
{
    // The same account opened on two devices must produce identical starter records.
    private static readonly (Guid Id, string Name)[] Defaults = [
        (new("e8482dc2-5aed-4479-aee6-ca57171c1001"), "Groceries"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1002"), "Dining out"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1003"), "Transport"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1004"), "Household"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1005"), "Health"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1006"), "Shopping"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1007"), "Leisure"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1008"), "Other"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1009"), "Snacks"),
        (new("e8482dc2-5aed-4479-aee6-ca57171c1010"), "Tobacco")
    ];

    public static List<Category> Create() => Defaults.Select((entry, index) => new Category {
        Id = entry.Id, Name = entry.Name, SortOrder = index + 1,
        CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch
    }).ToList();

    private static bool HasDefaultName(Category c) => Defaults.Any(d => d.Id == c.Id && d.Name == c.Name);
    public static string DisplayName(Category c) => DisplayName(c.Id, c.Name);
    public static string DisplayName(Guid? id, string name) =>
        Defaults.Any(d => d.Id == id && d.Name == name) ? L.T(name) : name;

    public static IEnumerable<string> Names(Category c)
    {
        yield return c.Name;
        foreach (var alias in c.FormerNames) yield return alias;
        if (!HasDefaultName(c)) yield break;
        foreach (var lang in L.Languages.Where(lang => lang != "en"))
            if (L.Catalog(lang).TryGetValue(c.Name, out var translation)) yield return translation;
    }

    public static Category? ByName(IEnumerable<Category> categories, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return categories.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? categories.FirstOrDefault(c => Names(c).Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    public static Category? Other(IEnumerable<Category> categories)
    {
        var active = categories.Where(c => c.IsActive);
        return ByName(active, "Other") ?? ByName(active, "Sonstiges");
    }

    // Workbook classifiers use German tokens. A new account only has broad categories.
    public static Category? ForKeyword(IReadOnlyList<Category> categories, string token, Func<string, string> normalize)
    {
        var active = categories.Where(c => c.IsActive);
        var normalized = normalize(token);
        var match = active.FirstOrDefault(c => Names(c).Any(n => normalize(n).Contains(normalized)));
        if (match is not null) return match;
        var broad = token switch {
            "Lebensmittel" => "Groceries", "Essen" => "Dining out",
            "Auto" or "Transportmittel" or "Taxi" => "Transport",
            "Gesundheit" or "Hygiene" => "Health", "Haushalt" => "Household",
            "Kleider" or "Elektr" or "Geschenke" => "Shopping",
            "Spiele" or "Sport" or "Bucher" => "Leisure", _ => null
        };
        return active.FirstOrDefault(c => HasDefaultName(c) && c.Name == broad);
    }
}
