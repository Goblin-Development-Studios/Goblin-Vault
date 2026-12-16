#if FIREBASE_BETA
using Android.Gms.Extensions;
using Com.Imperium.Goblinvault.Beta;
using Goblin_Vault.Services;
using AlertDialog = Android.App.AlertDialog;

namespace Goblin_Vault;

internal sealed class FirebaseBetaUpdates(MainActivity activity)
{
    private bool _active, _busy, _offeredSignIn, _checkOnResume;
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

    public void Resume(bool opening)
    {
        _active = true;
        if (opening || _checkOnResume)
        {
            _checkOnResume = false;
            _ = CheckAsync();
        }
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
            if (!BetaDistribution.IsSignedIn)
            {
                activity.Updates.Available = null;
                if (!manual)
                {
                    if (!_offeredSignIn)
                    {
                        _offeredSignIn = true;
                        Offer(L.T(BetaUpdatePolicy.Title), L.T(BetaUpdatePolicy.SignIn), L.T("Sign in"),
                            () => CheckAsync(manual: true));
                    }
                    return;
                }
                activity.Updates.ExternalFlow = true;
                using var signIn = await BetaDistribution.SignIn()!.AsAsync<Java.Lang.String>();
                activity.Updates.ExternalFlow = false;
                activity.Updates.Notify();
                if (signIn?.ToString() != "OK")
                {
                    ShowResult(signIn?.ToString(), true);
                    return;
                }
                // The browser can finish before Android resumes the main activity.
                if (!_active) { _checkOnResume = true; return; }
            }

            var build = long.Parse(AppInfo.Current.BuildString, System.Globalization.CultureInfo.InvariantCulture);
            using var status = await BetaDistribution.Check(build)!.AsAsync<Java.Lang.String>();
            result = status?.ToString();
            if (result == "AUTHENTICATION_FAILURE")
            {
                BetaDistribution.SignOut();
                activity.Updates.Notify();
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Firebase beta update check failed: {ex.GetType().Name}");
        }
        finally
        {
            activity.Updates.ExternalFlow = false;
            _busy = false;
        }
        if (activity.IsFinishing || activity.IsDestroyed) return;
        if (BetaUpdatePolicy.OfferedVersion(result) is { } version)
        {
            var announcement = L.F($"Goblin Vault {version} is available.");
            activity.Updates.Available = announcement;
            if (_active) Offer(L.T("Update available"), announcement, L.T("Update now"), InstallAsync);
            else _checkOnResume = true;
            return;
        }
        if (result is "UPDATE_NOT_AVAILABLE" or "AUTHENTICATION_FAILURE")
            activity.Updates.Available = null;
        ShowResult(result, manual);
    }

    private void Offer(string title, string text, string accept, Func<Task> proceed)
    {
        var dialog = new AlertDialog.Builder(activity);
        dialog.SetTitle(title);
        dialog.SetMessage(text);
        dialog.SetPositiveButton(accept, async (_, _) => { _message = null; await proceed(); });
        dialog.SetNegativeButton(L.T("Later"), (_, _) => { });
        _message = dialog.Show();
    }

    private async Task InstallAsync()
    {
        if (!_active || _busy) return;
        _busy = true;
        string? result = null;
        try
        {
            var progress = new AlertDialog.Builder(activity);
            progress.SetTitle(L.T("Downloading update…"));
            progress.SetView(new Android.Widget.ProgressBar(activity));
            _message = progress.Show();
            activity.Updates.ExternalFlow = true;
            using var status = await BetaDistribution.Install()!.AsAsync<Java.Lang.String>();
            result = status?.ToString();
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Firebase install failed: {ex.GetType().Name}");
            result = "INSTALLATION_FAILURE";
        }
        finally
        {
            activity.Updates.ExternalFlow = false;
            _busy = false;
            _message?.Dismiss();
        }
        // A cached release can expire while the offer is open. Recheck before claiming it's current.
        if (result == "UPDATE_NOT_AVAILABLE") await CheckAsync(manual: true);
        else ShowResult(result, true);
    }

    private void ShowResult(string? result, bool manual)
    {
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
