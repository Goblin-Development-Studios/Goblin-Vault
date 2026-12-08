using Goblin_Vault.Services;
using Microsoft.Maui.Dispatching;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

// Each stop wraps the destination's own content. Forms still open through the original
// button handler, so trying a step uses the same validation and Save/Cancel flow.
internal sealed class GuideSpotlight : Grid
{
    private readonly View _screen;
    private readonly Grid _stage = new() { IsClippedToBounds = true };
    private readonly GuideShade _shade = new();
    private readonly GuideBackdrop _backdrop = new();
    private readonly GraphicsView _glass;
    private readonly Button _forward;
    private readonly bool _last;
    private bool _tried;
    private bool _positioned;
    private readonly GuideStep _step;
    private readonly Label _instruction;
    private readonly IDispatcherTimer _tracking;
    private View? _target;
    private bool _scrolling;

    internal GuideSpotlight(Page page, View screen, GuideStep step, int index, int count,
        Func<Task> back, Func<Task> next, Func<Task> skip)
    {
        _step = step;
        _screen = screen;
        _last = index == count - 1;
        _stage.Add(screen);
        _stage.Add(_backdrop);
        _glass = new GraphicsView { Drawable = _shade, InputTransparent = true, AutomationId = "guide-spotlight" };
        AutomationProperties.SetIsInAccessibleTree(_glass, false);
        _stage.Add(_glass);
        Add(_stage);

        var heading = Text(L.T(step.Title), 22, bold: true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        _instruction = Text(L.T(step.Prompt), 15);
        var mascot = new Image { Source = "goblin_vault_logo.png", WidthRequest = 38, HeightRequest = 38 };
        AutomationProperties.SetIsInAccessibleTree(mascot, false);
        var progress = Text(L.F($"Step {index + 1} of {count}"), 14, Green, true);
        progress.VerticalOptions = LayoutOptions.Center;
        var leave = Button(L.T("Skip guide"), skip);
        leave.AutomationId = "guide-skip";
        leave.BorderWidth = 0; leave.BackgroundColor = Colors.Transparent; leave.Padding = new Thickness(8, 0);
        var top = new Grid { ColumnSpacing = 9, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        top.Add(mascot); top.Add(progress, 1); top.Add(leave, 2);
        var text = Stack(top, new ProgressBar { Progress = (index + 1.0) / count, ProgressColor = Green, BackgroundColor = Sage }, heading, _instruction);
        text.Spacing = 6;
        var copy = new ScrollView { Content = text };
        var previous = Button(L.T("Back"), back);
        _forward = Button(L.T(_last ? "Finish guide" : "Skip step"), next, true);
        previous.AutomationId = "guide-back"; _forward.AutomationId = "guide-next";
        var actions = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        actions.Add(previous); actions.Add(_forward, 1);
        var panel = new Grid { Padding = new Thickness(16, 6, 16, 12), RowSpacing = 8, BackgroundColor = Canvas,
            RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        panel.Add(copy); panel.Add(actions, 0, 1);
        Add(panel);
        RowDefinitions.Add(new(GridLength.Star)); RowDefinitions.Add(new(220));
        ColumnDefinitions.Add(new(GridLength.Star)); ColumnDefinitions.Add(new(0));
        Grid.SetRow(panel, 1);
        SizeChanged += (_, _) => {
            var beside = Width >= 800 || Width >= 600 && Height < 470;
            var rail = beside ? Math.Min(360, Width * .40) : 0;
            var sheet = beside ? 0 : Math.Max(0, Math.Min(252, Height * .46));
            ColumnDefinitions[1].Width = new(rail);
            RowDefinitions[1].Height = new(sheet);
            Grid.SetColumn(panel, beside ? 1 : 0);
            Grid.SetRow(panel, beside ? 0 : 1);
            bool compactCard = beside && Height > 540;
            panel.VerticalOptions = compactCard ? LayoutOptions.Center : LayoutOptions.Fill;
            panel.MaximumHeightRequest = compactCard ? Height : double.PositiveInfinity;
            panel.RowDefinitions[0].Height = compactCard ? GridLength.Auto : GridLength.Star;
            copy.MaximumHeightRequest = compactCard ? Height * .72 : double.PositiveInfinity;
        };
        _tracking = Dispatcher.CreateTimer();
        _tracking.Interval = TimeSpan.FromMilliseconds(180);
        _tracking.Tick += (_, _) => Track();
        page.Appearing += (_, _) => _tracking.Start();
        page.Disappearing += (_, _) => _tracking.Stop();
        Unloaded += (_, _) => { _tracking.Stop(); Observe(null); };
        Loaded += (_, _) => { _tracking.Start(); Track(); };
    }

    private void Track()
    {
        if (_tried || _scrolling || _stage.Width < 1 || _stage.Height < 1 || !IsLoaded) return;
        var target = _target;
        if (target?.IsLoaded != true)
        {
            var candidates = _screen.GetVisualTreeDescendants().OfType<View>();
            target = candidates.FirstOrDefault(v => Matches(v.AutomationId, _step.Target) || v.StyleId == _step.Target);
            if (target is null && _step.Fallback is not null)
                target = candidates.FirstOrDefault(v => v.AutomationId == _step.Fallback);
        }
        bool fallback = _step.Fallback is not null && target?.AutomationId == _step.Fallback;
        _instruction.Text = L.T(fallback && _step.FallbackPrompt is not null ? _step.FallbackPrompt : _step.Prompt);
        Observe(target);
        if (target is null || !target.IsLoaded || target.Width <= 0 || target.Height <= 0)
        {
            Paint(Rect.Zero);
            return;
        }
        var box = BoundsInStage(target);
        var viewport = new Rect(0, 0, _stage.Width, _stage.Height);
        for (Element? parent = target.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is not ScrollView scroll) continue;
            viewport = viewport.Intersect(BoundsInStage(scroll));
            if (!_positioned && (box.Top < viewport.Top - 1 || box.Bottom > viewport.Bottom + 1))
            {
                _positioned = true;
                Paint(Rect.Zero);
                _ = Center(scroll, target);
                return;
            }
            break;
        }
        _positioned = true;
        Paint(box.Intersect(viewport));
    }

    private void Observe(View? target)
    {
        if (_target == target) return;
        if (_target is Button oldButton) oldButton.Clicked -= Tried;
        if (_target is Picker oldPicker) oldPicker.SelectedIndexChanged -= Tried;
        _target = target;
        if (target is Button button) button.Clicked += Tried;
        if (target is Picker picker) picker.SelectedIndexChanged += Tried;
    }

    private void Tried(object? sender, EventArgs e)
    {
        _tried = true;
        if (!_last) _forward.Text = L.T("Next");
        Paint(Rect.Zero);
    }

    private static bool Matches(string? id, string pattern) => pattern.EndsWith('*')
        ? id?.StartsWith(pattern[..^1], StringComparison.Ordinal) == true : id == pattern;

    private async Task Center(ScrollView scroll, View target)
    {
        _scrolling = true;
        try { await scroll.ScrollToAsync(target, ScrollToPosition.Center, false); }
        finally { _scrolling = false; }
    }

    private Rect BoundsInStage(View view)
    {
#if WINDOWS
        if (view.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement element &&
            _stage.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement stage)
        {
            var p = element.TransformToVisual(stage).TransformPoint(new Windows.Foundation.Point(0, 0));
            return new(p.X, p.Y, element.ActualWidth, element.ActualHeight);
        }
#elif ANDROID
        if (view.Handler?.PlatformView is Android.Views.View element && _stage.Handler?.PlatformView is Android.Views.View stage)
        {
            int[] origin = new int[2], point = new int[2];
            stage.GetLocationOnScreen(origin); element.GetLocationOnScreen(point);
            double scale = stage.Resources!.DisplayMetrics!.Density;
            return new((point[0] - origin[0]) / scale, (point[1] - origin[1]) / scale, element.Width / scale, element.Height / scale);
        }
#elif IOS || MACCATALYST
        if (view.Handler?.PlatformView is UIKit.UIView element && _stage.Handler?.PlatformView is UIKit.UIView stage)
        {
            var box = element.ConvertRectToView(element.Bounds, stage);
            return new(box.X, box.Y, box.Width, box.Height);
        }
#endif
        return Rect.Zero;
    }

    private void Paint(Rect box)
    {
        bool visible = box.Width > 0 && box.Height > 0;
        _backdrop.FocusOn(_screen, visible ? _target : null, box);
        var canTap = visible && _target is { IsEnabled: true } && (_target is Button || _target is Picker);
        if (_shade.Target == box && _shade.Point == canTap) return;
        _shade.Target = box; _shade.Point = canTap;
        _glass.Invalidate();
    }
}

internal sealed class GuideShade : IDrawable
{
    internal Rect Target;
    internal bool Point;
    private static readonly Color Dim = Color.FromArgb("#B5172B25");

    public void Draw(ICanvas canvas, RectF area)
    {
        var veil = new PathF();
        veil.AppendRectangle(area);
        if (Target.Width <= 0 || Target.Height <= 0)
        {
            return;
        }
        var focus = new RectF((float)Target.X - 3, (float)Target.Y - 3, (float)Target.Width + 6, (float)Target.Height + 6);
        veil.AppendRoundedRectangle(focus, 11);
        canvas.FillColor = Dim;
        canvas.FillPath(veil, WindingMode.EvenOdd);
        canvas.StrokeColor = Brass; canvas.StrokeSize = 3;
        canvas.DrawRoundedRectangle(focus, 11);
        if (!Point) return;

        // Place the fingertip just inside the control, leaving its label visible.
        float x = Math.Clamp(focus.Right - 16, 6, Math.Max(6, area.Right - 35));
        bool above = focus.Bottom + 40 > area.Bottom && focus.Top > 40;
        canvas.SaveState();
        canvas.Translate(x, above ? focus.Top + 3 : focus.Bottom - 3);
        if (above) canvas.Scale(1, -1);
        canvas.StrokeColor = Brass; canvas.StrokeSize = 2;
        canvas.DrawCircle(0, 0, 6);
        var hand = new PathF();
        hand.MoveTo(0, 4); hand.QuadTo(-2, 0, 1, -1); hand.QuadTo(3, -2, 5, 1);
        hand.LineTo(11, 11); hand.QuadTo(13, 8, 16, 11); hand.QuadTo(19, 9, 22, 13);
        hand.QuadTo(26, 12, 29, 17); hand.QuadTo(33, 24, 29, 30); hand.LineTo(24, 35);
        hand.LineTo(13, 35); hand.QuadTo(8, 32, 4, 27); hand.LineTo(-3, 19);
        hand.QuadTo(-6, 14, -2, 13); hand.QuadTo(0, 12, 6, 18); hand.Close();
        canvas.FillColor = Colors.White; canvas.FillPath(hand);
        canvas.StrokeColor = Pine; canvas.StrokeSize = 2; canvas.DrawPath(hand);
        canvas.RestoreState();
    }
}
