using Goblin_Vault.Services;
using static Goblin_Vault.Services.BetaUpdatePolicy;

internal static class BetaUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        const long now = 100000;
        check(Status(true) == Automatic && Status(false) == SignIn && Status(null) == Unavailable,
            "Account only shows automatic checks as enabled for a signed-in Firebase tester");
        check(ShouldCheck(true, true, now - 60, now) && !ShouldCheck(false, true, now - 60, now),
            "A newly enrolled tester can fetch the next build immediately from Account");
        check(ShouldCheck(false, false, 0, now), "Firebase beta offers tester sign-in once");
        check(!ShouldCheck(false, false, 1, now), "Dismissing sign-in does not prompt again on resume");
        check(!ShouldCheck(false, true, now - 14399, now), "Firebase beta throttles foreground checks");
        check(ShouldCheck(false, true, now - 14400, now), "Firebase beta checks after four hours");
        check(ShouldCheck(false, true, now + 10, now), "Changing the clock cannot suppress updates indefinitely");
        check(ShouldCheck(true, false, now, now) && ShouldCheck(true, true, now, now),
            "Manual Firebase check bypasses both delays");
        check(Message("UPDATE_NOT_AVAILABLE", true) == "Goblin Vault is up to date." &&
            Message("UPDATE_NOT_AVAILABLE", false) == null, "No automatic up-to-date alert");
        check(Message("AUTHENTICATION_CANCELED", true) == null &&
            Message("INSTALLATION_CANCELED", true) == null && Message("OK", true) == null,
            "Respect tester decisions without extra alerts");
        check(Message("AUTHENTICATION_FAILURE", true) == WrongAccount,
            "Help a tester return to the invited Google account");
        check(Message("INSTALLATION_FAILURE", true) == InstallFailed &&
            Message("DOWNLOAD_FAILURE", false) == InstallFailed, "Failed installs preserve the existing vault");
        check(Message("NETWORK_FAILURE", false) == null && Message("NETWORK_FAILURE", true) == Unavailable &&
            Message(null, true) == Unavailable, "Offline and failed checks never claim the APK is current");
    }
}
