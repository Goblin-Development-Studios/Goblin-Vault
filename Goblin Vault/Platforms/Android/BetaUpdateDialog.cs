#if FIREBASE_BETA
using Android.App;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Goblin_Vault.Services;
using AColor = Android.Graphics.Color;
using Layout = Android.Widget.LinearLayout.LayoutParams;
using AButton = Android.Widget.Button;
using AScroll = Android.Widget.ScrollView;

namespace Goblin_Vault;

// The Firebase overlay can appear before MAUI navigation and the vault are ready.
// Keep one native window from the version offer through the last byte.
internal sealed class BetaUpdateDialog
{
    private const int Fill = ViewGroup.LayoutParams.MatchParent;
    private const int Fit = ViewGroup.LayoutParams.WrapContent;
    private const string Ink = "#183A2E", Muted = "#476355", Green = "#206347";
    private readonly Dialog _window;
    private readonly LinearLayout _actions, _meter;
    private readonly TextView _status, _percent, _amount;
    private readonly Android.Widget.ProgressBar _bar;
    private readonly AButton _accept;
    private readonly BetaDownload _progress = new();
    private readonly int _width;

    public bool IsShowing => _window.IsShowing;
    public void Dismiss() => _window.Dismiss();

    public BetaUpdateDialog(MainActivity activity, string version, string notes)
    {
        var metrics = activity.Resources!.DisplayMetrics!;
        int Dp(int value) => (int)Math.Round(value * metrics.Density);
        int available = activity.Window?.DecorView.Width ?? 0;
        _width = Math.Min(Dp(420), (available > 0 ? available : metrics.WidthPixels) - Dp(32));

        GradientDrawable Surface(string color, int radius)
        {
            var surface = new GradientDrawable();
            surface.SetColor(AColor.ParseColor(color));
            surface.SetCornerRadius(Dp(radius));
            return surface;
        }

        TextView Label(string text, int size, string color, bool bold = false)
        {
            var label = new TextView(activity) { Text = text, TextSize = size };
            label.SetTextColor(AColor.ParseColor(color));
            if (bold) label.SetTypeface(Android.Graphics.Typeface.DefaultBold, Android.Graphics.TypefaceStyle.Bold);
            return label;
        }

        AButton ActionButton(string key, bool primary)
        {
            var button = new AButton(activity) { Text = L.T(key), TextSize = 15, Gravity = GravityFlags.Center };
            button.SetAllCaps(false);
            button.SetMinWidth(0);
            button.SetMinHeight(Dp(48));
            button.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
            button.SetTextColor(AColor.ParseColor(primary ? "#FFFFFF" : Ink));
            button.Background = new RippleDrawable(ColorStateList.ValueOf(AColor.ParseColor("#287BA88B")),
                Surface(primary ? Green : "#E6F1EA", 14), null);
            return button;
        }

        _window = new Dialog(activity);
        _window.RequestWindowFeature((int)WindowFeatures.NoTitle);
        _window.Window!.SetBackgroundDrawable(new ColorDrawable(AColor.Transparent));
        _window.Window.SetDimAmount(0.48f);

        var scroll = new AScroll(activity) { Background = Surface("#FFFFFF", 24), ClipToOutline = true };
        var panel = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
        scroll.AddView(panel, Fill, Fit);
        var header = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetBackgroundColor(AColor.ParseColor(Ink));
        header.SetPadding(Dp(20), Dp(20), Dp(20), Dp(20));
        var logo = new ImageView(activity) { ImportantForAccessibility = ImportantForAccessibility.No };
        logo.SetImageResource(activity.ApplicationInfo!.Icon);
        header.AddView(logo, Dp(54), Dp(54));
        var heading = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
        heading.SetPadding(Dp(14), 0, 0, 0);
        heading.AddView(Label("Goblin Vault", 20, "#FFFFFF", true));
        heading.AddView(Label(version, 15, "#F1D391", true));
        header.AddView(heading, new Layout(0, Fit, 1));
        panel.AddView(header, Fill, Fit);

        var body = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
        body.SetPadding(Dp(20), Dp(18), Dp(20), Dp(20));
        panel.AddView(body, Fill, Fit);
        body.AddView(Label(L.T("Update available"), 20, Ink, true));
        if (!string.IsNullOrWhiteSpace(notes))
        {
            var summary = Label(notes, 15, Muted);
            summary.SetLineSpacing(Dp(2), 1);
            body.AddView(summary, new Layout(Fill, Fit) { TopMargin = Dp(8) });
        }

        var stack = _width < Dp(315) || activity.Resources.Configuration!.FontScale > 1.2f;
        _actions = new LinearLayout(activity) { Orientation = stack ? Android.Widget.Orientation.Vertical : Android.Widget.Orientation.Horizontal };
        var later = ActionButton("Later", false);
        later.Click += (_, _) => Dismiss();
        _accept = ActionButton("Update now", true);
        _actions.AddView(later, stack ? new Layout(Fill, Fit) : new Layout(0, Fit, 1));
        _actions.AddView(_accept, stack ? new Layout(Fill, Fit) { TopMargin = Dp(10) } :
            new Layout(0, Fit, 1.5f) { LeftMargin = Dp(10) });
        body.AddView(_actions, new Layout(Fill, Fit) { TopMargin = Dp(20) });

        _meter = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical, Visibility = ViewStates.Gone };
        var row = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Horizontal };
        _status = Label(L.T("Downloading update…"), 15, Green, true);
        _percent = Label("", 16, Green, true);
        row.AddView(_status, new Layout(0, Fit, 1));
        row.AddView(_percent);
        _meter.AddView(row, Fill, Fit);
        var tint = ColorStateList.ValueOf(AColor.ParseColor(Green));
        _bar = new Android.Widget.ProgressBar(activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Indeterminate = true, Max = 100, ProgressTintList = tint, IndeterminateTintList = tint,
            ProgressBackgroundTintList = ColorStateList.ValueOf(AColor.ParseColor("#DDECE3"))
        };
        _meter.AddView(_bar, Fill, Dp(24));
        _amount = Label("", 14, Muted);
        _meter.AddView(_amount);
        _meter.AddView(Label(L.T("You can confirm or cancel the installation in Android."), 14, Muted),
            new Layout(Fill, Fit) { TopMargin = Dp(8) });
        var hide = ActionButton("Hide progress", false);
        hide.Click += (_, _) => Dismiss();
        _meter.AddView(hide, new Layout(Fill, Fit) { TopMargin = Dp(14) });
        body.AddView(_meter, new Layout(Fill, Fit) { TopMargin = Dp(18) });
        _window.SetContentView(scroll);
    }

    public void Show(Func<Task> start)
    {
        _accept.Click += async (_, _) => await start();
        _window.Show();
        _window.Window!.SetLayout(_width, Fit);
    }

    public ResultReceiver BeginDownload()
    {
        _window.SetCanceledOnTouchOutside(false);
        _actions.Visibility = ViewStates.Gone;
        _meter.Visibility = ViewStates.Visible;
        _meter.Post(() => _meter.RequestRectangleOnScreen(new Android.Graphics.Rect(0, 0, _meter.Width, _meter.Height)));
        return new Receiver(this);
    }

    private void Render(Bundle data)
    {
        if (!IsShowing) return;
        _progress.Report(data.GetString("status"), data.GetLong("downloaded"), data.GetLong("total"));
        if (_progress.Percent is int percent)
        {
            _bar.Indeterminate = false;
            _bar.Progress = percent;
            _percent.Text = $"{percent}%";
        }
        if (_progress.Ready) _status.Text = L.T("Download complete");
        var mb = (_progress.Bytes / 1_000_000m).ToString("0.0", L.NumberCulture);
        _amount.Text = _progress.Total > 0
            ? $"{mb} / {(_progress.Total / 1_000_000m).ToString("0.0", L.NumberCulture)} MB"
            : $"{mb} MB";
    }

    // Deliver callbacks on the UI thread without retaining a destroyed Activity.
    private sealed class Receiver(BetaUpdateDialog dialog) : ResultReceiver(new Android.OS.Handler(Looper.MainLooper!))
    {
        private readonly WeakReference<BetaUpdateDialog> _target = new(dialog);
        protected override void OnReceiveResult(int code, Bundle? data)
        {
            if (data != null && _target.TryGetTarget(out var target)) target.Render(data);
        }
    }
}
#endif
