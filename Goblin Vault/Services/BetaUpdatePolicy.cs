namespace Goblin_Vault.Services;

internal static class BetaUpdatePolicy
{
    public const string Title = "Firebase beta updates";
    public const string SignIn = "Sign in with your Google tester account to get update prompts when you open Goblin Vault. Your vault login stays the same.";
    public const string Unavailable = "Firebase couldn’t check for beta updates. Check your connection and try again.";
    public const string WrongAccount = "Accept the Firebase invitation, then try again with the invited Google account.";
    public const string InstallFailed = "The beta update couldn’t be installed. Keep your current installation and contact the developer.";

    public static string? OfferedVersion(string? result)
    {
        const string prefix = "AVAILABLE:";
        if (result == null || !result.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var version = result[prefix.Length..].Split('\n', 2)[0].Trim();
        return version.Length == 0 ? null : version;
    }

    // Only the first line describes the build. Firebase notes are plain text
    // and may already start with our release title.
    public static string OfferedNotes(string? result)
    {
        if (OfferedVersion(result) is not { } version || result!.IndexOf('\n') < 0) return "";
        var notes = result[(result.IndexOf('\n') + 1)..].ReplaceLineEndings("\n").Trim();
        var lines = notes.Split('\n', 2);
        return lines[0].Trim() == $"Goblin Vault {version}"
            ? (lines.Length == 2 ? lines[1].Trim() : "") : notes;
    }

    public static string? Message(string? result, bool userInitiated) => result switch
    {
        "OK" or "UPDATE_NOT_AVAILABLE" or "AUTHENTICATION_CANCELED" or "INSTALLATION_CANCELED" or "UPDATE_CANCELED" => null,
        "INSTALLATION_FAILURE" or "DOWNLOAD_FAILURE" => InstallFailed,
        "AUTHENTICATION_FAILURE" => WrongAccount,
        _ => userInitiated ? Unavailable : null
    };
}

// Keep late Firebase callbacks from moving the meter backwards while Android
// opens its installer. Unknown sizes stay indeterminate until a real total arrives.
internal sealed class BetaDownload
{
    public long Bytes { get; private set; }
    public long Total { get; private set; }
    public bool Ready { get; private set; }
    public int? Percent => Ready ? 100 : Total <= 0 ? null :
        Math.Min(99, (int)(100m * Bytes / Total));

    public void Report(string? state, long bytes, long total)
    {
        if (Ready || state is not ("DOWNLOADING" or "DOWNLOADED")) return;
        if (total > 0) Total = total;
        Ready = state == "DOWNLOADED";
        Bytes = Math.Max(Bytes, bytes);
        if (Total > 0) Bytes = Ready ? Total : Math.Min(Bytes, Total);
    }
}
