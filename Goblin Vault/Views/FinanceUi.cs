using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

internal static class FinanceUi
{
    internal const double BodyWidth = 1080;
    internal static double Gutter(double width) => width < 380 ? 12 : width < 640 ? 16 : 28;
    internal static double Inset(double width, double limit = BodyWidth) => Math.Max(0, (width - limit) / 2) + Gutter(width);
    public static readonly Color Ink = Color.FromArgb("#1A3028");
    public static readonly Color Muted = Color.FromArgb("#56695F");
    public static readonly Color Green = Color.FromArgb("#206347");
    public static readonly Color Pine = Color.FromArgb("#183A2E");
    public static readonly Color Brass = Color.FromArgb("#E6C787");
    public static readonly Color Canvas = Color.FromArgb("#F3F6F4");
    public static readonly Color Line = Color.FromArgb("#CFDCD4");
    public static readonly Color Sage = Color.FromArgb("#E3F2E9");
    public static Label Text(string text, double size = 14, Color? color = null, bool bold = false) => new() {
        Text = text, FontSize = size, TextColor = color ?? Ink, FontFamily = bold ? "OpenSansSemibold" : "OpenSansRegular",
        LineBreakMode = LineBreakMode.WordWrap
    };
    public static VerticalStackLayout Stack(params View[] children)
    {
        var stack = new VerticalStackLayout { Spacing = 10 };
        foreach (var child in children) stack.Add(child);
        return stack;
    }
    public static Border Card(params View[] children) => new() {
        Content = Stack(children), Padding = DeviceInfo.Idiom == DeviceIdiom.Phone ? 14 : 20, Stroke = Line, StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 16 }, BackgroundColor = Colors.White
    };
    public static Border BalanceCard(params View[] children)
    {
        var card = Card(children);
        card.Stroke = Pine;
        card.Padding = DeviceInfo.Idiom == DeviceIdiom.Phone ? new Thickness(16, 12) : new Thickness(22, 15);
        card.Background = new LinearGradientBrush {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
            GradientStops = { new GradientStop(Pine, 0), new GradientStop(Color.FromArgb("#235843"), 1) }
        };
        return card;
    }

    public static FlexLayout Actions(params View[] children)
    {
        var phone = DeviceInfo.Idiom == DeviceIdiom.Phone;
        var flex = new FlexLayout { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row, AlignItems = FlexAlignItems.Center };
        foreach (var child in children) { child.Margin = new Thickness(0, 0, phone ? 4 : 8, 8); FlexLayout.SetShrink(child, 1); flex.Add(child); }
        return flex;
    }
    public static Button Button(string text, Func<Task>? action = null, bool primary = false)
    {
        var button = new Button { Text = L.T(text), FontSize = 14, FontFamily = "OpenSansSemibold", CornerRadius = 10, MinimumHeightRequest = 48,
            LineBreakMode = LineBreakMode.WordWrap, MinimumWidthRequest = 0,
            Padding = new Thickness(DeviceInfo.Idiom == DeviceIdiom.Phone ? 12 : 18, 10), BackgroundColor = primary ? Green : Colors.White,
            BorderWidth = primary ? 0 : 1, BorderColor = Color.FromArgb("#A7BCAE"),
            TextColor = primary ? Colors.White : Green };
        if (AppIcons.ForAction(text) is { } icon)
        {
            button.ImageSource = AppIcons.Source(icon, button.TextColor);
            button.ContentLayout = new Microsoft.Maui.Controls.Button.ButtonContentLayout(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 8);
            if (icon == AppIcons.Add) button.Text = button.Text.TrimStart('+', ' ');
        }
        if (action is null) return button;
        button.Clicked += async (_, _) => {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { if (Shell.Current is not null) await Shell.Current.DisplayAlertAsync(L.T("Could not complete this"), ex.Message, L.T("OK")); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }
    public static Entry Entry(string placeholder, string? value = null, bool money = false) => new() {
        Placeholder = money ? L.Input(0) : placeholder, Text = value, TextColor = Ink, PlaceholderColor = Muted,
        BackgroundColor = Colors.White, MinimumHeightRequest = 48, Keyboard = money ? Keyboard.Numeric : Keyboard.Default
    };
    // Size against the available space, including when a desktop window is resized.
    public static Grid Columns(double minimumColumnWidth, params View[] children)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 12 };
        int previous = 0;
        void Arrange()
        {
            var columns = Math.Clamp((int)((Math.Max(0, grid.Width) + grid.ColumnSpacing) / (minimumColumnWidth + grid.ColumnSpacing)), 1, children.Length);
            if (columns == previous) return;
            previous = columns;
            grid.ColumnDefinitions.Clear(); grid.RowDefinitions.Clear();
            for (var n = 0; n < columns; n++) grid.ColumnDefinitions.Add(new(GridLength.Star));
            for (var n = 0; n < children.Length; n++)
            {
                if (n % columns == 0) grid.RowDefinitions.Add(new(GridLength.Auto));
                Grid.SetRow(children[n], n / columns); Grid.SetColumn(children[n], n % columns);
            }
        }
        foreach (var child in children) grid.Children.Add(child);
        Arrange();
        grid.SizeChanged += (_, _) => Arrange();
        return grid;
    }

    // Keep a heading or summary next to its controls when both fit. Reposition the
    // existing views on resize so text, focus and bindings survive a layout change.
    public static Grid WithActions(View summary, View actions, double breakpoint = 560, double actionWidth = 0)
    {
        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 10,
            ColumnDefinitions = { new(GridLength.Star) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) } };
        summary.VerticalOptions = actions.VerticalOptions = LayoutOptions.Center;
        grid.Add(summary);
        grid.Add(actions, 0, 1);
        grid.SizeChanged += (_, _) => {
            var wide = grid.Width >= breakpoint;
            if (wide == (grid.ColumnDefinitions.Count == 2)) return;
            if (wide)
            {
                grid.ColumnDefinitions.Add(new(actionWidth > 0 ? new GridLength(actionWidth) : GridLength.Auto));
                Grid.SetRow(actions, 0); Grid.SetColumn(actions, 1);
                grid.RowDefinitions.RemoveAt(1);
            }
            else
            {
                grid.RowDefinitions.Add(new(GridLength.Auto));
                Grid.SetColumn(actions, 0); Grid.SetRow(actions, 1);
                grid.ColumnDefinitions.RemoveAt(1);
            }
        };
        return grid;
    }

    public static Grid ActionGrid(params View[] actions)
    {
        foreach (var button in actions.OfType<Button>()) button.Padding = new Thickness(10, 9);
        var grid = Columns(136, actions);
        grid.ColumnSpacing = grid.RowSpacing = 8;
        // When two actions fit, give a remaining third one the whole next line.
        if (actions.Length == 3)
            grid.SizeChanged += (_, _) => Grid.SetColumnSpan(actions[2], grid.ColumnDefinitions.Count == 2 ? 2 : 1);
        return grid;
    }

    public static void OnDarkCard(Button button)
    {
        button.BorderWidth = 1;
        button.BackgroundColor = Color.FromArgb("#284F40");
        button.TextColor = Colors.White;
        button.BorderColor = Color.FromArgb("#78998B");
    }

    public static Grid CheckOption(CheckBox check, string caption)
    {
        check.Color = Green;
        SemanticProperties.SetDescription(check, caption);
        var label = Text(caption);
        label.VerticalOptions = LayoutOptions.Center;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => check.IsChecked = !check.IsChecked;
        label.GestureRecognizers.Add(tap);
        var option = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, MinimumHeightRequest = 44 };
        option.Add(check);
        option.Add(label, 1);
        return option;
    }

    public static Grid PeriodNavigation(string caption, Func<Task>? previous, Func<Task>? next, bool yearly = false, View? captionControl = null, string? help = null)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 8, VerticalOptions = LayoutOptions.End, MinimumHeightRequest = 48 };
        if (captionControl is null)
        {
            var label = Text(caption, 18, bold: true);
            label.HorizontalTextAlignment = TextAlignment.Center; label.VerticalOptions = LayoutOptions.Center;
            var center = help == null ? (View)label : Info(label, help);
            center.HorizontalOptions = LayoutOptions.Center;
            row.Add(center, 1);
        }
        else
        {
            if (captionControl is Button button) button.Text = caption;
            row.Add(captionControl, 1);
        }
        Button Arrow(string glyph, string description, Func<Task>? action)
        {
            var button = Button("", action ?? (() => Task.CompletedTask));
            button.ImageSource = AppIcons.Source(glyph, Green); button.IsEnabled = action is not null;
            button.WidthRequest = 48; button.Padding = 10;
            SemanticProperties.SetDescription(button, L.T(description)); ToolTipProperties.SetText(button, L.T(description));
            return button;
        }
        row.Add(Arrow(AppIcons.Previous, yearly ? "Previous year" : "Previous month", previous));
        row.Add(Arrow(AppIcons.Next, yearly ? "Next year" : "Next month", next), 2);
        return row;
    }

    public static View Info(Label label, string explanation, string? id = null)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
            HorizontalOptions = LayoutOptions.Start, ColumnSpacing = 2 };
        label.VerticalOptions = LayoutOptions.Center;
        row.Add(label);
        row.Add(InfoSheet.Trigger(label.Text, explanation, label.TextColor, id), 1);
        return row;
    }

    public static View Field(string label, View input, string? help = null)
    {
        var caption = Text(label, 14, Ink, true);
        if (input is Picker picker && picker.Title == label && picker.SelectedIndex >= 0)
        {
            picker.Title = null;
            SemanticProperties.SetDescription(picker, label);
        }
        return new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.End, Children = { help is null ? caption : Info(caption, help), InputSurface.Wrap(input) } };
    }
    public static string Amount(decimal value) => L.Input(value);
    public static decimal ReadMoney(Entry entry, string label, bool allowZero = true)
    {
        if (!L.TryMoney(entry.Text, out var amount) || amount < 0 || (!allowZero && amount == 0))
            throw new ArgumentException(allowZero ? L.T("Enter a non-negative amount with at most two decimal places.") : L.T("Enter a positive amount with at most two decimal places."));
        return amount;
    }
    public static ScrollView Scroll(VerticalStackLayout body)
    {
        var scroll = new ScrollView { Orientation = ScrollOrientation.Vertical, Content = body };
        if (body.MaximumWidthRequest > 0 && body.MaximumWidthRequest < double.PositiveInfinity)
        {
            var limit = body.MaximumWidthRequest;
            body.MaximumWidthRequest = double.PositiveInfinity;
            scroll.SizeChanged += (_, _) => {
                if (scroll.Width <= 0) return;
                var horizontal = Inset(scroll.Width, limit);
                body.Padding = new Thickness(horizontal, scroll.Width < 640 ? 12 : 20, horizontal, 32);
            };
        }
        return scroll;
    }
    public static VerticalStackLayout Body() => new() {
        Padding = DeviceInfo.Idiom == DeviceIdiom.Phone ? new Thickness(14, 14, 14, 28) : new Thickness(20, 20, 20, 36), Spacing = DeviceInfo.Idiom == DeviceIdiom.Phone ? 12 : 16, MaximumWidthRequest = BodyWidth,
        HorizontalOptions = LayoutOptions.Fill
    };
    public static void Prepare(ContentPage page, string title) { page.SafeAreaEdges = SafeAreaEdges.All; page.Title = L.T(title); page.BackgroundColor = Canvas; }
    public static void RefreshWithAccount(ContentPage page, Action render)
    {
        EventHandler changed = (_, _) => render();
        AccountSync? observed = null;
        page.Appearing += (_, _) => {
            observed = AccountSync.Current;
            if (observed is not null) observed.DataChanged += changed;
        };
        page.Disappearing += (_, _) => { if (observed is not null) observed.DataChanged -= changed; observed = null; };
    }
    public static void AddArchive(VerticalStackLayout body, int count, Action<VerticalStackLayout> populate)
    {
        if (count == 0) return;
        var entries = Stack();
        entries.IsVisible = false;
        string Caption() => entries.IsVisible ? L.T("Close archive") : L.F($"Archive ({count})");
        var toggle = new Button { AutomationId = "archive-toggle", Text = Caption(), TextColor = Green,
            BackgroundColor = Colors.Transparent, MinimumHeightRequest = 48, HorizontalOptions = LayoutOptions.Start,
            ImageSource = AppIcons.Source(AppIcons.History, Green), Padding = new Thickness(12, 6) };
        toggle.Clicked += (_, _) => {
            if (!entries.IsVisible && entries.Count == 0) populate(entries);
            entries.IsVisible = !entries.IsVisible; toggle.Text = Caption();
        };
        body.Add(toggle); body.Add(entries);
    }

    public static void AddInfoHeading(VerticalStackLayout body, string title, string explanation) =>
        body.Add(Info(Text(title, 24, bold: true), explanation));

    public static void AddHeading(VerticalStackLayout body, string title, string subtitle)
    { body.Add(Text(title, 24, bold: true)); body.Add(Text(subtitle, 14, Muted)); }
}

internal sealed class FinanceFormPage : VaultPage
{
    public VerticalStackLayout Form { get; } = FinanceUi.Body();
    public FinanceFormPage(string title)
    {
        FinanceUi.Prepare(this, title);
        Form.MaximumWidthRequest = 800;
        SetSurface(FinanceUi.Scroll(Form));
    }
    public Button Finish(Func<Task> save, string label = "Save")
    {
        var submit = FinanceUi.Button(label, save, true);
        Form.Add(FinanceUi.Actions(submit, FinanceUi.Button(L.T("Cancel"), () => Navigation.PopModalAsync())));
        return submit;
    }
}
