using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class SectionNavigation
{
    internal sealed record Section(string Label, string Icon, params (string Route, string Label)[] Pages);
    internal static readonly Section[] Sections = [
        new("Home", AppIcons.Home, ("home", "Home")),
        new("Activity", AppIcons.Expenses, ("activity", "All"), ("expenses", "Expenses"), ("received", "Received"), ("owed", "Owed to me")),
        new("Analytics", AppIcons.Year, ("analytics", "Spending"), ("month", "Month"), ("year", "Year")),
        new("Plans", AppIcons.Payments, ("payments", "Bills"), ("fixed", "Fixed costs"), ("subscriptions", "Subscriptions"), ("recurring", "Repeats"), ("savings", "Goals")),
        new("Capital", AppIcons.Bank, ("capital", "Accounts"), ("assets", "Assets"), ("transfers", "Transfers"))
    ];

    internal static string? Title(string route) => Sections.FirstOrDefault(s => s.Pages.Any(p => p.Route == route))?.Label;

    internal static View? Subpages(string? route, bool phone)
    {
        var pages = Sections.FirstOrDefault(s => s.Pages.Any(p => p.Route == route))?.Pages;
        if (pages == null || pages.Length < 2) return null;
        var bar = new Grid { BackgroundColor = Colors.White, ColumnSpacing = 2, Padding = new Thickness(phone ? 4 : 16, 0) };
        var current = Array.FindIndex(pages, p => p.Route == route);
        Button? active = null;
        for (int i = 0; i < pages.Length; i++)
        {
            var (target, name) = pages[i];
            var selected = current == i;
            var button = new Button {
                Text = L.T(name), AutomationId = $"sub-{target}", MinimumWidthRequest = 48, MinimumHeightRequest = 48,
                FontSize = 14, FontFamily = selected ? "OpenSansSemibold" : "OpenSansRegular",
                TextColor = selected ? Green : Muted, LineBreakMode = LineBreakMode.NoWrap,
                Padding = new Thickness(phone ? 12 : 15, 5), BackgroundColor = Colors.Transparent, CornerRadius = 0
            };
            SemanticProperties.SetDescription(button, L.T(name));
            button.Clicked += async (_, _) => { if (!selected && Shell.Current is AppShell shell) await shell.OpenSectionAsync(target); };
            if (selected) active = button;
            bar.ColumnDefinitions.Add(new(GridLength.Auto));
            bar.Add(button, i);
            if (selected) bar.Add(new BoxView { Color = Green, VerticalOptions = LayoutOptions.End, HeightRequest = 3, InputTransparent = true }, i);
        }
        // The sub-tabs own their horizontal scroll area. A drag here never
        // changes the selected page or intercepts touches in the worksheet.
        var strip = new ScrollView {
            AutomationId = "section-tabs", Content = bar, BackgroundColor = Colors.White,
            Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never
        };
        void RevealSelection()
        {
            if (active is not { Width: > 0 } || strip.Width <= 0 || bar.Width <= 0) return;
            if (active.X < strip.ScrollX || active.X + active.Width > strip.ScrollX + strip.Width)
                _ = strip.ScrollToAsync(active, ScrollToPosition.Center, false);
        }
        strip.SizeChanged += (_, _) => {
            if (!phone)
            {
                var inset = Inset(strip.Width);
                bar.Padding = new Thickness(inset, 0, 16, 0);
            }
            RevealSelection();
        };
        bar.SizeChanged += (_, _) => RevealSelection();
        strip.Loaded += (_, _) => strip.Dispatcher.Dispatch(RevealSelection);
        return strip;
    }
}
