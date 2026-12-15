using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Goblin_Vault.Views;
using NativeTree = Microsoft.UI.Xaml.Media.VisualTreeHelper;
using NativePeers = Microsoft.UI.Xaml.Automation.Peers;

namespace Goblin_Vault;

// Use a fresh local vault and the real Shell navigation. No sign-in or network.
public partial class App : Application
{
    public App() => InitializeComponent();
    public Task OpenAccountAsync(Window window) => throw new NotSupportedException();
    public Task SignOutAsync(Window window) => throw new NotSupportedException();

    protected override Window CreateWindow(IActivationState? activation)
    {
        AccountData.Select("capital-ui-check-" + Guid.NewGuid().ToString("N"));
        var store = PersonalFinances.Instance;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var month = SpendingPeriod.MonthOf(today);
        var window = new Window(new ContentPage());
        var results = new List<string>();
        static T Find<T>(ContentPage page, string id) where T : View =>
            page.Content!.GetVisualTreeDescendants().OfType<T>().Single(v => v.AutomationId == id);
        async Task Check(ContentPage page, string id, decimal expected, string operation)
        {
            for (int i = 0; i < 20 && Find<Label>(page, id).Text != L.Money(expected); i++)
                await Task.Delay(50);
            var actual = Find<Label>(page, id).Text;
            results.Add($"{(actual == L.Money(expected) ? "PASS" : "FAIL")} {operation}: {actual} (expected {L.Money(expected)})");
        }
        async Task WaitFor(Func<bool> ready)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(50);
            if (!ready()) throw new TimeoutException("The expected workspace screen did not open.");
        }
        void Expect(bool condition, string description) => results.Add((condition ? "PASS " : "FAIL ") + description);
        window.Created += async (_, _) => {
            try {
                var statementCsv = $"date;description;debit;credit;currency\n2026-01-08;Dinner;100;0;{L.Currency}\n2026-01-08;TWINT;0;50;{L.Currency}\n2026-01-08;Other;0;1;XYZ";
                using var csv = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(statementCsv));
                var (statement, skipped) = await TransactionImportService.ReadStatement(csv, new ImportSourcePreset());
                Expect(statement.Select(row => row.Change).SequenceEqual(new decimal[] { -100, 50 }) && skipped == 1,
                    "bank comparison preserves debit and credit signs and excludes foreign currency rows");
                AccountWorkspace.Open(window, store, () => Task.CompletedTask);
                await WaitFor(() => window.Page is MainBankAccountPage { IsLoaded: true });
                var setup = (ContentPage)window.Page!;
                Expect(!Find<Button>(setup, "settings-menu").IsVisible && !Find<Button>(setup, "page-back").IsVisible, "setup has no navigation into the workspace");
                var submit = (IButtonController)Find<Button>(setup, "save-main-account");
                submit.SendClicked();
                Expect(window.Page == setup && store.Profile.MainAccount is null && Find<Label>(setup, "main-account-error").IsVisible, "empty balance cannot finish setup");
                Find<Entry>(setup, "main-opening-balance").Text = "0";
                submit.SendClicked();
                Expect(store.Profile.MainAccount is null && Find<Label>(setup, "main-account-error").Text == L.T("Choose the date of the bank balance you entered."), "statement date must be supplied");
                Find<DatePicker>(setup, "main-statement-date").Date = today.ToDateTime(TimeOnly.MinValue);
                submit.SendClicked();
                await WaitFor(() => window.Page is IncomeSetupPage { IsLoaded: true });
                var incomeSetup = (IncomeSetupPage)window.Page!;
                var saveChoice = Find<Button>(incomeSetup, "save-income-setup");
                Expect(!saveChoice.IsEnabled && !Find<Button>(incomeSetup, "settings-menu").IsVisible &&
                    !Find<Button>(incomeSetup, "page-back").IsVisible && !store.Profile.SeenGettingStarted,
                    "income setup requires a choice before the optional walkthrough and workspace");
                ((IButtonController)Find<Button>(incomeSetup, "setup-income-Monthly")).SendClicked();
                Expect(!Find<Switch>(incomeSetup, "setup-include-balance").IsToggled, "monthly pay keeps the standard budget default");
                ((IButtonController)Find<Button>(incomeSetup, "setup-income-Irregular")).SendClicked();
                Expect(saveChoice.IsEnabled && Find<Switch>(incomeSetup, "setup-include-balance").IsToggled,
                    "irregular earnings start with the main opening balance included");
                ((IButtonController)saveChoice).SendClicked();
                await WaitFor(() => window.Page is AppShell first && first.Navigation.ModalStack.LastOrDefault() is NavigationPage { RootPage: GettingStartedPage });
                var firstShell = (AppShell)window.Page!;
                Expect(store.Profile.MainAccount?.OpeningBalance == 0 && store.Profile.FundAccounts.Count == 0, "explicit zero configures exactly one default main account");
                var tour = (NavigationPage)firstShell.Navigation.ModalStack.Last();
                var startTour = Find<Button>((ContentPage)tour.CurrentPage, "guide-start");
                ((IButtonController)startTour).SendClicked();
                await WaitFor(() => tour.CurrentPage is OverviewPage { IsLoaded: true } && startTour.IsEnabled);
                var earningsPage = (OverviewPage)tour.CurrentPage;
                Expect(store.Profile.SpendingCycle.Pattern == IncomePattern.Irregular && store.Profile.Items.Count == 0,
                    "irregular setup persists without inventing a salary");
                ((IButtonController)Find<Button>(earningsPage, "home-money-received")).SendClicked();
                await WaitFor(() => earningsPage.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage: FinanceFormPage { IsLoaded: true } });
                var payForm = (ContentPage)((NavigationPage)earningsPage.Navigation.ModalStack.Last()).CurrentPage;
                Expect((string)Find<Picker>(payForm, "money-received-reason").SelectedItem == L.T("Earnings"),
                    "the irregular walkthrough opens the real earnings form with the right reason");
                Find<Entry>(payForm, "money-received-amount").Text = L.Input(70);
                var saveWage = Find<Button>(payForm, "save-money-received");
                ((IButtonController)saveWage).SendClicked();
                await WaitFor(() => saveWage.IsEnabled && earningsPage.IsLoaded &&
                    earningsPage.Navigation.ModalStack.LastOrDefault() == tour && store.Profile.IncomingPayments.Count == 1);
                var wage = store.Profile.IncomingPayments.Single();
                Expect(wage is { IsEarnings: true, Amount: 70, ExpenseId: null, AccountId: null } &&
                    wage.Date == today && store.Profile.IncomeReceipts.Count == 0, "the live form posts earnings once without a salary or repayment");
                var nextAfterEarnings = Find<Button>(earningsPage, "guide-next");
                ((IButtonController)nextAfterEarnings).SendClicked();
                await WaitFor(() => tour.CurrentPage != earningsPage && tour.CurrentPage is OverviewPage { IsLoaded: true } && nextAfterEarnings.IsEnabled);
                Expect(Find<Button>((OverviewPage)tour.CurrentPage, "home-add-expense").IsEnabled, "guide highlights the actual expense action after earnings");
                var nextAfterExpense = Find<Button>((OverviewPage)tour.CurrentPage, "guide-next");
                ((IButtonController)nextAfterExpense).SendClicked();
                await WaitFor(() => tour.CurrentPage is CapitalPage { IsLoaded: true } && nextAfterExpense.IsEnabled);
                Expect(Find<Button>((CapitalPage)tour.CurrentPage, "capital-main-account").Text == store.Profile.MainAccount?.Name, "guide opens Capital with the configured main account");
                var nextAfterCapital = Find<Button>((CapitalPage)tour.CurrentPage, "guide-next");
                ((IButtonController)nextAfterCapital).SendClicked();
                await WaitFor(() => tour.CurrentPage is OverviewPage { IsLoaded: true } && nextAfterCapital.IsEnabled);
                var finish = Find<Button>((OverviewPage)tour.CurrentPage, "guide-next");
                Expect(finish.Text == L.T("Finish guide"), "guide ends at the spending balance");
                ((IButtonController)finish).SendClicked();
                await WaitFor(() => firstShell.Navigation.ModalStack.Count == 0);
                store.DeleteMoneyIn(wage);
                store.MarkGuideSeen();
                store.SetMainAccount(null);
                await WaitFor(() => window.Page is MainBankAccountPage);
                Expect(store.Profile.SeenGettingStarted, "previously seen guide cannot waive a missing statement");
                store.SetMainAccount(new("Only account", -800, today.AddDays(-1)) { IsClosingBalance = true });
                await WaitFor(() => window.Page is AppShell { IsLoaded: true });
                var shell = (AppShell)window.Page!;
                Expect(shell.Navigation.ModalStack.Count == 0, "restored main account unlocks without a second setup or tour");
                store.SaveItem(null, RecurringItemKind.Income, month, "Salary", 3850);
                var salary = store.Profile.Items.Single().Id;
                var initialRule = store.Profile.SpendingCycle;
                store.SaveSpendingCycle(new(SalaryId: salary) { Pattern = IncomePattern.Mixed });
                var previous = month.AddMonths(-1);
                store.SaveItem(salary, RecurringItemKind.Income, previous, "Salary", 3850);
                store.SetIncomeReceipt(salary, previous, null, 3850, previous.AddDays(22));
                await WaitFor(() => shell.CurrentPage is OverviewPage { IsLoaded: true });
                var payrollHome = (OverviewPage)shell.CurrentPage!;
                await IncomeDeposits.Edit(payrollHome, salary, month, "Salary", 3850, null, () => { });
                var confirm = (ContentPage)((NavigationPage)payrollHome.Navigation.ModalStack.Last()).CurrentPage;
                Find<DatePicker>(confirm, "deposit-date").Date = month.ToDateTime(TimeOnly.MinValue);
                Expect(Find<Label>(confirm, "deposit-period").Text == L.F($"Funds {L.Month(month.AddMonths(1))}") &&
                    store.Profile.IncomeReceipts.Count == 1, "an early salary previews the next month without posting a deposit");
                await payrollHome.Navigation.PopModalAsync(false);
                store.SetIncomeReceipt(salary, previous, store.Profile.IncomeReceipts.Single(), null, default);
                store.SaveSpendingCycle(initialRule);
                store.SetIncomeReceipt(salary, month, null, 3850, today);
                for (int i = 0; i < 40 && shell.CurrentPage is null; i++) await Task.Delay(50);
                await shell.OpenSectionAsync("capital");
                for (int i = 0; i < 40 && shell.CurrentPage is not CapitalPage; i++) await Task.Delay(50);
                var capital = shell.CurrentPage as CapitalPage ?? throw new InvalidOperationException("Capital did not open.");
                await Check(capital, "capital-total-value", 3050, "single account after salary confirmation");
                var firstSavings = new FundAccount(Guid.NewGuid(),"A",100,false);
                var secondSavings = new FundAccount(Guid.NewGuid(),"B",200,false);
                var sample = store.Profile with { FundAccounts = [firstSavings,secondSavings] };
                var looks = new[] {AccountPresentation.Look(sample,null),AccountPresentation.Look(sample,firstSavings.Id),
                    AccountPresentation.Look(sample,secondSavings.Id),AccountPresentation.Suggest(sample,new("Forest","Bank"))};
                Expect(looks.Select(s => s.Color).Distinct().Count() == looks.Length,"unused account colors come first, even for accounts of the same type");
                Expect(!AccountPresentation.Shared(null) && !capital.Content!.GetVisualTreeDescendants().Any(v => v is Image { AutomationId:"capital-main-account-group" }),
                    "a private account has no group icon");
                Community.Current.FixtureStatements(true,today);
                await Check(capital,"capital-total-value",3125,"shared capital counts the owner correction once and the invited balance once");
                var joinedId = new string('c',32);
                Expect(Find<Image>(capital,"capital-main-account-group").Source is FontImageSource { Glyph: AppIcons.Group } &&
                    Find<Image>(capital,"joined-" + joinedId + "-group").WidthRequest == 16 &&
                    Find<Image>(capital,"pie-entry-0-group").Source is FontImageSource { Glyph: AppIcons.Group } &&
                    SemanticProperties.GetDescription(Find<Button>(capital,"capital-main-account"))!.Contains(L.T("Shared account")),
                    "owner and guest see a separate small shared marker on Capital and the chart");
                ((IButtonController)Find<Button>(capital,"joined-" + new string('c',32))).SendClicked();
                await WaitFor(() => capital.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage.IsLoaded:true });
                var jointPage = (VaultPage)((NavigationPage)capital.Navigation.ModalStack.Last()).CurrentPage;
                ((IButtonController)Find<Button>(jointPage,"edit-shared-style")).SendClicked();
                await WaitFor(() => capital.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage:FinanceFormPage { IsLoaded:true } });
                var appearance = (FinanceFormPage)((NavigationPage)capital.Navigation.ModalStack.Last()).CurrentPage;
                Find<Picker>(appearance,"account-color").SelectedIndex = 3;
                var saveStyle = Find<Button>(appearance,"save-shared-style");
                ((IButtonController)saveStyle).SendClicked();
                await WaitFor(() => saveStyle.IsEnabled && capital.Navigation.ModalStack.LastOrDefault() is NavigationPage nav && nav.CurrentPage == jointPage);
                var myLook = AccountPresentation.JoinedLooks(store.Profile,Community.Current.Joined)[joinedId];
                Expect(myLook.Color == "Rose" && myLook.Icon == "Wallet" && AccountPresentation.Look(store.Profile,null) == looks[0],
                    "the guest's account appearance leaves the owner's icon and color intact");
                var jointEntry = Find<Button>(jointPage,"shared-entry-a" + new string('b',32));
                Expect(jointEntry.TextColor.Equals(AccountPresentation.Tint(myLook)),"joined account transactions use the selected color");
                Expect(jointEntry.Text.Contains("Coffee") && jointEntry.IsEnabled,"an accepted guest can open every shared entry");
                ((IButtonController)jointEntry).SendClicked();
                await WaitFor(() => capital.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage:FinanceFormPage { IsLoaded:true } });
                var guestEditor = (FinanceFormPage)((NavigationPage)capital.Navigation.ModalStack.Last()).CurrentPage;
                Expect(guestEditor.Form.GetVisualTreeDescendants().OfType<Entry>().Any(e => e.Text == "Coffee") &&
                    guestEditor.Form.GetVisualTreeDescendants().OfType<Button>().Any(b => b.Text == L.T("Delete entry")),
                    "guest editor provides the selected entry and a delete action");
                await capital.Navigation.PopModalAsync(false);
                await capital.Navigation.PopModalAsync(false);
                Community.Current.FixtureStatements(false,today);
                await Check(capital,"capital-total-value",3050,"removing the test shares leaves the private account intact");
                Community.Current.FixtureInbox();
                var bell = Find<Button>(capital,"inbox-bell");
                var dot = Find<Border>(capital,"inbox-unread");
                Expect(dot.IsVisible,"new messages show an unread badge");
                ((IButtonController)bell).SendClicked();
                await WaitFor(() => Find<NotificationPanel>(capital,"inbox-popup").Height > 0);
                Expect(shell.CurrentPage == capital && !Find<CheckBox>(capital,"inbox-mark-all").IsChecked,
                    "opening the notification popup keeps messages unread and stays on Capital");
                var preview = Find<Label>(capital,"inbox-preview-" + new string('a',32));
                Expect(preview.MaxLines == 2 && preview.Text == "Invite someone to manage your household account.",
                    "notification preview uses the first paragraph and limits body text");
                if (Environment.GetEnvironmentVariable("GV_INBOX_PREVIEWS") == "1")
                {
                    foreach (int width in new[] { 1120, 390 })
                    {
                        window.Width = width;
                        window.Height = 850;
                        await Task.Delay(750);
                        var sheet = Find<Border>(capital,"inbox-sheet");
                        Expect(sheet.Width <= capital.Width && sheet.Height <= capital.Height &&
                            Find<Border>(capital,"inbox-picture-" + new string('a',32)).Width > 0 && preview.Width > 100,
                            $"inbox preview and thumbnail fit at {width}");
                        var shot = await sheet.CaptureAsync() ?? throw new InvalidOperationException("No inbox preview");
                        using var file = File.Create(Path.Combine(AppContext.BaseDirectory,$"inbox-{width}.png"));
                        await shot.CopyToAsync(file);
                    }
                    window.Width = 1120;
                    await Task.Delay(350);
                }
                ((IButtonController)Find<Button>(capital,"inbox-filter-updates")).SendClicked();
                ((IButtonController)Find<Button>(capital,"inbox-find")).SendClicked();
                Find<Entry>(capital,"inbox-search").Text = "PURCHASES";
                Expect(capital.Content!.GetVisualTreeDescendants().OfType<Button>().Count(b=>b.AutomationId?.StartsWith("inbox-message-") == true) == 1 &&
                    Community.Current.Messages.All(m=>!m.Read),"search matches update body and leaves the full inbox unread");
                ((IButtonController)Find<Button>(capital,"inbox-message-" + new string('a',32))).SendClicked();
                await WaitFor(() => Community.Current.Messages.Count(m => m.Read) == 1);
                Expect(capital.Navigation.ModalStack.Last() is NavigationPage { CurrentPage:ContentPage messagePage } &&
                    Find<Label>(messagePage,"notification-full-text").Text == Community.Current.Messages[0].Body,
                    "a message opens as a full page with its original paragraphs");
                await capital.Navigation.PopModalAsync(false);
                await WaitFor(() => dot.IsVisible);
                Expect(Find<Entry>(capital,"inbox-search").Text == "PURCHASES","returning from a full message keeps the filtered inbox");
                Find<CheckBox>(capital,"inbox-mark-all").IsChecked = true;
                Expect(!dot.IsVisible && Community.Current.Messages.All(m => m.Read),"mark all clears the remaining badge");
                ((IButtonController)Find<Button>(capital,"inbox-close")).SendClicked();
                await shell.OpenSettingsAsync("notifications");
                await WaitFor(() => shell.CurrentPage is NotificationSettingsPage { IsLoaded:true });
                var notifications = (NotificationSettingsPage)shell.CurrentPage!;
                Find<Switch>(notifications,"push-activity").IsToggled = true;
                Expect(Community.Current.Enabled("activity") && !Community.Current.Enabled("updates") &&
                    !Community.Current.Enabled("invites"), "the three push choices are independent");
                Find<Switch>(notifications,"push-activity").IsToggled = false;
                await shell.GoToAsync("..",false);
                await WaitFor(() => shell.CurrentPage == capital);
                var gear = Find<Button>(capital, "settings-menu");
                var root = ((Microsoft.UI.Xaml.FrameworkElement)gear.Handler!.PlatformView!).XamlRoot;
                static IEnumerable<Microsoft.UI.Xaml.Controls.MenuFlyoutItem> MenuItems(Microsoft.UI.Xaml.DependencyObject node)
                {
                    if (node is Microsoft.UI.Xaml.Controls.MenuFlyoutItem link) yield return link;
                    for (var n = 0; n < NativeTree.GetChildrenCount(node); n++)
                        foreach (var item in MenuItems(NativeTree.GetChild(node, n))) yield return item;
                }
                Microsoft.UI.Xaml.Controls.MenuFlyoutItem[] OpenMenu() => NativeTree.GetOpenPopupsForXamlRoot(root)
                    .Where(p => p.IsOpen && p.Child != null).SelectMany(p => MenuItems(p.Child)).ToArray();
                ((IButtonController)gear).SendClicked();
                await WaitFor(() => OpenMenu().Length == 9);
                Expect(shell.CurrentPage == capital && OpenMenu().Any(i => i.Text == L.T("Notifications")), "the desktop settings dropdown includes notifications");
                var link = OpenMenu().Single(i => i.Text == L.T("Spending period"));
                var peer = NativePeers.FrameworkElementAutomationPeer.CreatePeerForElement(link);
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(NativePeers.PatternInterface.Invoke)).Invoke();
                await WaitFor(() => shell.CurrentPage is SpendingPeriodPage { IsLoaded: true });
                Expect(Find<Picker>((SpendingPeriodPage)shell.CurrentPage!, "cycle-mode").IsEnabled, "the dropdown opens the spending period editor directly");
                var patternPicker = Find<Picker>((SpendingPeriodPage)shell.CurrentPage!, "cycle-income");
                Expect(patternPicker.SelectedIndex == (int)IncomePattern.Irregular, "the setup choice can be revisited in settings");
                patternPicker.SelectedIndex = (int)IncomePattern.Mixed;
                Expect(!Find<Switch>((SpendingPeriodPage)shell.CurrentPage!, "cycle-include-balance").IsToggled &&
                    store.Profile.SpendingCycle.Pattern == IncomePattern.Irregular, "changing the preset previews defaults without saving");
                await shell.GoToAsync("..", false);
                await WaitFor(() => shell.CurrentPage == capital);
                var phoneTabs = (ScrollView)SectionNavigation.Subpages("savings", true)!;
                phoneTabs.WidthRequest = 320;
                phoneTabs.HorizontalOptions = LayoutOptions.Center;
                var narrow = new ContentPage { Content = new VerticalStackLayout { Children = { phoneTabs } } };
                await shell.Navigation.PushModalAsync(narrow, false);
                var lastTab = Find<Button>(narrow, "sub-savings");
                await WaitFor(() => lastTab.Width > 0 && phoneTabs.Width > 0);
                await Task.Delay(400);
                Expect(phoneTabs.Width <= 321 && phoneTabs.Content.Width > phoneTabs.Width &&
                    lastTab.X + lastTab.Width <= phoneTabs.ScrollX + phoneTabs.Width + 1 &&
                    Find<Button>(narrow, "sub-subscriptions").Text == L.T("Subscriptions") &&
                    phoneTabs.GetVisualTreeDescendants().OfType<Button>().Count(b => b.Height >= 48) == 5,
                    "at 320 px all five Plans tabs keep full labels and touch targets, with the selected last tab in view");
                await phoneTabs.ScrollToAsync(0, 0, false);
                // WinUI can complete ScrollToAsync inside Arrange. Close the test
                // modal on the next dispatcher turn, once its children can detach.
                await Task.Yield();
                await WaitFor(() => phoneTabs.ScrollX < 1);
                Expect(Find<Button>(narrow, "sub-payments").X >= 0 && shell.Navigation.ModalStack.Last() == narrow,
                    "scrolling back to the first phone tab does not trigger navigation");
                await shell.Navigation.PopModalAsync(false);
                async Task<T> Visit<T>(string button) where T : ContentPage
                {
                    ((IButtonController)Find<Button>((ContentPage)shell.CurrentPage!, button)).SendClicked();
                    await WaitFor(() => shell.CurrentPage is T { IsLoaded: true });
                    return (T)shell.CurrentPage!;
                }
                var activity = await Visit<ActivityPage>("nav-activity");
                Expect(activity.Content!.GetVisualTreeDescendants().OfType<Button>().Count(v => v.AutomationId?.StartsWith("nav-") == true) == 5,
                    "desktop shows five primary tabs");
                var expectedLeft = MonthlySpendingMoney.Build(store, [], new(), [], today).Left;
                await Check(activity, "activity-total", expectedLeft, "Activity opens on Home’s spending money");
                ((IButtonController)Find<Button>(activity, "activity-previous")).SendClicked();
                Expect(Find<Button>(activity, "activity-next").IsEnabled && Find<Picker>(activity, "activity-range").SelectedIndex == 0,
                    "previous spending period makes forward navigation available");
                ((IButtonController)Find<Button>(activity, "activity-next")).SendClicked();
                Expect(!Find<Button>(activity, "activity-next").IsEnabled, "forward stops at the current spending period");
                Find<Picker>(activity, "activity-range").SelectedIndex = 1;
                Expect(Find<Picker>(activity, "activity-range").SelectedIndex == 1, "Activity switches to calendar months");
                Find<Picker>(activity, "activity-range").SelectedIndex = 0;
                Find<SearchBar>(activity, "activity-search").Text = "no such transaction";
                Expect(Find<Label>(activity, "activity-results").Text == L.T("No transactions match these filters."), "search refreshes results immediately");
                Find<SearchBar>(activity, "activity-search").Text = "";
                ((IButtonController)Find<Button>(activity, "activity-filters")).SendClicked();
                Expect(Find<DatePicker>(activity, "activity-from").Date == SpendingPeriod.For(store.Profile, today).Start.ToDateTime(TimeOnly.MinValue)
                    && Find<DatePicker>(activity, "activity-until").Date == today.ToDateTime(TimeOnly.MinValue), "Activity starts with the current period through today");
                Find<DatePicker>(activity, "activity-from").Date = today.AddDays(-12).ToDateTime(TimeOnly.MinValue);
                Find<DatePicker>(activity, "activity-until").Date = today.AddDays(-1).ToDateTime(TimeOnly.MinValue);
                ((IButtonController)Find<Button>(activity, "activity-apply")).SendClicked();
                Expect(Find<Picker>(activity, "activity-range").SelectedItem as string == L.T("Custom dates")
                    && Find<Label>(activity, "activity-results").Text == L.T("No transactions match these filters."),
                    "a custom From and Until range excludes today’s deposit");
                ((IButtonController)Find<Button>(activity, "activity-filters")).SendClicked();
                ((IButtonController)Find<Button>(activity, "activity-all-time")).SendClicked();
                ((IButtonController)Find<Button>(activity, "activity-apply")).SendClicked();
                Expect(Find<Label>(activity, "activity-total").Text == "+" + L.Money(3850), "all-time cash flow remains an explicit choice");
                ((IButtonController)Find<Button>(activity, "activity-filters")).SendClicked();
                ((IButtonController)Find<Button>(activity, "activity-advanced")).SendClicked();
                Expect(Find<Picker>(activity, "activity-product").IsVisible && Find<Picker>(activity, "activity-group").IsVisible,
                    "advanced filters include products and product groups");
                Find<CheckBox>(activity, "activity-type-Expense").IsChecked = true;
                ((IButtonController)Find<Button>(activity, "activity-apply")).SendClicked();
                Expect(Find<Label>(activity, "activity-results").Text == L.T("No transactions match these filters."), "expense filter excludes salary");
                ((IButtonController)Find<Button>(activity, "activity-filters")).SendClicked();
                ((IButtonController)Find<Button>(activity, "activity-reset")).SendClicked();
                await Check(activity, "activity-total", expectedLeft, "reset returns to Home’s remaining spending money");
                await Visit<ExpensesPage>("sub-expenses");
                await Visit<ReceivedPage>("sub-received");
                await Visit<SharesPage>("sub-owed");
                var analytics = await Visit<ProductSpendingPage>("nav-analytics");
                Expect(Find<View>(analytics, "expense-category-chart") != null, "Analytics has a spending chart");
                var monthPage = await Visit<MonthReportPage>("sub-month");
                void CheckWorksheet(YearOverviewPage page, string label)
                {
                    var headings = Find<Grid>(page, "year-worksheet").GetVisualTreeDescendants().OfType<Label>().Select(l => l.Text).ToArray();
                    Expect(new[] { "Fixed costs", "Subscriptions", "Recurring expenses" }.All(h => headings.Contains(L.T(h))), label);
                }
                CheckWorksheet(monthPage, "Month separates three kinds of regular spending");
                await Visit<YearOverviewPage>("sub-year");
                await WaitFor(() => shell.CurrentPage?.GetType() == typeof(YearOverviewPage));
                CheckWorksheet((YearOverviewPage)shell.CurrentPage!, "Year separates three kinds of regular spending");
                var plans = await Visit<PaymentsPage>("nav-plans");
                foreach (var mode in new[] { 1, 2, 0 }) Find<Picker>(plans, "plan-view").SelectedIndex = mode;
                Expect(Find<Button>(plans, "add-upcoming-payment").IsEnabled, "bill calendar and history switch back to upcoming bills");
                await Visit<PlannedCostsPage>("sub-fixed");
                var subs = await Visit<SubscriptionsPage>("sub-subscriptions");
                ((IButtonController)Find<Button>(subs, "add-subscription")).SendClicked();
                await WaitFor(() => shell.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage: FinanceFormPage });
                var editor = (FinanceFormPage)((NavigationPage)shell.Navigation.ModalStack.Last()).CurrentPage;
                var frequency = Find<Picker>(editor, "subscription-frequency");
                frequency.SelectedIndex = 1;
                Expect(frequency.Items.Count == 2 && frequency.SelectedIndex == 1, "subscription editor offers monthly and yearly billing");
                await shell.Navigation.PopModalAsync();
                await Visit<RecurringExpensesPage>("sub-recurring");
                await Visit<SavingsPage>("sub-savings");
                await Visit<CapitalPage>("nav-capital");
                await Visit<AssetsPage>("sub-assets");
                await Visit<TransfersPage>("sub-transfers");
                capital = await Visit<CapitalPage>("sub-capital");
                Expect(true, "all subpages are reachable through real navigation buttons");
                var encrypted = new TreeVault(new byte[32], "capital-ui-fixture");
                var legacy = store.Profile with { IncomeReceipts = [] };
                var tree = encrypted.Create(new JsonObject { ["v1"] = new JsonObject { ["financeProfile"] = JsonSerializer.SerializeToNode(legacy) } });
                File.WriteAllText(Path.Combine(AccountData.DirectoryPath, "finance-profile.json"),
                    encrypted.ReadFull(tree)["v1"]!["financeProfile"]!.ToJsonString());
                store.Reload();
                await Check(capital, "capital-total-value", -800, "visible Capital after restored profile reload");
                ((IButtonController)Find<Button>(capital, "capital-main-account")).SendClicked();
                await Task.Delay(400);
                var detail = (ContentPage)((NavigationPage)shell.Navigation.ModalStack.Last()).CurrentPage;
                await Check(detail, "capital-current-balance", -800, "open the only account after reload");
                Expect(Find<Button>(detail,"share-account").IsVisible,"a selected bank account offers sharing");
                store.SetIncomeReceipt(salary, month, null, 3850, today);
                await Check(detail, "capital-current-balance", 3050, "confirm salary while account is visible");
                store.SetIncomeReceipt(salary, month, store.Profile.IncomeReceipts.Single(), 3850, today);
                await Check(detail, "capital-current-balance", 3050, "confirm the same deposit again");
                await shell.Navigation.PopModalAsync();
                await Check(capital, "capital-total-value", 3050, "return to Capital after confirmation");
                store.SetIncomeReceipt(salary, month, store.Profile.IncomeReceipts.Single(), null, default);
                await Check(capital, "capital-total-value", -800, "undo salary while Capital is visible");
                var refresh = Find<Button>(capital, "capital-refresh");
                ((IButtonController)refresh).SendClicked();
                var feedback = capital.Content!.GetVisualTreeDescendants().OfType<Label>()
                    .Any(label => label.Text == L.T("Recalculated from saved balances."));
                results.Add(feedback ? "PASS manual capital refresh works for a cash-only vault" : "FAIL missing refresh feedback");
                await Check(capital, "capital-total-value", -800, "refresh preserves the only account balance");
                var savings = new FundAccount(Guid.NewGuid(), "Savings", 850, false);
                store.SaveFund(savings);
                store.SetIncomeReceipt(salary, month, null, 2200, today);
                store.SetMainAccount(null);
                await WaitFor(() => window.Page is MainBankAccountPage { IsLoaded: true });
                var returning = (ContentPage)window.Page!;
                Expect(string.IsNullOrEmpty(Find<Entry>(returning, "main-opening-balance").Text), "existing savings and salary do not prefill an invented bank balance");
                Find<Entry>(returning, "main-opening-balance").Text = "35";
                Find<DatePicker>(returning, "main-statement-date").Date = today.ToDateTime(TimeOnly.MinValue);
                ((IButtonController)Find<Button>(returning, "save-main-account")).SendClicked();
                await WaitFor(() => window.Page is AppShell { IsLoaded: true });
                var returningShell = (AppShell)window.Page!;
                await returningShell.OpenSectionAsync("capital");
                await WaitFor(() => returningShell.CurrentPage is CapitalPage);
                await Check((CapitalPage)returningShell.CurrentPage, "capital-total-value", 885, "closing statement plus existing savings counts the same-day salary only once");
                store.Reload();
                Expect(store.Profile.FundAccounts.Single() == savings && store.Profile.IncomeReceipts.Single().Amount == 2200 && store.Profile.MainAccount?.OpeningBalance == 35, "legacy savings, salary and confirmed main balance survive a reload");
                store.SaveItem(null, RecurringItemKind.FixedCost, month.AddMonths(-2), "Phone", 28.95m, expectedDay: 31, billsPreviousMonth: true);
                var phone = store.Profile.Items.Single(i => i.Kind == RecurringItemKind.FixedCost);
                store.SetFixedCostCarryFrom(month.AddMonths(-2));
                await returningShell.OpenSectionAsync("home");
                await WaitFor(() => returningShell.CurrentPage is OverviewPage { IsLoaded: true });
                var home = (OverviewPage)returningShell.CurrentPage;
                var toggle = Find<Button>(home, $"fixed-cost-months-{phone.Id:N}");
                ((IButtonController)toggle).SendClicked();
                Expect(home.Content!.GetVisualTreeDescendants().OfType<Button>().Count(b =>
                    b.AutomationId?.StartsWith($"home-fixed-paid-{phone.Id:N}") == true) == 3, "Other months opens three separately editable invoices");
                ((IButtonController)toggle).SendClicked();
                Expect(toggle.Text == L.F($"Other months ({2}) · {2} unpaid"), "the compact list counts only additional unpaid months");
                await returningShell.OpenSectionAsync("subscriptions");
                await WaitFor(() => returningShell.CurrentPage is SubscriptionsPage { IsLoaded: true });
                var page = (SubscriptionsPage)returningShell.CurrentPage!;
                ((IButtonController)Find<Button>(page, "add-subscription")).SendClicked();
                await WaitFor(() => returningShell.Navigation.ModalStack.LastOrDefault() is NavigationPage { CurrentPage: FinanceFormPage });
                var add = (FinanceFormPage)((NavigationPage)returningShell.Navigation.ModalStack.Last()).CurrentPage;
                Find<Entry>(add, "subscription-name").Text = "Music";
                Find<Entry>(add, "subscription-price").Text = L.Input(12.50m);
                Find<Entry>(add, "subscription-day").Text = "12";
                ((IButtonController)Find<Button>(add, "save-subscription")).SendClicked();
                await WaitFor(() => returningShell.Navigation.ModalStack.Count == 0 && store.Profile.Items.Any(i => i.IsSubscription));
                await Check(page, "subscriptions-due", 12.50m, "saving a subscription updates the due total without including other fixed costs");
                await returningShell.OpenSectionAsync("home");
                await WaitFor(() => returningShell.CurrentPage is OverviewPage { IsLoaded: true });
                home = (OverviewPage)returningShell.CurrentPage!;
                var subscriptionList = Find<VerticalStackLayout>(home, "home-subscriptions");
                Expect(subscriptionList is { IsVisible: true, Count: 1 } &&
                    !home.Content!.GetVisualTreeDescendants().OfType<Button>().Any(b => b.AutomationId is "home-subscriptions" or "load-more-subscriptions"),
                    "Home shows one subscription directly without an amount toggle or pager");
                if (Environment.GetEnvironmentVariable("GV_UI_PREVIEWS") == "1")
                {
                    async Task Snapshot(string name)
                    {
                        await Task.Delay(450);
                        var body = ((ContentPage)returningShell.CurrentPage!).Content!;
                        var shot = await body.CaptureAsync() ?? throw new InvalidOperationException("No preview");
                        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
                        await shot.CopyToAsync(file);
                    }
                    window.Width = 1024;
                    window.Height = 850;
                    await returningShell.OpenSectionAsync("capital");
                    await WaitFor(() => returningShell.CurrentPage is CapitalPage { IsLoaded: true });
                    store.SaveSpendingCycle(new(today.Day < 23 ? 23 : 1));
                    store.SaveFixedCostMonth(month.AddMonths(-2), new[] { new FixedCostMonthChange(phone.Id, 0) });
                    store.SaveFixedCostMonth(month.AddMonths(-1), new[] { new FixedCostMonthChange(phone.Id, 59.25m) });
                    store.SetFixedCostPaid(phone.Id, month.AddMonths(-1), true, today.AddDays(-Math.Min(4, today.Day - 1)));
                    store.SetIncomeReceipt(salary, month, store.Profile.IncomeReceipts.Single(), 2200, today.AddDays(-11));
                    await returningShell.OpenSectionAsync("home");
                    await WaitFor(() => returningShell.CurrentPage is OverviewPage { IsLoaded: true });
                    home = (OverviewPage)returningShell.CurrentPage;
                    var recorded = Find<Button>(home, $"home-fixed-paid-{phone.Id:N}");
                    Expect(recorded.Text == L.T("Paid · Edit date") && !home.Content!.GetVisualTreeDescendants().OfType<Button>()
                        .Any(b => b.AutomationId == $"fixed-cost-months-{phone.Id:N}"), "next period’s bill stays off the paid invoice");
                    var scroll = home.Content!.GetVisualTreeDescendants().OfType<ScrollView>()
                        .First(s => s.Orientation == ScrollOrientation.Vertical && s.GetVisualTreeDescendants().Contains(recorded));
                    await Task.Delay(350);
                    await scroll.ScrollToAsync(recorded, ScrollToPosition.Center, false);
                    await Snapshot("current-bills");
                    var workspace = FinanceWorkspaceService.Instance;
                    var sampleCategories = store.Profile.Categories.Take(4).ToArray();
                    workspace.AddImportedTransactions(Enumerable.Range(0, 12).Select(i => new Transaction {
                        Date = today.AddDays(-i), Merchant = new[] { "Corner bakery", "Green market", "Railway", "Coffee house" }[i % 4],
                        AmountChf = 5.75m + (i * 17 % 54), ReviewStatus = ReviewStatus.Approved,
                        Category = sampleCategories[i % sampleCategories.Length]
                    }).ToArray());
                    store.SaveMoneyIn(new(Guid.NewGuid(), null, today.AddDays(-6), 94, MoneyInKind.Repayment, "Shared dinner"), null);
                    await Task.Delay(350);
                    var homeLeft = Find<Label>(home, "monthly-spendable").Text;
                    var forecastPeriod = SpendingPeriod.For(store.Profile, today);
                    if (today.DayNumber - forecastPeriod.Start.DayNumber >= 6 && today < forecastPeriod.End)
                    {
                        var forecastMoney = MonthlySpendingMoney.Build(store, workspace.Transactions,
                            PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements, today, RecurringExpenseStore.Current.Plans);
                        await Check(home, "home-projected-left", forecastMoney.ProjectedLeft(forecastPeriod, today),
                            "Home forecasts the remaining amount after future spending");
                        var homeEye = (IButtonController)Find<Button>(home, "home-amount-visibility");
                        homeEye.SendClicked();
                        try
                        {
                            var projected = Find<Label>(home, "home-projected-left");
                            Expect(projected.Text == IncomeVisibility.Mask && projected.TextColor == FinanceUi.Muted,
                                "hiding the Home balance also hides the forecast amount and its sign");
                        }
                        finally { homeEye.SendClicked(); }
                    }
                    Expect(Find<GraphicsView>(home, "home-chart").HeightRequest < 100, "Home has a compact spending history");
                    var homeScroll = home.Content!.GetVisualTreeDescendants().OfType<ScrollView>()
                        .First(s => s.Orientation == ScrollOrientation.Vertical && s.GetVisualTreeDescendants().Contains(Find<GraphicsView>(home, "home-chart")));
                    await homeScroll.ScrollToAsync(0, 0, false);
                    await Snapshot("home-spending");
                    var addExpense = Find<Button>(home, "home-add-expense");
                    var scanReceipt = Find<Button>(home, "home-scan-receipt");
                    var moneyIn = Find<Button>(home, "home-money-received");
                    Expect(addExpense.Y == moneyIn.Y && addExpense.X + addExpense.Width <= scanReceipt.X &&
                        scanReceipt.X + scanReceipt.Width <= moneyIn.X, "wide Home aligns all three actions in one row");
                    await returningShell.OpenSectionAsync("activity");
                    await WaitFor(() => returningShell.CurrentPage is ActivityPage { IsLoaded: true });
                    var activityLeft = Find<Label>((ActivityPage)returningShell.CurrentPage!, "activity-total").Text;
                    Expect(activityLeft == homeLeft,
                        $"Home and Activity agree after an invoice, subscription, 12 expenses and a repayment ({homeLeft} vs {activityLeft})");
                    await Snapshot("activity");
                    window.Height = 1040;
                    await Task.Delay(300);
                    ((IButtonController)Find<Button>((ActivityPage)returningShell.CurrentPage!, "activity-filters")).SendClicked();
                    ((IButtonController)Find<Button>((ActivityPage)returningShell.CurrentPage!, "activity-advanced")).SendClicked();
                    await Task.Delay(300);
                    await Snapshot("filters");
                    store.SaveItem(null, RecurringItemKind.FixedCost, month, "Cloud storage", 36m, expectedDay: 17,
                        billing: new(month.Month, 2));
                    await returningShell.OpenSectionAsync("subscriptions");
                    await WaitFor(() => returningShell.CurrentPage is SubscriptionsPage { IsLoaded: true });
                    await Snapshot("subscriptions");
                    var coffee = new RecurringExpense { Id = Guid.NewGuid(), OriginalDate = month, First = month,
                        CategoryId = store.Profile.Categories.First().Id, Merchant = "Coffee house", Description = "Coffee",
                        AmountChf = 4.50m, Frequency = ExpenseFrequency.Weekly };
                    RecurringExpenseStore.Current.Change(null, coffee);
                    workspace.AddImportedTransactions(new[] { new Transaction { Id = coffee.Id, Date = month,
                        OriginalSourceRef = coffee.SourceRef(), Merchant = coffee.Merchant, AmountChf = 4.10m, ReviewStatus = ReviewStatus.Approved } });
                    await returningShell.OpenSectionAsync("month");
                    await WaitFor(() => returningShell.CurrentPage is MonthReportPage { IsLoaded: true });
                    await Snapshot("subscription-sheet");
                    var report = (MonthReportPage)returningShell.CurrentPage!;
                    var viewport = Find<ScrollView>(report, "year-sheet-scroll");
                    var table = Find<Grid>(report, "year-worksheet");
                    Expect(table.Width <= viewport.Width + 1 && table.Width > 0, "monthly totals fit inside the scroll viewport");
                    await returningShell.OpenSectionAsync("year");
                    await WaitFor(() => returningShell.CurrentPage?.GetType() == typeof(YearOverviewPage));
                    await Snapshot("subscriptions-year");
                    void CheckYearColumns(string description)
                    {
                        var yearReport = (YearOverviewPage)returningShell.CurrentPage!;
                        var scrollArea = Find<ScrollView>(yearReport, "year-sheet-scroll");
                        var cells = Find<Grid>(yearReport, "year-worksheet");
                        var stride = cells.ColumnDefinitions[0].Width.Value + cells.ColumnSpacing;
                        var visible = (scrollArea.Width + cells.ColumnSpacing) / stride;
                        Expect(Math.Abs(visible - Math.Round(visible)) < .01 &&
                            Math.Abs(scrollArea.ScrollX / stride - Math.Round(scrollArea.ScrollX / stride)) < .02,
                            description);
                    }
                    CheckYearColumns("desktop year report opens on whole months");
                    foreach (var route in new[] { "expenses", "analytics", "payments", "capital" })
                    {
                        await returningShell.OpenSectionAsync(route);
                        await WaitFor(() => returningShell.CurrentPage is ContentPage { IsLoaded: true });
                        await Snapshot(route);
                    }
                    window.Width = 392;
                    window.Height = 850;
                    await Task.Delay(350);
                    foreach (var route in new[] { "home", "activity", "expenses", "analytics", "month", "year", "subscriptions", "capital" })
                    {
                        await returningShell.OpenSectionAsync(route);
                        await WaitFor(() => returningShell.CurrentPage is ContentPage { IsLoaded: true });
                        await Snapshot("compact-" + route);
                        var current = (ContentPage)returningShell.CurrentPage!;
                        if (route == "home")
                        {
                            var firstAction = Find<Button>(current, "home-add-expense");
                            var secondAction = Find<Button>(current, "home-scan-receipt");
                            var lastAction = Find<Button>(current, "home-money-received");
                            Expect(firstAction.Y == secondAction.Y && firstAction.X + firstAction.Width <= secondAction.X &&
                                lastAction.Y >= firstAction.Y + firstAction.Height && lastAction.Width >= firstAction.Width + secondAction.Width - 1,
                                "compact Home uses two actions and a full-width second row");
                        }
                        if (route == "year") CheckYearColumns("compact year report opens on one whole month");
                        if (route == "month")
                            Expect(Find<Grid>(current, "year-worksheet").Width <= Find<ScrollView>(current, "year-sheet-scroll").Width + 1,
                                "compact month report fits its viewport");
                        if (route == "expenses")
                        {
                            var picker = Find<Picker>(current, "expense-history-month");
                            Expect(picker.SelectedIndex >= 0 && picker.Width > 0 && picker.Width < current.Width,
                                "the expense month picker remains visible between the arrows");
                        }
                        var tabs = current.Content!.GetVisualTreeDescendants().OfType<Button>()
                            .Where(b => b.AutomationId?.StartsWith("nav-") == true).ToArray();
                        Expect(tabs.Length == 5 && tabs.All(b => b.Width > 0 && b.X + b.Width <= current.Width + 1 && b.Height >= 48),
                            $"Compact {route} keeps all five navigation targets in bounds ({current.Width:N0})");
                    }
                    foreach (var (language, route) in new[]
                    {
                        ("de", "home"), ("de", "activity"), ("de", "analytics"),
                        ("de", "expenses"), ("de", "subscriptions"), ("it", "subscriptions")
                    })
                    {
                        L.Apply(L.Current with { Language = language });
                        await returningShell.OpenSectionAsync(route);
                        await WaitFor(() => returningShell.CurrentPage is ContentPage { IsLoaded: true });
                        await Snapshot("compact-" + route + "-" + language);
                    }
                    L.Apply(L.Current with { Language = "en" });
                    await returningShell.OpenSectionAsync("capital");
                    await WaitFor(() => returningShell.CurrentPage is CapitalPage { IsLoaded: true });
                    window.Width = 1280;
                    await Task.Delay(350);
                    await Snapshot("wide-capital");
                    var wideCapital = (CapitalPage)returningShell.CurrentPage!;
                    var tab = Find<Button>(wideCapital, "nav-capital");
                    Expect(tab.Height >= 44 && !Find<Label>(wideCapital, "page-title").IsVisible &&
                        wideCapital.Content!.GetVisualTreeDescendants().OfType<Button>().Count(b => b.AutomationId == "nav-capital") == 1,
                        "resizing back to desktop restores one header navigation bar");
                    var mainRow = Find<Button>(wideCapital, "capital-main-account");
                    Expect(SemanticProperties.GetDescription(mainRow)?.Contains(L.Money(35)) == true,
                        "main account row announces its own balance");
                }
                await returningShell.OpenSectionAsync("subscriptions");
                await WaitFor(() => returningShell.CurrentPage is SubscriptionsPage { IsLoaded: true });
                for (var n = 1; n <= 5; n++)
                    store.SaveItem(null, RecurringItemKind.FixedCost, month, $"Annual {n}", 24m, expectedDay: 15,
                        billing: new(month.AddMonths(3).Month));
                var renewal = month.AddMonths(4).AddDays(14);
                store.SaveItem(null, RecurringItemKind.FixedCost, month, "Renewal with notice", 60m, expectedDay: 15,
                    billing: new(renewal.Month, renewal.DayNumber - today.DayNumber - 2));
                var activeCount = store.Profile.Items.Count(i => i.IsSubscription && i.At(today) is { Active: true });
                await returningShell.OpenSectionAsync("home");
                await WaitFor(() => returningShell.CurrentPage is OverviewPage { IsLoaded: true });
                home = (OverviewPage)returningShell.CurrentPage!;
                var list = Find<VerticalStackLayout>(home, "home-subscriptions");
                var moreSubscriptions = Find<Button>(home, "load-more-subscriptions");
                Expect(list.Count == 5 && moreSubscriptions.IsVisible, "Home lists five active plans including off-cycle annual subscriptions");
                Expect(list.GetVisualTreeDescendants().OfType<Label>().Any(label => label.Text.Contains("Renewal with notice")),
                    "a cancellation deadline this week remains visible before Load more");
                var firstPlan = list.Children[0];
                ((IButtonController)moreSubscriptions).SendClicked();
                Expect(list.Count == activeCount && list.Children[0] == firstPlan && !moreSubscriptions.IsVisible,
                    "Load more appends the remaining subscriptions and leaves the first plan in place");
                var orderTotal = new Entry { Text = L.Input(15.50m) };
                var orderEditor = new ExpenseItemsEditor(orderTotal, null, true, new Entry { Text = "Kitchen" }, null, () => Task.FromResult<Category?>(null));
                var order = ReceiptOcrParserService.Instance.BuildSuggestion("Kitchen\nSoup CHF 12.00\nService fee CHF 1.00\nDelivery fee CHF 2.50\nTotal paid CHF 15.50", "");
                orderEditor.ApplyReceipt(order, "Kitchen", today);
                Expect(orderEditor.Read(15.50m).Single().AmountChf == 12 && orderEditor.Fees == new OrderFees(1, 2.50m),
                    "reviewing a delivery shows editable service and delivery fees outside the products");
                var feeEntry = orderEditor.GetVisualTreeDescendants().OfType<Entry>().Single(e => e.AutomationId == "delivery-fee");
                feeEntry.Text = "";
                orderTotal.Text = L.Input(13m);
                Expect(orderEditor.Read(13m).Single().AmountChf == 12 && orderEditor.Fees == new OrderFees(1, 0),
                    "clearing a delivery fee preserves the service charge and food price");
            }
            catch (Exception ex) { results.Add("FAIL " + ex); }
            finally {
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "capital-checks.txt"), results);
                Quit();
            }
        };
        return window;
    }
}
