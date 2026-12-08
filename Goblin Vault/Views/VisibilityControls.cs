using System.Globalization;
using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

internal static class VisibilityControls
{
    internal static Button Eye(string id) => new() {
        AutomationId = id, WidthRequest = 48, HeightRequest = 48, MinimumWidthRequest = 48, MinimumHeightRequest = 48,
        Padding = 12, CornerRadius = 10, BackgroundColor = Colors.Transparent
    };

    internal static Grid Beside(View content, Button eye)
    {
        var grid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 4 };
        grid.Add(content); grid.Add(eye, 1);
        return grid;
    }

    internal static Grid Password(Entry entry, string id)
    {
        var eye = Eye(id);
        var row = Beside(InputSurface.Wrap(entry), eye);
        void SetMasked(bool masked)
        {
            entry.IsPassword = masked;
            eye.ImageSource = AppIcons.Source(masked ? AppIcons.Eye : AppIcons.EyeOff);
            var action = L.T(masked ? "Show password" : "Hide password");
            SemanticProperties.SetDescription(eye, action);
            ToolTipProperties.SetText(eye, action);
        }
        SetMasked(true);
        eye.Clicked += (_, _) => SetMasked(!entry.IsPassword);
        // A password that was deliberately revealed should be masked again on return.
        Window? observed = null;
        void Conceal(object? sender, EventArgs e) => SetMasked(true);
        row.Loaded += (_, _) => { observed = row.Window; if (observed is not null) observed.Deactivated += Conceal; };
        row.Unloaded += (_, _) => {
            if (observed is not null) observed.Deactivated -= Conceal;
            observed = null;
            SetMasked(true);
        };
        return row;
    }
}

// A display preference for this device. Bind only income and the Home balance;
// expense prices, stored numbers, calculations and Firebase payloads keep their original values.
internal sealed class IncomeVisibility : BindableObject
{
    internal const string Mask = "••••";
    private const string Key = "privacy.hideIncomeAndHomeBalance";
    internal static IncomeVisibility Current { get; } = new();
    public bool Hidden { get; private set; } = Preferences.Get(Key, false);

    private void Toggle()
    {
        Preferences.Set(Key, !Hidden);
        Hidden = !Hidden;
        OnPropertyChanged(nameof(Hidden));
    }

    private sealed class Choice(object visible, object hidden) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is true ? hidden : visible;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    internal static BindingBase Choose(object visible, object hidden) =>
        BindingBase.Create(static (IncomeVisibility state) => state.Hidden, BindingMode.OneWay,
            converter: new Choice(visible, hidden), source: Current);

    internal static Label Protect(Label label, string hidden = Mask)
    {
        label.SetBinding(Label.TextProperty, Choose(label.Text, hidden));
        return label;
    }

    internal static Grid WithEye(View content, string id, Color? color = null)
    {
        var eye = VisibilityControls.Eye(id);
        eye.SetBinding(Button.ImageSourceProperty, Choose(AppIcons.Source(AppIcons.EyeOff, color), AppIcons.Source(AppIcons.Eye, color)));
        var hide = L.T("Hide income and Home balance");
        var show = L.T("Show income and Home balance");
        eye.SetBinding(SemanticProperties.DescriptionProperty, Choose(hide, show));
        eye.SetBinding(ToolTipProperties.TextProperty, Choose(hide, show));
        eye.Clicked += (_, _) => Current.Toggle();
        return VisibilityControls.Beside(content, eye);
    }

    internal static Grid IncomeInput(Entry entry, string id)
    {
        entry.SetBinding(Entry.IsPasswordProperty,
            BindingBase.Create(static (IncomeVisibility state) => state.Hidden, BindingMode.OneWay, source: Current));
        return WithEye(entry, id);
    }
}
