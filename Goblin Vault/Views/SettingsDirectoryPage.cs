using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class SettingsDirectoryPage : FinancePage
{
    internal const string Route = "settings-directory";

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

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Prepare(this, L.T("Settings"));
        var body = Body();
        body.MaximumWidthRequest = 720;
        body.Add(Destination("Expense categories", AppIcons.Categories, "categories", () => new CategoriesPage()));
        body.Add(Group("Monthly planning",
            Destination("Income", AppIcons.Income, "income-settings", () => new IncomeSettingsPage()),
            Destination("Fixed costs", AppIcons.Expenses, "fixed-cost-settings", () => new FixedCostSettingsPage()),
            Destination("Spending period", AppIcons.Month, "spending-period", () => new SpendingPeriodPage()),
            Destination("Optional plans", AppIcons.Plans, "optional-plans", () => new OptionalPlansPage())));
        body.Add(Group("Account & preferences",
            Destination("Account", AppIcons.Account, "account", () => new AccountPage()),
            Destination("Language & region", AppIcons.Region, "regional-settings", () => new RegionalSettingsPage())));
        body.Add(Link("Getting started", AppIcons.Help, () => GettingStartedPage.Open(this)));
        PageBody = Scroll(body);
    }

    private static View Group(string title, params View[] destinations)
    {
        var heading = Text(L.T(title), 17, bold: true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        var section = Stack(heading);
        foreach (var destination in destinations) section.Add(destination);
        return section;
    }

    private Button Destination(string label, string icon, string route, Func<Page> createPage)
    {
        var link = Link(label, icon, async () => {
            if (Parent is NavigationPage navigation) await navigation.PushAsync(createPage());
            else if (Shell.Current is AppShell shell) await shell.OpenSettingsAsync(route);
        });
        link.AutomationId = "settings-" + route;
        return link;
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
