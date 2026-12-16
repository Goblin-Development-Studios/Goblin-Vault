namespace Goblin_Vault.Services;

internal static class BetaUpdatePolicy
{
    public const string Title = "Firebase beta updates";
    public const string Guide = "Sign in with your Google tester account once. Each time you open Goblin Vault, a popup offers any new version. Tap Update now and confirm in Android, or choose Later and find it under the bell → Updates.";
    public const string Automatic = "Automatic checks are on. Goblin Vault checks each time you open the app. You confirm each installation.";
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

    public static string Status(bool? signedIn) => signedIn switch
    {
        true => Automatic,
        false => SignIn,
        null => Unavailable
    };

    public static string? Message(string? result, bool manual) => result switch
    {
        "OK" or "AUTHENTICATION_CANCELED" or "INSTALLATION_CANCELED" => null,
        "INSTALLATION_FAILURE" or "DOWNLOAD_FAILURE" => InstallFailed,
        "AUTHENTICATION_FAILURE" => WrongAccount,
        _ when !manual => null,
        "UPDATE_NOT_AVAILABLE" => "Goblin Vault is up to date.",
        _ => Unavailable
    };
}
