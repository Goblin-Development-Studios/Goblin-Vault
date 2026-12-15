using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class SettingsDirectoryPage : FinancePage
{
    internal const string Route = "settings-directory";

    private sealed record Destination(string Label, string Icon, string Route, Func<Page>? CreatePage)
    {
        public async Task Open(Page owner)
        {
            if (CreatePage == null) await GettingStartedPage.Open(owner);
            else if (owner.Parent is NavigationPage navigation) await navigation.PushAsync(CreatePage());
            else if (Shell.Current is AppShell shell) await shell.OpenSettingsAsync(Route);
        }
    }

    private static readonly (string? Title, Destination[] Links)[] Groups = [
        (null, [new("Expense categories", AppIcons.Categories, "categories", () => new CategoriesPage())]),
        ("Monthly planning", [
            new("Income", AppIcons.Income, "income-settings", () => new IncomeSettingsPage()),
            new("Fixed costs", AppIcons.Expenses, "fixed-cost-settings", () => new FixedCostSettingsPage()),
            new("Spending period", AppIcons.Month, "spending-period", () => new SpendingPeriodPage()),
            new("Optional plans", AppIcons.Plans, "optional-plans", () => new OptionalPlansPage())]),
        ("Account & preferences", [
            new("Account", AppIcons.Account, "account", () => new AccountPage()),
            new("Notifications", AppIcons.Bell, "notifications", () => new NotificationSettingsPage()),
            new("Language & region", AppIcons.Region, "regional-settings", () => new RegionalSettingsPage())]),
        (null, [new("Getting started", AppIcons.Help, "guide", null)])
    ];

#if WINDOWS
    internal static void Open(Page owner, Button anchor)
    {
        if (anchor.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        foreach (var (_, links) in Groups)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutSeparator());
            foreach (var link in links)
            {
                var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = L.T(link.Label) };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, "settings-" + link.Route);
                item.Click += async (_, _) => {
                    try { await link.Open(owner); }
                    catch (Exception ex) { await owner.DisplayAlertAsync(L.T("Could not complete this"), ex.Message, L.T("OK")); }
                };
                menu.Items.Add(item);
            }
        }
        menu.ShowAt(native, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight
        });
    }
#else
    internal static async Task Open(Page owner)
    {
        var stack = owner.Navigation.NavigationStack;
        var returnToDirectory = stack.Count >= 2 && stack[^2] is SettingsDirectoryPage;
        if (owner.Parent is NavigationPage navigation)
        {
            if (returnToDirectory) await navigation.PopAsync();
            else await navigation.PushAsync(new SettingsDirectoryPage());
        }
        else if (Shell.Current is AppShell shell)
            await shell.OpenSettingsAsync(returnToDirectory ? ".." : Route);
    }

#endif

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Prepare(this, L.T("Settings"));
        var body = Body();
        body.MaximumWidthRequest = 720;
        foreach (var (title, links) in Groups)
        {
            var section = body;
            if (title != null)
            {
                var heading = Text(L.T(title), 17, bold: true);
                SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
                section = Stack(heading);
                body.Add(section);
            }
            foreach (var link in links)
            {
                var button = Link(link.Label, link.Icon, () => link.Open(this));
                button.AutomationId = "settings-" + link.Route;
                section.Add(button);
            }
        }
        PageBody = Scroll(body);
    }

    private static Button Link(string label, string icon, Func<Task> open)
    {
        var button = Button(label, open);
        button.ImageSource = AppIcons.Source(icon, Green);
        button.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 12);
        button.HandlerChanged += (_, _) => {
#if WINDOWS
            if (button.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Button native)
                native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
#elif ANDROID
            if (button.Handler?.PlatformView is Android.Widget.Button native)
                native.Gravity = Android.Views.GravityFlags.Start | Android.Views.GravityFlags.CenterVertical;
#endif
        };
        return button;
    }
}
