using RoundRectangle = Microsoft.Maui.Controls.Shapes.RoundRectangle;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

// The list expands inside the input outline, so it stays with the right row
// in a scrolling, multi-product editor, including above the phone keyboard.
internal sealed class SuggestionField : Border
{
    private readonly Entry input;
    private readonly Func<string, IEnumerable<string>> find;
    private readonly Action<string>? onSelected;
    private readonly int limit;
    private readonly VerticalStackLayout results = new() { Spacing = 0, IsVisible = false };
    private readonly List<Button> options = [];
    private string[] shown = [];
    private bool choosing;
    private bool pressing;

    internal SuggestionField(Entry input, Func<string, IEnumerable<string>> find, Action<string>? onSelected = null, int limit = 4)
    {
        this.input = input;
        this.find = find;
        this.onSelected = onSelected;
        this.limit = limit;
        BackgroundColor = InputSurface.FillColor;
        Stroke = InputSurface.Outline;
        StrokeThickness = 1.5;
        StrokeShape = new RoundRectangle { CornerRadius = 10 };
        input.BackgroundColor = Colors.Transparent;
        input.Margin = new Thickness(8, 0);
        Content = new VerticalStackLayout { Spacing = 0, Children = { input, results } };
        input.HandlerChanged += (_, _) => {
#if WINDOWS
            if (input.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
            {
                var noBorder = new Microsoft.UI.Xaml.Thickness(0);
                box.BorderThickness = noBorder;
                box.Resources["TextControlBorderThemeThicknessFocused"] = noBorder;
                box.Resources["TextControlBorderBrushFocused"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
                box.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(0);
                box.PreviewKeyDown += OnInputKey;
            }
#elif ANDROID
            if (input.Handler?.PlatformView is Android.Widget.EditText native)
                native.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#endif
        };
#if WINDOWS
        input.HandlerChanging += (_, e) => {
            if (e.OldHandler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box) box.PreviewKeyDown -= OnInputKey;
        };
#endif
        input.Focused += (_, _) => { Stroke = Green; StrokeThickness = 2; BackgroundColor = Colors.White; Refresh(); };
        input.TextChanged += (_, _) => Refresh();
        input.Completed += (_, _) => Close();
        input.Unfocused += (_, _) => CheckFocus();
    }

    internal void Refresh()
    {
        if (choosing || !input.IsFocused) return;
        var query = input.Text?.Trim() ?? "";
        var matches = query.Length == 0 ? [] : find(query).Where(n => !string.Equals(n, query, StringComparison.Ordinal)).Take(limit).ToArray();
        if (!shown.SequenceEqual(matches))
        {
            results.Clear();
            options.Clear();
            shown = matches;
            foreach (var match in matches) AddOption(match);
        }
        results.IsVisible = matches.Length > 0;
    }

    private void AddOption(string name)
    {
        results.Add(new BoxView { Color = Line, HeightRequest = 1, InputTransparent = true });
        // One native button owns the icon, label, padding and trailing space.
        var target = new Button {
            Text = name, ImageSource = onSelected is null ? AppIcons.Source(AppIcons.History, Muted, 16) : null,
            ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 10),
            Padding = new Thickness(14, 8), Margin = 0, CornerRadius = 0, BorderWidth = 0,
            HorizontalOptions = LayoutOptions.Fill, LineBreakMode = LineBreakMode.WordWrap, TextColor = Ink, FontSize = 14,
            BackgroundColor = Colors.White, MinimumHeightRequest = 48, MinimumWidthRequest = 0,
            AutomationId = input.AutomationId + "-match-" + options.Count
        };
        SemanticProperties.SetDescription(target, name);
        target.Pressed += (_, _) => pressing = true;
        target.Released += (_, _) => { pressing = false; CheckFocus(); };
        target.Unfocused += (_, _) => CheckFocus();
        target.Clicked += (_, _) => {
            choosing = true;
            try
            {
                Close();
                if (onSelected != null) onSelected(name);
                else
                {
                    input.Focus();
                    input.Text = name;
                    input.CursorPosition = name.Length;
                }
            }
            finally { choosing = false; }
        };
#if WINDOWS
        target.HandlerChanged += (_, _) => {
            if (target.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Button button)
            {
                button.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
                button.PreviewKeyDown += OnOptionKey;
            }
        };
        target.HandlerChanging += (_, e) => {
            if (e.OldHandler?.PlatformView is Microsoft.UI.Xaml.Controls.Button button)
                button.PreviewKeyDown -= OnOptionKey;
        };
#elif ANDROID
        target.HandlerChanged += (_, _) => {
            if (target.Handler?.PlatformView is Android.Widget.Button button)
                button.Gravity = Android.Views.GravityFlags.Start | Android.Views.GravityFlags.CenterVertical;
        };
#endif
        options.Add(target);
        results.Add(target);
    }

    // MAUI can dispatch inline during LostFocus, before WinUI has moved
    // focus to the option. Check the settled focus on the next UI tick.
    private void CheckFocus() => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1), () => {
        if (pressing || input.IsFocused || options.Any(option => option.IsFocused)) return;
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement { XamlRoot: { } root } surface)
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as Microsoft.UI.Xaml.DependencyObject;
            while (focused is not null)
            {
                if (ReferenceEquals(focused, surface)) return;
                focused = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focused);
            }
        }
#endif
        Stroke = InputSurface.Outline; StrokeThickness = 1.5; BackgroundColor = InputSurface.FillColor;
        Close();
    });

    private void Close() => results.IsVisible = false;

#if WINDOWS
    private void OnInputKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Down)
        {
            Refresh();
            if (results.IsVisible && options.Count > 0) e.Handled = options[0].Focus();
        }
        else if (e.Key == Windows.System.VirtualKey.Escape && results.IsVisible) { Close(); e.Handled = true; }
    }

    private void OnOptionKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var i = options.FindIndex(option => ReferenceEquals(option.Handler?.PlatformView, sender));
        if (i < 0) return;
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Up:
                e.Handled = i > 0 ? options[i - 1].Focus() : input.Focus(); break;
            case Windows.System.VirtualKey.Down:
                options[Math.Min(i + 1, options.Count - 1)].Focus(); e.Handled = true; break;
            case Windows.System.VirtualKey.Escape:
                input.Focus(); Close(); e.Handled = true; break;
        }
    }
#endif
}
