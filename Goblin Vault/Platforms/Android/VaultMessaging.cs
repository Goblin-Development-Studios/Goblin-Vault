using Android.App;
using Android.Content;
using Android.Gms.Extensions;
using AndroidX.Core.App;
using Firebase.Messaging;
using Goblin_Vault.Services;

namespace Goblin_Vault;

[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class VaultMessaging : FirebaseMessagingService
{
    private static bool ready;
    internal static void Initialize(Context app)
    {
        var config = FirebaseClientConfiguration.Current;
        if (config.AndroidAppId.Length == 0 || config.MessagingSenderId.Length == 0) return;
        try {
            // The registered Android app can use a different key from REST sign-in.
            var options = new Firebase.FirebaseOptions.Builder()
                .SetApplicationId(config.AndroidAppId)
                .SetApiKey(string.IsNullOrWhiteSpace(config.MessagingApiKey) ? config.ApiKey : config.MessagingApiKey)
                .SetProjectId(config.DatabaseUrl.Split("https://").Last().Split("-default-rtdb")[0])
                .SetGcmSenderId(config.MessagingSenderId).Build();
            if (Firebase.FirebaseApp.GetApps(app)!.Count == 0) Firebase.FirebaseApp.InitializeApp(app,options);
            Community.InitializeAppCheck();
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && app.GetSystemService(NotificationService) is NotificationManager manager)
                foreach (var c in Community.Categories)
                    manager.CreateNotificationChannel(new NotificationChannel(c, Community.CategoryTitle(c), NotificationImportance.Default));
            ready = true;
        } catch (Exception error) {
            ready = false;
            System.Diagnostics.Debug.WriteLine($"Firebase setup failed ({error.GetType().Name})");
        }
    }
    internal static async Task<string?> Token()
    {
        if (!ready || NotificationManagerCompat.From(Android.App.Application.Context)?.AreNotificationsEnabled() != true) return null;
        var token = await FirebaseMessaging.Instance.GetToken().AsAsync<Java.Lang.String>();
        return token?.ToString();
    }
    public override void OnNewToken(string token) => Community.TokenChanged();
    public override void OnMessageReceived(RemoteMessage message)
    {
        if (!message.Data.TryGetValue("category",out var kind) || !Community.Allowed(kind) ||
            !message.Data.TryGetValue("id",out var id) || !Guid.TryParseExact(id,"N",out var guid)) return;
        var intent = new Intent(this,typeof(MainActivity)).PutExtra("inbox",id).AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var tap = PendingIntent.GetActivity(this,guid.GetHashCode(),intent,PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(this,kind);
        builder.SetSmallIcon(Resource.Drawable.vault_bell);
        builder.SetContentTitle("Goblin Vault");
        builder.SetContentText(Community.CategoryTitle(kind));
        builder.SetAutoCancel(true);
        builder.SetContentIntent(tap);
        NotificationManagerCompat.From(this)?.Notify(id,0,builder.Build());
        if (AccountSync.Current != null) MainThread.BeginInvokeOnMainThread(() => _ = Community.Current.RefreshAsync());
    }
}
