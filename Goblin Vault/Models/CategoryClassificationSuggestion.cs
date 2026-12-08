namespace Goblin_Vault.Models;

public sealed class CategoryClassificationSuggestion
{
    public Category Category { get; init; } = new();
    public decimal Confidence { get; init; }
    public bool IsLearnedRule { get; init; }
    public string Reason { get; init; } = string.Empty;
}
