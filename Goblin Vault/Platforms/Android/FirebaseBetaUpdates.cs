#if FIREBASE_BETA
using Android.Gms.Extensions;
using Com.Imperium.Goblinvault.Beta;
using Goblin_Vault.Services;
using AlertDialog = Android.App.AlertDialog;

namespace Goblin_Vault;

internal sealed class FirebaseBetaUpdates(MainActivity activity)
{
    private const string LastAttempt = "firebase-beta-last-check";
    private bool _active, _busy;
    private AlertDialog? _message;

    public static bool Enabled => FirebaseClientConfiguration.Current.AndroidAppId.Length > 0;

    public static string CheckStatus()
    {
        try { return BetaUpdatePolicy.Status(BetaDistribution.IsSignedIn); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Firebase tester status unavailable: {ex.GetType().Name}");
            return BetaUpdatePolicy.Status(null);
        }
    }

    public void Resume()
    {
        _active = true;
        _ = CheckAsync();
    }

    public void Pause() => _active = false;

    public void Stop()
    {
        _active = false;
        _message?.Dismiss();
    }

    public async Task CheckAsync(bool manual = false)
    {
        if (!_active || _busy || _message?.IsShowing == true) return;
        _busy = true;
        string? result = null;
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!BetaUpdatePolicy.ShouldCheck(manual, BetaDistribution.IsSignedIn,
                Preferences.Default.Get(LastAttempt, 0L), now)) return;

            // Record before opening sign-in so returning from the browser does not start a second flow.
            Preferences.Default.Set(LastAttempt, now);
            using var status = await BetaDistribution.Check()!.AsAsync<Java.Lang.String>();
            result = status?.ToString();
            if (result == "AUTHENTICATION_FAILURE") BetaDistribution.SignOut();
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Firebase beta update check failed: {ex.GetType().Name}");
        }
        finally { _busy = false; }

        if (!_active || activity.IsFinishing || activity.IsDestroyed ||
            BetaUpdatePolicy.Message(result, manual) is not { } text) return;
        var dialog = new AlertDialog.Builder(activity);
        dialog.SetTitle(L.T(BetaUpdatePolicy.Title));
        dialog.SetMessage(L.T(text));
        dialog.SetPositiveButton(L.T("OK"), (_, _) => { });
        _message = dialog.Show();
    }
}
#endif
