namespace Goblin_Vault.Services;

// Firebase shows its own consent, download and installation dialogs.
internal static class BetaUpdatePolicy
{
    public const string Title = "Firebase beta updates";
    public const string Guide = "In Settings → Account, tap Check for updates. Sign in to Firebase with the Google account that received your tester invitation. This leaves your vault sign-in unchanged.";
    public const string Unavailable = "Firebase couldn’t check for beta updates. Check your connection and try again.";
    public const string WrongAccount = "Accept the Firebase invitation, then try again with the invited Google account.";
    public const string InstallFailed = "The beta update couldn’t be installed. Keep your current installation and contact the developer.";

    public static bool ShouldCheck(bool manual, bool signedIn, long lastAttempt, long now) =>
        manual || lastAttempt == 0 || (signedIn && (now < lastAttempt || now - lastAttempt >= 4 * 3600));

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
