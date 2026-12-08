namespace Goblin_Vault.Views;

internal sealed class GuideBackdrop : ContentView
{
    internal GuideBackdrop()
    {
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
#if WINDOWS
        HandlerChanged += (_, _) => {
            if (Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.Panel panel) return;
            var shape = new Microsoft.UI.Xaml.Shapes.Path {
                IsHitTestVisible = false, Opacity = .48, Data = _cutout,
                Fill = new Microsoft.UI.Xaml.Media.AcrylicBrush {
                    TintColor = Microsoft.UI.Colors.Transparent, TintOpacity = 0, TintLuminosityOpacity = .12,
                    FallbackColor = Microsoft.UI.Colors.Transparent
                }
            };
            panel.Children.Add(shape);
        };
#elif ANDROID
        Unloaded += (_, _) => ClearBlur();
#endif
    }

#if WINDOWS
    private readonly Microsoft.UI.Xaml.Media.GeometryGroup _cutout = new() { FillRule = Microsoft.UI.Xaml.Media.FillRule.EvenOdd };
    private Rect _bounds, _focus;
#elif ANDROID
    private readonly List<Android.Views.View> _blurred = [];
    private View? _focusView;
    private void ClearBlur()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            foreach (var view in _blurred)
                if (view.Handle != IntPtr.Zero) view.SetRenderEffect(null);
        _blurred.Clear();
        _focusView = null;
    }
#endif

    internal void FocusOn(View screen, View? target, Rect box)
    {
#if WINDOWS
        var bounds = new Rect(0, 0, Width, Height);
        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds == _bounds && box == _focus) return;
        _bounds = bounds; _focus = box;
        _cutout.Children.Clear();
        if (target is null) return;
        _cutout.Children.Add(new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new(0, 0, Width, Height) });
        if (box.Width > 0 && box.Height > 0)
            _cutout.Children.Add(new Microsoft.UI.Xaml.Media.RectangleGeometry {
                Rect = new(box.X - 3, box.Y - 3, box.Width + 6, box.Height + 6)
            });
#elif ANDROID
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || _focusView == target) return;
        ClearBlur();
        _focusView = target;
        if (target?.Handler?.PlatformView is not Android.Views.View native || !native.IsHardwareAccelerated) return;
        var radius = 3 * (native.Resources?.DisplayMetrics?.Density ?? 1);
        using var blur = Android.Graphics.RenderEffect.CreateBlurEffect(radius, radius, Android.Graphics.Shader.TileMode.Clamp!);
        // Blur siblings up to the screen root. The control and all its ancestors stay sharp.
        for (Element? branch = target; branch is not null && branch != screen; branch = branch.Parent)
        {
            if (branch.Parent is not IVisualTreeElement parent) break;
            foreach (var sibling in parent.GetVisualChildren().OfType<View>())
                if (sibling != branch && sibling.Handler?.PlatformView is Android.Views.View view)
                {
                    view.SetRenderEffect(blur);
                    _blurred.Add(view);
                }
        }
#endif
    }
}
