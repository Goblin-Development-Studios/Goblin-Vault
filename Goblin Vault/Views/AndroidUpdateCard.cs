#if ANDROID
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class AndroidUpdateCard
{
    internal static View Create(bool inbox = false)
    {
        UpdateSession? session = null;
        var offer = Text("", 15, Green, true);
#if FIREBASE_BETA
        var testerStatus = Text("", 14, Muted);
        testerStatus.AutomationId = inbox ? "inbox-beta-status" : "beta-update-status";
#endif
        var check = Button("Check for updates", async () =>
        {
            if (Platform.CurrentActivity is MainActivity main) await main.CheckForUpdatesAsync();
        }, primary: inbox);
        check.AutomationId = inbox ? "inbox-check-update" : MainActivity.UpdateTarget;
        var card = Card(Text(L.T(MainActivity.UpdateTitle), 17, bold: true),
            Text($"Goblin Vault {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})", 14, Muted),
            offer,
#if FIREBASE_BETA
            testerStatus,
#endif
            check);

        void Refresh()
        {
            offer.Text = session?.Available;
            offer.IsVisible = offer.Text != null;
            check.Text = offer.IsVisible ? L.T("View update") : L.T("Check for updates");
#if FIREBASE_BETA
            var status = FirebaseBetaUpdates.CheckStatus();
            testerStatus.Text = L.T(status);
            testerStatus.IsVisible = !offer.IsVisible;
            if (status == BetaUpdatePolicy.SignIn) check.Text = L.T("Sign in");
#endif
        }

        card.Loaded += (_, _) =>
        {
            session = (Platform.CurrentActivity as MainActivity)?.Updates;
            if (session != null) session.Changed += Refresh;
            Refresh();
        };
        card.Unloaded += (_, _) =>
        {
            if (session != null) session.Changed -= Refresh;
            session = null;
        };
        return card;
    }
}
#endif
