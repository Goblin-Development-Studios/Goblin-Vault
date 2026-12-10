using Microsoft.Maui.Controls.Shapes;

namespace Goblin_Vault.Views;

internal sealed class InputSurface : Border
{
    internal static readonly Color FillColor = Color.FromArgb("#FFFFFF");
    internal static readonly Color Outline = Color.FromArgb("#879F92");

    internal static View Wrap(View input)
    {
        if (input is not (Entry or Editor or Picker or DatePicker or TimePicker or SearchBar)) return input;
        if (input.Parent is InputSurface surface)
        {
            if (surface.Parent is Layout container) container.Remove(surface);
            return surface;
        }
        return new InputSurface(input);
    }

    private InputSurface(View input)
    {
        BackgroundColor = FillColor;
        Stroke = Outline;
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = 10 };
        Padding = new Thickness(8, 0);
        MinimumHeightRequest = 50;
        input.BackgroundColor = Colors.Transparent;
        Content = input;
        SetBinding(IsVisibleProperty, new Binding(nameof(IsVisible), source: input));
        input.Focused += (_, _) => { Stroke = FinanceUi.Green; BackgroundColor = Color.FromArgb("#F2FBF6"); StrokeThickness = 2; };
        input.Unfocused += (_, _) => { Stroke = Outline; BackgroundColor = FillColor; StrokeThickness = 1; };
        input.HandlerChanged += (_, _) => {
#if WINDOWS
            if (input.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Control control)
            {
                control.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
                control.Resources["TextControlBorderThemeThicknessFocused"] = new Microsoft.UI.Xaml.Thickness(0);
            }
#elif ANDROID
            if (input.Handler?.PlatformView is Android.Widget.EditText native)
                native.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#endif
        };
    }
}
