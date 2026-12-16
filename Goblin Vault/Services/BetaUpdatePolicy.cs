namespace Goblin_Vault.Services;

// Firebase shows its own consent, download and installation dialogs.
internal static class BetaUpdatePolicy
{
    public const string Title = "Firebase beta updates";
    public const string Guide = "In Settings → Account, see whether automatic checks are on. Tap Check for updates to sign in with your tester account or check now. When an update appears, confirm installation in Android.";
    public const string Automatic = "Automatic checks are on. When you open or return to the app, it checks up to once every four hours. You confirm each installation.";
    public const string SignIn = "Tap Check for updates and sign in with your Google tester account to enable automatic checks. Your vault login stays the same.";
    public const string Unavailable = "Firebase couldn’t check for beta updates. Check your connection and try again.";
    public const string WrongAccount = "Accept the Firebase invitation, then try again with the invited Google account.";
    public const string InstallFailed = "The beta update couldn’t be installed. Keep your current installation and contact the developer.";

    public static bool ShouldCheck(bool manual, bool signedIn, long lastAttempt, long now) =>
        manual || lastAttempt == 0 || (signedIn && (now < lastAttempt || now - lastAttempt >= 4 * 3600));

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
