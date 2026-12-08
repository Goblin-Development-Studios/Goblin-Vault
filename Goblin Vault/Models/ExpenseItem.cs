namespace Goblin_Vault.Models;

// Amount is the total paid for this product on this receipt, including discounts.
// It is not a unit price; a receipt with several products is still one expense.
public sealed record ExpenseItem
{
    public string ProductName { get; init; } = "";
    // Null allows a suggestion for older receipts. An empty string is an explicit opt-out.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ProductGroup { get; init; }
    public decimal AmountChf { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? CategoryId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CategoryName { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CategoryChosen { get; init; }
}
