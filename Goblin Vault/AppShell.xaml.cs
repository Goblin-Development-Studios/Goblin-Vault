namespace Goblin_Vault;

public partial class AppShell : Shell
{
    private readonly SemaphoreSlim _navigationGate = new(1, 1);
    public AppShell()
    {
        InitializeComponent();
        RefreshTitles();
        Services.L.Changed += OnLanguageChanged;
        HandlerChanged += (_, _) => { if (Handler is null) Services.L.Changed -= OnLanguageChanged; };
#if !WINDOWS
        Routing.RegisterRoute(Views.SettingsDirectoryPage.Route, typeof(Views.SettingsDirectoryPage));
#endif
        Routing.RegisterRoute("income-settings", typeof(Views.IncomeSettingsPage));
        Routing.RegisterRoute("spending-period", typeof(Views.SpendingPeriodPage));
        Routing.RegisterRoute("fixed-cost-settings", typeof(Views.FixedCostSettingsPage));
        Routing.RegisterRoute("optional-plans", typeof(Views.OptionalPlansPage));
        Routing.RegisterRoute("regional-settings", typeof(Views.RegionalSettingsPage));
        Routing.RegisterRoute("categories", typeof(Views.CategoriesPage));
        Routing.RegisterRoute("account", typeof(Views.AccountPage));
        Routing.RegisterRoute("notifications", typeof(Views.NotificationSettingsPage));
    }

    public async Task OpenSectionAsync(string route)
    {
        await _navigationGate.WaitAsync();
        try
        {
            var source = CurrentPage as Views.YearOverviewPage;
            await GoToAsync($"//{route}", false);
            // Always return to the section root, including a tap on the section
            // that was open before settings. Finish before opening another page.
            if (Navigation.NavigationStack.Count > 1) await Navigation.PopToRootAsync(false);
            if (source is not null && CurrentPage is Views.YearOverviewPage report && source != report)
                report.FollowSelection(source);
        }
        finally { _navigationGate.Release(); }
    }

    internal async Task OpenSettingsAsync(string route)
    {
        await _navigationGate.WaitAsync();
        try { await GoToAsync(route, false); }
        finally { _navigationGate.Release(); }
    }
    private void OnLanguageChanged(object? sender, EventArgs args) => Dispatcher.Dispatch(RefreshTitles);
    private void RefreshTitles()
    {
        foreach (var tab in Items.SelectMany(i => i.Items))
        foreach (var content in tab.Items)
            if (Views.SectionNavigation.Title(content.Route) is string title)
                tab.Title = content.Title = Services.L.T(title);
    }
}
