using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Widget;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
[assembly: Application(UsesCleartextTraffic = true)]

namespace GoblinVault.RecordChecks;

[Activity(Name = "com.imperium.goblinvault.recordchecks.TestActivity", Exported = true)]
public class TestActivity : Activity
{
    protected override async void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        var label = new TextView(this) { Text = "Testing the synthetic vault on the USB-connected PC…" };
        SetContentView(label);
        try
        {
            var stage = Intent?.GetStringExtra("stage") ?? "";
            if (stage == "performance")
            {
                var directory = CacheDir!.AbsolutePath;
                var timings = await Task.Run(() => LedgerPerformanceCheck.Run(directory));
                label.Text = timings;
                Log.Info("GoblinRecordCheck", timings);
                return;
            }
            if (stage is not ("migrate" or "receive")) throw new ArgumentException("Expected phone stage");
            var result = await DeviceRecordChecks.Run(stage, Intent!.GetStringExtra("run") ?? "");
            label.Text = result;
            Log.Info("GoblinRecordCheck", result);
        }
        catch (Exception ex)
        {
            label.Text = ex.Message;
            Log.Error("GoblinRecordCheck", ex.ToString());
        }
    }
}
