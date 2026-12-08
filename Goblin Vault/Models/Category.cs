namespace Goblin_Vault.Models;

public sealed class Category
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Services.StarterExpenseCategories.DisplayName(this);
    public List<string> FormerNames { get; init; } = [];
    public string? Group { get; init; }
    public decimal? BudgetChf { get; init; }
    public bool IsActive { get; init; } = true;
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
}
