using Android.App;
using Android.Content.PM;
using Android.OS;

namespace Goblin_Vault
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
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
