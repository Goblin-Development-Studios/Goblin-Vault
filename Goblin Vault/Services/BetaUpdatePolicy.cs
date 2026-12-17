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
        var version = result[prefix.Length..].Trim();
        return version.Length == 0 ? null : version;
    }

    public static string? Message(string? result, bool userInitiated) => result switch
    {
        "OK" or "UPDATE_NOT_AVAILABLE" or "AUTHENTICATION_CANCELED" or "INSTALLATION_CANCELED" => null,
        "INSTALLATION_FAILURE" or "DOWNLOAD_FAILURE" => InstallFailed,
        "AUTHENTICATION_FAILURE" => WrongAccount,
        _ => userInitiated ? Unavailable : null
    };
}
