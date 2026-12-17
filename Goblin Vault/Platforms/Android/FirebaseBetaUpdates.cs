#if FIREBASE_BETA
using Android.Gms.Extensions;
using Com.Imperium.Goblinvault.Beta;
using Goblin_Vault.Services;
using AlertDialog = Android.App.AlertDialog;

namespace Goblin_Vault;

internal sealed class FirebaseBetaUpdates(MainActivity activity)
{
    private bool _active, _busy, _checkOnResume;
    private AlertDialog? _message;
    private BetaUpdateDialog? _offer;

    public static bool Enabled => FirebaseClientConfiguration.Current.AndroidAppId.Length > 0;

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
        _offer?.Dismiss();
        _offer = null;
    }

    private async Task CheckAsync(bool signInRequested = false)
    {
        if (!_active || _busy || _message?.IsShowing == true || _offer?.IsShowing == true) return;
        _busy = true;
        string? result = null;
        try
        {
            if (!BetaDistribution.IsSignedIn)
            {
                if (!signInRequested)
                {
                    // A dismissed sign-in can be retried on the next real opening.
                    Offer(L.T(BetaUpdatePolicy.Title), L.T(BetaUpdatePolicy.SignIn), L.T("Sign in"),
                        () => CheckAsync(signInRequested: true));
                    return;
                }
                activity.Updates.ExternalFlow = true;
                using var signIn = await BetaDistribution.SignIn()!.AsAsync<Java.Lang.String>();
                activity.Updates.ExternalFlow = false;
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
            if (result == "AUTHENTICATION_FAILURE") BetaDistribution.SignOut();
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
            if (_active)
            {
                _offer = new BetaUpdateDialog(activity, version, BetaUpdatePolicy.OfferedNotes(result));
                _offer.Show(InstallAsync);
            }
            else _checkOnResume = true;
            return;
        }
        ShowResult(result, signInRequested);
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
        if (!_active || _busy || _offer is not { IsShowing: true } offer) return;
        _busy = true;
        string? result = null;
        try
        {
            var receiver = offer.BeginDownload();
            activity.Updates.ExternalFlow = true;
            using var status = await BetaDistribution.Install(receiver)!.AsAsync<Java.Lang.String>();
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
            offer.Dismiss();
            _offer = null;
        }
        // A cached release can expire while the offer is open.
        if (result == "UPDATE_NOT_AVAILABLE") await CheckAsync();
        else ShowResult(result, true);
    }

    private void ShowResult(string? result, bool userInitiated)
    {
        if (!_active || activity.IsFinishing || activity.IsDestroyed ||
            BetaUpdatePolicy.Message(result, userInitiated) is not { } text) return;
        var dialog = new AlertDialog.Builder(activity);
        dialog.SetTitle(L.T(BetaUpdatePolicy.Title));
        dialog.SetMessage(L.T(text));
        dialog.SetPositiveButton(L.T("OK"), (_, _) => { });
        _message = dialog.Show();
    }
}
#endif
