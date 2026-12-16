using Android.App;
using Android.Content.PM;
using Android.OS;
#if FIREBASE_BETA
using AndroidUpdates = Goblin_Vault.FirebaseBetaUpdates;
#else
using AndroidUpdates = Goblin_Vault.PlayUpdates;
#endif

namespace Goblin_Vault
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        private AndroidUpdates? _updates;
        internal Services.UpdateSession Updates { get; } = new();
        internal static bool UpdatesEnabled => AndroidUpdates.Enabled;
#if FIREBASE_BETA
        internal const string UpdateTitle = Services.BetaUpdatePolicy.Title;
        internal const string UpdateGuide = Services.BetaUpdatePolicy.Guide;
        internal const string UpdateTarget = "check-beta-update";
#else
        internal const string UpdateTitle = "Google Play updates";
        internal const string UpdateGuide = "Goblin Vault checks Google Play each time you open the app and offers available updates. Tap the bell, then Updates to check again. Google Play may require an urgent update before you continue.";
        internal const string UpdateTarget = "check-play-update";
#endif
        internal Task CheckForUpdatesAsync() => _updates?.CheckAsync(manual: true) ?? Task.CompletedTask;

        protected override void OnPostResume()
        {
            base.OnPostResume();
            if (UpdatesEnabled)
                (_updates ??= new AndroidUpdates(this)).Resume(Updates.Resume());
        }

        protected override void OnPause()
        {
            Updates.Pause();
            _updates?.Pause();
            base.OnPause();
        }

        protected override void OnStop()
        {
            Updates.Background();
            base.OnStop();
        }

        protected override void OnDestroy()
        {
            _updates?.Stop();
            base.OnDestroy();
        }

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            if (savedInstanceState == null) Services.Community.OpenAlert(Intent?.GetStringExtra("inbox"));
        }
        protected override void OnNewIntent(Android.Content.Intent? intent)
        {
            base.OnNewIntent(intent);
            Services.Community.OpenAlert(intent?.GetStringExtra("inbox"));
        }
    }
}
