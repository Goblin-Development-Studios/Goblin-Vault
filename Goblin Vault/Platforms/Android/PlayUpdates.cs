using Android.App;
using Android.Gms.Extensions;
using Goblin_Vault.Services;
using Xamarin.Google.Android.Play.Core.AppUpdate;
using Xamarin.Google.Android.Play.Core.AppUpdate.Install;
using Xamarin.Google.Android.Play.Core.AppUpdate.Install.Model;
using AlertDialog = Android.App.AlertDialog;

namespace Goblin_Vault;

// Play owns downloading, verification, user consent and installation. No APK download
// URLs, notification preferences or Firebase credentials participate in this flow.
internal sealed class PlayUpdates(MainActivity activity) : Java.Lang.Object, IInstallStateUpdatedListener
{
    public static bool Enabled { get; } = IsPlayInstall();
    private IAppUpdateManager? _manager;
    private AlertDialog? _dialog;
    private bool _active, _busy, _downloadFinished, _retryRequired;

    private static bool IsPlayInstall()
    {
        try
        {
            var app = Android.App.Application.Context;
            var installer = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? app.PackageManager?.GetInstallSourceInfo(app.PackageName!).InstallingPackageName
                : app.PackageManager?.GetInstallerPackageName(app.PackageName!);
            return installer == "com.android.vending";
        }
        catch (Java.Lang.Exception) { return false; }
    }

    public void Resume(bool opening)
    {
        _active = true;
        if (_retryRequired) RequireRetry();
        else if (opening || _downloadFinished)
        {
            _downloadFinished = false;
            _ = CheckAsync();
        }
    }

    public void Pause() => _active = false;

    public void Stop()
    {
        _active = false;
        _dialog?.Dismiss();
        _manager?.UnregisterListener(this);
        _manager = null;
    }

    public void OnStateUpdate(InstallState? state)
    {
        if (state?.InstallStatus() != InstallStatus.Downloaded) return;
        activity.RunOnUiThread(() =>
        {
            if (!_active || _busy) _downloadFinished = true;
            else _ = CheckAsync();
        });
    }

    private static PlayUpdateState State(AppUpdateInfo info)
    {
        if (info.UpdateAvailability() == UpdateAvailability.DeveloperTriggeredUpdateInProgress)
            return PlayUpdateState.Resuming;
        if (info.InstallStatus() == InstallStatus.Downloaded) return PlayUpdateState.Downloaded;
        if (info.InstallStatus() is InstallStatus.Downloading or InstallStatus.Pending or InstallStatus.Installing)
            return PlayUpdateState.Downloading;
        return info.UpdateAvailability() switch
        {
            UpdateAvailability.UpdateAvailable => PlayUpdateState.Available,
            UpdateAvailability.UpdateNotAvailable => PlayUpdateState.Current,
            _ => PlayUpdateState.Unknown
        };
    }

    public async Task CheckAsync(bool manual = false)
    {
        if (!_active || _busy || _dialog?.IsShowing == true) return;
        _busy = true;
        try
        {
            if (_manager == null)
            {
                var manager = AppUpdateManagerFactory.Create(activity.ApplicationContext!)!;
                manager.RegisterListener(this);
                _manager = manager;
            }
            var info = await _manager.GetAppUpdateInfo()!.AsAsync<AppUpdateInfo>();
            if (!_active || info == null) return;
            var state = State(info);
            var action = PlayUpdatePolicy.Decide(state, info.UpdatePriority(),
                info.IsUpdateTypeAllowed(AppUpdateType.Flexible), info.IsUpdateTypeAllowed(AppUpdateType.Immediate),
                manual);
            activity.Updates.Available = action switch
            {
                PlayUpdateAction.Flexible or PlayUpdateAction.Immediate => L.T("Update available"),
                PlayUpdateAction.Restart => L.T("Update ready"),
                _ => null
            };
            switch (action)
            {
                case PlayUpdateAction.Immediate:
                case PlayUpdateAction.Flexible:
                    var required = action == PlayUpdateAction.Immediate;
                    var options = AppUpdateOptions.DefaultOptions(required ? AppUpdateType.Immediate : AppUpdateType.Flexible);
                    activity.Updates.ExternalFlow = true;
                    var result = await _manager.StartUpdateFlow(info, activity, options!)!.AsAsync<Java.Lang.Integer>();
                    if (required && result?.IntValue() != (int)Result.Ok) RequireRetry();
                    else if (result?.IntValue() == (int)Result.Ok) activity.Updates.Available = null;
                    else if (manual && result?.IntValue() != (int)Result.Canceled) Unavailable();
                    break;
                case PlayUpdateAction.Restart:
                    var restart = Dialog(L.T("Update ready"),
                        L.T("Restart Goblin Vault to finish installing the update. Save any changes first."));
                    restart.SetPositiveButton(L.T("Restart now"), async (_, _) => await CompleteAsync());
                    restart.SetNegativeButton(L.T("Later"), (_, _) => { });
                    _dialog = restart.Show();
                    break;
                case PlayUpdateAction.Current:
                    Message(L.T("Goblin Vault is up to date."));
                    break;
                case PlayUpdateAction.Downloading:
                    Message(L.T("Google Play is downloading the update."));
                    break;
                case PlayUpdateAction.Unavailable:
                    Unavailable();
                    break;
            }
        }
        catch (Exception error)
        {
            // Play may be offline or the signed-in account may not own this app.
            System.Diagnostics.Debug.WriteLine($"Play update check failed: {error.GetType().Name}");
            if (manual) Unavailable();
        }
        finally
        {
            activity.Updates.ExternalFlow = false;
            _busy = false;
            if (_downloadFinished && _active)
            {
                _downloadFinished = false;
                _ = CheckAsync();
            }
        }
    }

    private async Task CompleteAsync()
    {
        try
        {
            if (_manager != null) await _manager.CompleteUpdate()!.AsAsync();
        }
        catch (Exception) { Unavailable(); }
    }

    private void RequireRetry()
    {
        _retryRequired = true;
        if (!_active || _dialog?.IsShowing == true) return;
        var retry = Dialog(L.T("Update required"), L.T("Install the required Google Play update to continue."));
        retry.SetCancelable(false);
        retry.SetPositiveButton(L.T("Try again"), (_, _) =>
        {
            _retryRequired = false;
            _dialog = null;
            _ = CheckAsync(manual: true);
        });
        retry.SetNegativeButton(L.T("Close app"), (_, _) => activity.Finish());
        _dialog = retry.Show();
    }

    private void Unavailable() => Message(L.T("Google Play couldn’t provide an update. Try again later."));

    private void Message(string text)
    {
        if (!_active) return;
        var message = Dialog(L.T("Google Play updates"), text);
        message.SetPositiveButton(L.T("OK"), (_, _) => { });
        _dialog = message.Show();
    }

    private AlertDialog.Builder Dialog(string title, string text)
    {
        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(title);
        builder.SetMessage(text);
        return builder;
    }
}
