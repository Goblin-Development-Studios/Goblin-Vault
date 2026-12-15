using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Windows.PushNotifications;

namespace Goblin_Vault.Services;

internal static class DesktopAlerts
{
    private static bool registered;
    private static bool listening;
    private static readonly Guid ObjectId = Guid.TryParse(FirebaseClientConfiguration.Current.WindowsPushObjectId,
        out var id) ? id : Guid.Empty;
    internal static bool RemoteConfigured { get; } = SupportsRemote();
    private static bool SupportsRemote()
    {
        try { return ObjectId != Guid.Empty && PushNotificationManager.IsSupported(); }
        catch (Exception) { return false; }
    }

    internal static void Initialize()
    {
        if (registered) return;
        try
        {
            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked -= Invoked;
            manager.NotificationInvoked += Invoked;
            manager.Register();
            registered = true;
            if (RemoteConfigured)
            {
                var push = PushNotificationManager.Default;
                push.PushReceived += (_,_) => MainThread.BeginInvokeOnMainThread(() => {
                    if (AccountSync.Current != null) _ = Community.Current.RefreshAsync();
                });
                push.Register();
                listening = true;
            }
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == ExtendedActivationKind.AppNotification &&
                activation.Data is AppNotificationActivatedEventArgs alert) Activate(alert.Argument);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Windows notification setup failed ({e.HResult:X})."); }
    }

    internal static string? Error()
    {
        Initialize();
        try
        {
            if (registered)
                return AppNotificationManager.Default.Setting == AppNotificationSetting.Enabled
                    ? null : L.T("Allow notifications in device settings first.");
        }
        catch (Exception) { }
        return L.T("Push is unavailable on this device. Your inbox still works.");
    }

    private static void Invoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        MainThread.BeginInvokeOnMainThread(() => Activate(args.Argument));

    internal static void Activate(string argument)
    {
        const string prefix = "inbox=";
        if (!argument.StartsWith(prefix,StringComparison.Ordinal) ||
            !Guid.TryParseExact(argument[prefix.Length..],"N",out var id)) return;
        Community.OpenAlert(id.ToString("N"));
#if !SHARING_DESKTOP_TEST
        if (Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is Microsoft.UI.Xaml.Window window)
            window.Activate();
#endif
    }

    internal static void Show(InboxMessage message, bool silent)
    {
        if (Error() != null) return;
        var alert = new AppNotificationBuilder()
            .AddArgument("inbox",message.Id)
            .AddText("Goblin Vault")
            .AddText(Community.CategoryTitle(message.Category))
            .BuildNotification();
        alert.Tag = message.Id[..16];
        alert.Group = "gv-inbox";
        alert.Expiration = DateTimeOffset.Now.AddHours(1);
        alert.SuppressDisplay = silent;
#if DEBUG && SHARING_DESKTOP_TEST
        alert.SuppressDisplay = true;
#endif
        AppNotificationManager.Default.Show(alert);
    }

    internal static async Task ClearAsync()
    {
        if (!registered) return;
        try { await AppNotificationManager.Default.RemoveByGroupAsync("gv-inbox"); }
        catch (Exception) { /* A disabled notification service must never block logout. */ }
    }

    internal static async Task<PushNotificationChannel?> RequestChannel(CancellationToken cancellation)
    {
        if (!listening) return null;
        var result = await PushNotificationManager.Default.CreateChannelAsync(ObjectId).AsTask(cancellation);
        return result.Status == PushNotificationChannelStatus.CompletedSuccess ? result.Channel : null;
    }
}

internal sealed partial class Community
{
    private string[] localCategories = [];
    private string? desktopError;
    private PushNotificationChannel? activeChannel;
    private bool requestingChannel;
    private DateTimeOffset retryChannelAt;

    private void NotifyNewMessages(InboxMessage[] incoming)
    {
        // Baseline on sign-in and on each opt-in. Do not replay old inbox items
        // on startup, retries, read state changes or re-enabling a category.
        if (DesktopAlerts.RemoteConfigured) return;
        desktopError = null;
        var enabled = Categories.Where(Enabled).ToArray();
        if (stamp != null && localCategories.Length > 0)
        {
            var seen = Messages.Select(m => m.Id).ToHashSet();
            // Only the newest item in a batch needs a banner. The rest still
            // go to Notification Center.
            var silent = false;
            foreach (var m in incoming.Where(m => !m.Read && m.Id != pendingAlert &&
                localCategories.Contains(m.Category) && enabled.Contains(m.Category) &&
                Guid.TryParseExact(m.Id,"N",out _) && seen.Add(m.Id)))
            {
                try { DesktopAlerts.Show(m,silent); silent = true; }
                catch (Exception) { desktopError = L.T("Push is unavailable on this device. Your inbox still works."); }
            }
        }
        localCategories = enabled;
    }

    // WNS may retry for minutes. Never hold the inbox/ledger semaphore waiting
    // for it. Re-enter the normal sync path with the latest category choices.
    private bool ChannelReady()
    {
        var now = DateTimeOffset.UtcNow;
        if (activeChannel?.ExpirationTime > now.AddDays(1)) return true;
        if (!requestingChannel && now >= retryChannelAt) _ = RenewChannel();
        PushStatus = L.T("Push settings are waiting to sync.");
        return false;
    }

    private async Task RenewChannel()
    {
        requestingChannel = true;
        try
        {
            var next = await DesktopAlerts.RequestChannel(lifetime.Token);
            if (!Active || next == null) return;
            activeChannel = next;
            channel = next.Uri.AbsoluteUri;
            _ = RefreshAsync();
        }
        catch (Exception) { /* Retry after the next sync interval. */ }
        finally
        {
            requestingChannel = false;
            retryChannelAt = DateTimeOffset.UtcNow.AddMinutes(5);
        }
    }
}
