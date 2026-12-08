namespace Goblin_Vault.Models;

public sealed class ImportSourcePreset
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public char? Delimiter { get; init; }
    public string[] DateAliases { get; init; } = Array.Empty<string>();
    public string[] DescriptionAliases { get; init; } = Array.Empty<string>();
    public string[] MerchantAliases { get; init; } = Array.Empty<string>();
    public string[] AmountAliases { get; init; } = Array.Empty<string>();
    public string[] DebitAliases { get; init; } = Array.Empty<string>();
    public string[] CreditAliases { get; init; } = Array.Empty<string>();
    public string[] CategoryAliases { get; init; } = Array.Empty<string>();
    public int? DateIndex { get; init; }
    public int? DescriptionIndex { get; init; }
    public int? MerchantIndex { get; init; }
    public int? AmountIndex { get; init; }
    public int? DebitIndex { get; init; }
    public int? CreditIndex { get; init; }
    public int? CategoryIndex { get; init; }

    public bool HasPositionalColumns =>
        DateIndex.HasValue &&
        (DescriptionIndex.HasValue || MerchantIndex.HasValue) &&
        (AmountIndex.HasValue || DebitIndex.HasValue || CreditIndex.HasValue);
}
