using Microsoft.Maui.Storage;

namespace Goblin_Vault.Services;

public sealed class SyncMetadataService
{
    public static SyncMetadataService Instance { get; } = new();

    private SyncMetadataService()
    {
    }

    public void RecordSuccess(string area, string operation, string detail)
    {
        var key = NormalizeKey(area);
        Preferences.Set($"{key}.lastAt", DateTimeOffset.Now.ToUnixTimeSeconds());
        Preferences.Set($"{key}.operation", operation.Trim());
        Preferences.Set($"{key}.detail", detail.Trim());
    }

    public string GetLastSyncDisplay(string area)
    {
        var key = NormalizeKey(area);
        var lastAtUnix = Preferences.Get($"{key}.lastAt", 0L);

        if (lastAtUnix <= 0)
        {
            return "No successful cloud sync recorded.";
        }

        var lastAt = DateTimeOffset.FromUnixTimeSeconds(lastAtUnix).ToLocalTime();
        var operation = Preferences.Get($"{key}.operation", "Sync");
        var detail = Preferences.Get($"{key}.detail", string.Empty);
        var suffix = string.IsNullOrWhiteSpace(detail)
            ? string.Empty
            : $" | {detail}";

        return $"{operation} {lastAt:yyyy-MM-dd HH:mm:ss}{suffix}";
    }

    private static string NormalizeKey(string area)
    {
        return $"sync.{area.Trim().ToLowerInvariant().Replace(' ', '-')}";
    }
}
