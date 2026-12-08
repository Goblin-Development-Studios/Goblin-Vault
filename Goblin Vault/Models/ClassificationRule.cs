namespace Goblin_Vault.Models;

public sealed class ClassificationRule
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string MerchantPattern { get; init; } = string.Empty;
    public Guid CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public Guid? AccountId { get; init; }
    public decimal Confidence { get; init; }
    public DateTimeOffset? LastApprovedAt { get; init; }
    public int ApprovalCount { get; init; }
    public bool IsUserApproved { get; init; }

    public string Summary => $"{MerchantPattern} -> {CategoryName} ({ApprovalCount} approvals)";
    public string ConfidenceDisplay => $"{Confidence:P0}";
    public string LastApprovedDisplay => LastApprovedAt?.ToString("yyyy-MM-dd HH:mm") ?? "Never";
}
