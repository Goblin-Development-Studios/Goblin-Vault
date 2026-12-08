namespace Goblin_Vault.Services;
// Compatibility for existing view callers; the whole account now syncs together.
public sealed class FinanceProfileSync
{
    public static FinanceProfileSync Instance { get; } = new();
    public string Status => AccountSync.Current?.Status ?? L.T("Saved on this device.");
    public Task<bool> RefreshAsync(string? explicitDirection = null) => AccountSync.Current?.RefreshAsync() ?? Task.FromResult(true);
}
