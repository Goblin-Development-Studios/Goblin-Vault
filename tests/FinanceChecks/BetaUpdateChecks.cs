using Goblin_Vault.Services;
using static Goblin_Vault.Services.BetaUpdatePolicy;

internal static class BetaUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        check(Status(true) == Automatic && Status(false) == SignIn && Status(null) == Unavailable,
            "Only signed-in testers see automatic checks enabled");
        var session = new UpdateSession();
        check(session.Resume() && !session.Resume(), "Check once on launch without a manual action");
        session.Pause();
        check(!session.Resume(), "A permission dialog does not count as another launch");
        for (int i = 0; i < 2; ++i)
        {
            session.Pause();
            session.Background();
            check(session.Resume(), "Check on every foreground entry, even seconds apart");
        }
        session.ExternalFlow = true;
        session.Pause();
        session.Background();
        session.ExternalFlow = false;
        check(!session.Resume(), "No duplicate prompt returning from the tester login or installer");
        session.Pause();
        session.Background();
        check(session.Resume(), "The next real app opening still checks");
        check(OfferedVersion("AVAILABLE:0.9.29 (39)") == "0.9.29 (39)" &&
            OfferedVersion("AVAILABLE: ") == null && OfferedVersion(null) == null &&
            OfferedVersion("UPDATE_NOT_AVAILABLE") == null, "Only offer a reported newer Firebase build");
        check(session.ShowInInbox("updates", "") && !session.ShowInInbox("", ""),
            "The Updates tab always offers an explicit check even in an empty inbox");
        int changes = 0;
        session.Changed += () => ++changes;
        session.Available = "New build";
        session.Available = "New build";
        check(changes == 1 && session.ShowInInbox("", "") && session.ShowInInbox("updates", "") &&
            !session.ShowInInbox("invites", "") && !session.ShowInInbox("activity", "") &&
            !session.ShowInInbox("updates", "search"), "Keep a dismissed update in All and Updates only");
        session.Available = null;
        check(changes == 2 && !session.ShowInInbox("", ""), "Clear stale releases once current");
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
