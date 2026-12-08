namespace Goblin_Vault.ViewModels;

public sealed class SyncStatusItem
{
    public string Name { get; init; } = string.Empty;
    public string LocalState { get; init; } = string.Empty;
    public string CloudState { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string LastSyncDisplay { get; init; } = string.Empty;
    public bool NeedsAttention { get; init; }
    public string AttentionDisplay => NeedsAttention ? "Review" : "OK";
}
