using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Goblin_Vault.Services;
using Xamarin.Google.MLKit.Vision.Text;
using Paint = Android.Graphics.Paint;
using Camera = Android.Hardware.Camera;
using Frame = Android.Widget.FrameLayout;
using NativeColor = Android.Graphics.Color;

namespace Goblin_Vault;

internal sealed record ReceiptFrame(string Path, string Text);

[Activity(Theme = "@android:style/Theme.Material.NoActionBar", Exported = false, ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class LiveReceiptActivity : Activity, TextureView.ISurfaceTextureListener
{
    private static TaskCompletionSource<ReceiptFrame?>? _pending;
    private TaskCompletionSource<ReceiptFrame?>? _result;
    private TextureView _preview = null!;
    private Frame _holder = null!;
    private Marks _marks = null!;
    private TextView _hint = null!;
    private Android.Widget.Button _review = null!;
    private Camera? _camera;
    private CancellationTokenSource? _session;
    private bool _resumed;
    private bool _useFrame;

    internal static async Task<ReceiptFrame?> ScanAsync()
    {
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            throw new InvalidOperationException(L.T("Camera access is needed for live scanning. You can also choose a photo."));
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException(L.T("Camera unavailable. Choose a receipt photo instead."));
        var completion = new TaskCompletionSource<ReceiptFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_pending is not null) return null;
        _pending = completion;
        try
        {
            activity.StartActivity(new Intent(activity, typeof(LiveReceiptActivity)));
            return await completion.Task;
        }
        finally { if (ReferenceEquals(_pending, completion)) _pending = null; }
    }

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        _result = _pending;
        if (_result is null) { Finish(); return; }
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        var body = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        body.SetFitsSystemWindows(true);
        body.SetBackgroundColor(NativeColor.Black);
        _hint = new TextView(this) { Text = L.T("Fit the products and total in the frame"), TextSize = 17, Gravity = GravityFlags.Center };
        _hint.SetPadding(12, 18, 12, 18);
        body.AddView(_hint);
        _holder = new Frame(this);
        _preview = new TextureView(this) { SurfaceTextureListener = this };
        _marks = new Marks(this);
        _holder.AddView(_preview); _holder.AddView(_marks);
        body.AddView(_holder, new LinearLayout.LayoutParams(-1, 0, 1));
        _review = new Android.Widget.Button(this) { Text = L.T("Review partial scan"), Visibility = ViewStates.Gone };
        _review.Click += (_, _) => _useFrame = true;
        body.AddView(_review);
        var cancel = new Android.Widget.Button(this) { Text = L.T("Cancel") };
        cancel.Click += (_, _) => Finish();
        body.AddView(cancel); SetContentView(body);
    }

    protected override void OnResume() { base.OnResume(); _resumed = true; if (_preview?.IsAvailable == true) Start(); }
    protected override void OnPause() { _resumed = false; Stop(); base.OnPause(); }
    protected override void OnDestroy() { Stop(); _result?.TrySetResult(null); base.OnDestroy(); }
    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => Start();
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { Stop(); return true; }
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    // The preview and OCR share the same upright TextureView pixels. This keeps
    // highlighting registered even when the sensor and display have different ratios.
    private void Start()
    {
        if (!_resumed || _camera is not null || _preview.SurfaceTexture is null) return;
        try
        {
            var info = new Camera.CameraInfo();
            var id = Enumerable.Range(0, Camera.NumberOfCameras).First(i => {
                Camera.GetCameraInfo(i, info); return info.Facing == Android.Hardware.CameraFacing.Back;
            });
            _camera = Camera.Open(id) ?? throw new InvalidOperationException();
            var settings = _camera.GetParameters()!;
            var size = settings.SupportedPreviewSizes!.Where(s => s.Width <= 1920 && s.Height <= 1080)
                .OrderByDescending(s => s.Width * s.Height).FirstOrDefault() ?? settings.PreviewSize!;
            settings.SetPreviewSize(size.Width, size.Height);
            if (settings.SupportedFocusModes?.Contains(Camera.Parameters.FocusModeContinuousPicture) == true)
                settings.FocusMode = Camera.Parameters.FocusModeContinuousPicture;
            _camera.SetParameters(settings);
            int rotation = (info.Orientation - 90 * (int)(WindowManager?.DefaultDisplay?.Rotation ?? SurfaceOrientation.Rotation0) + 360) % 360;
            _camera.SetDisplayOrientation(rotation);
            int w = rotation % 180 == 0 ? size.Width : size.Height, h = rotation % 180 == 0 ? size.Height : size.Width;
            var scale = Math.Min((double)_holder.Width / w, (double)_holder.Height / h);
            var width = Math.Max(1, (int)(w * scale)); var height = Math.Max(1, (int)(h * scale));
            _preview.LayoutParameters = new Frame.LayoutParams(width, height, GravityFlags.Center);
            _marks.LayoutParameters = new Frame.LayoutParams(width, height, GravityFlags.Center);
            _camera.SetPreviewTexture(_preview.SurfaceTexture);
            _camera.StartPreview();
            _useFrame = false;
            _session = new CancellationTokenSource();
            _ = ReadFrames(_session.Token, w, h);
        }
        catch { Stop(); _hint.Text = L.T("Camera unavailable. Choose a receipt photo instead."); }
    }

    private void Stop()
    {
        _session?.Cancel(); _session?.Dispose(); _session = null;
        if (_camera is null) return;
        try { _camera.StopPreview(); } finally { _camera.Release(); _camera.Dispose(); _camera = null; }
    }

    private async Task ReadFrames(CancellationToken token, int width, int height)
    {
        var stability = new ReceiptScanStability();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var recognizer = TextRecognition.GetClient(Xamarin.Google.MLKit.Vision.Text.Latin.TextRecognizerOptions.DefaultOptions);
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(320, token);
                    using var frame = _preview.GetBitmap(width, height);
                    if (frame is null) continue;
                    var lines = await DeviceReceiptOcr.ReadFrameAsync(frame, recognizer);
                    if (token.IsCancellationRequested) return;
                    var text = string.Join("\n", lines.Select(l => l.Text));
                    var draft = ReceiptOcrParserService.Instance.BuildSuggestion(text, "");
                    var sources = draft.Items.SelectMany(i => i.SourceRows).ToHashSet();
                    _marks.Update(lines.Where((_, index) => sources.Contains(index)).ToArray(), width, height);
                    var stable = stability.Observe(draft);
                    _hint.Text = stable > 0 ? L.T("Hold steady") : L.T("Fit the products and total in the frame");
                    if (elapsed.Elapsed.TotalSeconds >= 6) _review.Visibility = ViewStates.Visible;
                    if (stable < 3 && !_useFrame) continue;
                    var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"receipt-{Guid.NewGuid():N}.jpg");
                    try {
                        using (var output = File.Create(path))
                            if (!frame.Compress(Bitmap.CompressFormat.Jpeg!, 92, output)) throw new IOException();
                        if (_result?.TrySetResult(new(path, text)) != true) File.Delete(path);
                    } catch { File.Delete(path); throw; }
                    Finish(); return;
                }
            }
            finally { recognizer.Close(); }
        }
        catch (System.OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { if (!token.IsCancellationRequested) { _hint.Text = L.T("Could not read the receipt."); _review.Visibility = ViewStates.Gone; } }
    }

    private sealed class Marks(Context context) : Android.Views.View(context)
    {
        private readonly Paint _paint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(66, 239, 168), StrokeWidth = 3 };
        private ReceiptTextBox[] _lines = [];
        private float _w = 1, _h = 1;
        public void Update(ReceiptTextBox[] lines, int w, int h) { _lines = lines; _w = w; _h = h; Invalidate(); }
        protected override void OnDraw(Canvas canvas)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            foreach (var r in _lines)
                canvas.DrawRoundRect((float)r.Left * Width / _w, (float)r.Top * Height / _h,
                    (float)(r.Left + r.Width) * Width / _w, (float)(r.Top + r.Height) * Height / _h, 4, 4, _paint);
        }
    }
}
