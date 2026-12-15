using System.Text;

namespace Goblin_Vault.Services;

internal sealed partial class Community
{
    internal static readonly string[] Categories = ["invites","activity","updates"];
#if WINDOWS
    internal static string AlertHeading => DesktopAlerts.RemoteConfigured ? "Push on this device" : "Desktop notifications";
    internal static string AlertGuide => DesktopAlerts.RemoteConfigured ? PushGuide :
        "Choose which alerts Windows shows when the inbox syncs. Keep Goblin Vault running, even minimized. All messages stay in the bell.";
#else
    internal const string AlertHeading = "Push on this device";
    internal const string AlertGuide = PushGuide;
#endif
    private const string PushGuide = "Choose push alerts for invitations, shared activity and updates independently. Muted messages still reach the bell.";
    internal static string CategoryTitle(string category) => L.T(category switch {
        "invites" => "Invitations and access", "activity" => "Shared account activity", _ => "App updates"
    });
    private const string Installation = "gv-installation-v1";
    private const string ActivePush = "gv-active-push";
    private string PushKey => "gv-push-" + SharingCrypto.Fingerprint(Encoding.UTF8.GetBytes(uid));
    private string Options => Preferences.Get(PushKey,"");
    internal bool Enabled(string category) => Options.Split(',').Contains(category);
    internal static bool Allowed(string category) => Categories.Contains(category) && Preferences.Get(ActivePush,"").Split(',').Contains(category);
    internal string PushStatus { get; private set; } = "";
    private string? registered, channel;
    private static string? pendingAlert;

    internal static void OpenAlert(string? id)
    {
        if (!Guid.TryParseExact(id,"N",out _)) return;
        pendingAlert = id;
        if (AccountSync.Current != null) MainThread.BeginInvokeOnMainThread(() => {
            var current = Current;
            if (!current.Active) return;
            // A cached message is safe to open even if the network is slow.
            current.Changed?.Invoke(current,EventArgs.Empty);
            if (pendingAlert != null) _ = current.RefreshAsync();
        });
    }
    internal InboxMessage? TakeAlert()
    {
        if (pendingAlert == null || !Active) return null;
        var alert = Messages.FirstOrDefault(m => m.Id == pendingAlert);
        if (alert != null) pendingAlert = null;
        return alert;
    }

    internal async Task SetEnabled(string category,bool enabled)
    {
        if (!Categories.Contains(category)) return;
#if WINDOWS
        if (enabled && DesktopAlerts.Error() is { } reason)
        {
            PushStatus = reason;
            Changed?.Invoke(this,EventArgs.Empty);
            return;
        }
#endif
#if ANDROID
        if (enabled && OperatingSystem.IsAndroidVersionAtLeast(33) &&
            await Permissions.RequestAsync<Permissions.PostNotifications>() != PermissionStatus.Granted)
        {
            PushStatus = L.T("Allow notifications in device settings first.");
            Changed?.Invoke(this,EventArgs.Empty);
            return;
        }
#endif
        if (AccountData.UserId != uid) return;
        var options = string.Join(",",Categories.Where(c => c == category ? enabled : Enabled(c)));
        Preferences.Set(PushKey, options);
        if (Active) Preferences.Set(ActivePush,options);
        PushStatus = "";
        await RefreshAsync();
    }
    internal static void TokenChanged()
    {
        MainThread.BeginInvokeOnMainThread(() => {
            if (AccountSync.Current == null) return;
            Current.channel = null;
            _ = Current.RefreshAsync();
        });
    }
    private async Task SyncDevice()
    {
        var options = Options;
        Preferences.Set(ActivePush,options);
#if WINDOWS
        if (options.Length > 0 && DesktopAlerts.Error() is { } reason)
        {
            PushStatus = reason;
            return;
        }
        // Local desktop alerts never upload an installation or a channel.
        if (!DesktopAlerts.RemoteConfigured)
        {
            PushStatus = desktopError ?? "";
            if (!Preferences.ContainsKey(Installation)) return;
            options = "";
        }
#endif
        if (options.Length == 0 && registered == null && !Preferences.ContainsKey(Installation)) return;
        try {
#if WINDOWS
            if (options.Length != 0 && !ChannelReady()) return;
#else
            if (options.Length != 0 && channel == null) channel = await Channel();
#endif
            EnsureActive();
            if (options.Length != 0 && string.IsNullOrEmpty(channel))
            {
                PushStatus = L.T("Push is unavailable on this device. Your inbox still works.");
                return;
            }
            var state = options + "/" + channel;
            if (registered == state) { PushStatus = ""; return; }
            await Device(options);
            registered = state;
            PushStatus = "";
        } catch { PushStatus = L.T("Push settings are waiting to sync."); }
    }
    private Task Device(string options)
    {
        var installation = Preferences.Get(Installation,"");
        if (installation == "") { installation = Guid.NewGuid().ToString("N"); Preferences.Set(Installation,installation); }
        return Send(new {op="device",installation,platform=DeviceInfo.Platform == DevicePlatform.Android ? "android" : "windows",
            token=channel ?? "",categories=options.Split(',',StringSplitOptions.RemoveEmptyEntries)});
    }
    internal async Task SignOutAsync()
    {
        Preferences.Remove(ActivePush);
        pendingAlert = null;
#if WINDOWS
        await DesktopAlerts.ClearAsync();
#endif
        try {
            if (Active && Configured && Preferences.ContainsKey(Installation)) await Device("").WaitAsync(TimeSpan.FromSeconds(3));
        } catch { /* Device alerts are generic and locally suppressed after logout. */ }
        Stop();
        Preferences.Remove(ActivePush);
    }
#if ANDROID
    private static Task<string?> Channel() => VaultMessaging.Token();
#elif !WINDOWS
    private static Task<string?> Channel() => Task.FromResult<string?>(null);
#endif
}
