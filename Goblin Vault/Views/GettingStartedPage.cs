using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed record GuideStep(string Title, string Prompt, Func<VaultPage> Page, string Target, string? Fallback = null, string? FallbackPrompt = null);

internal sealed class GettingStartedPage : VaultPage
{
    private static readonly GuideStep[] Steps = [
        new("Your main account", "Edit an account in Capital to choose its color and icon. Follow that color in the chart, Activity and expenses. Open Account activity to check entries against your bank statement.", () => new CapitalPage(), "capital-main-account"),
        new("What can I spend?", "The line shows your remaining spending money. Tap it to check a day. The forecast shows what you’d have left at the end of the period if you keep spending at this pace. A negative amount means a shortfall.", () => new OverviewPage(), "home-calculation", "home-spending-card",
            "Home is waiting for your first salary deposit. Once you confirm it, this card shows what you can spend."),
        new("Set up your income", "Add your monthly pay and usual payday. Leave the day blank to use your first confirmed payday for salary periods. Skip this step if you have no monthly pay.", () => new IncomeSettingsPage(), "add-usual-income"),
        new("Choose when your month starts", "Choose calendar months, a fixed day or a confirmed salary. For irregular pay, try calendar months with the main account balance included. Apply from sets the first date affected.", () => new SpendingPeriodPage(), "cycle-mode"),
        new("Add monthly costs", "Under Plans → Fixed costs, choose the due month. Turn on previous-month billing if the invoice covers the month before.", () => new PlannedCostsPage(), "add-usual-cost"),
        new("Track a subscription", "Add monthly or yearly subscriptions in Plans. Use Move an existing fixed cost to keep its history. Home shows five active subscriptions at a time. Tap Load more for the rest.", () => new SubscriptionsPage(), "add-subscription"),
        new("Review your bills", "Home shows this period’s bills and any earlier unpaid ones. Open Other months to edit each invoice separately.", () => new OverviewPage(), "fixed-cost-months-*", "manage-fixed-costs",
            "To record an early payment, open Manage fixed costs, choose Pay a bill by due month and enter the actual payment date."),
        new("When your salary arrives", "Choose the payroll month and enter the amount and bank date. If your salary starts a period, check the month it funds before confirming.", () => new OverviewPage(), "income-deposit-*", "income-deposits-title",
            "Monthly pay appears here once set up. For occasional jobs, use Add money received → Earnings on Home."),
        new("Log a purchase", "Tap Add expense. Choose the paying account and a category for each item. Use Product group to compare similar items while keeping their receipt names and prices.", () => new OverviewPage(), "home-add-expense"),
        new("Activity", "Activity opens on the same period as Home. Use the arrows to move between periods or tap the month to switch to calendar months. Filters lets you set From and Until. Clear filters returns to the current period.", () => new ActivityPage(), "activity-range"),
        new("Find a transaction", "Use the tabs above the chart to switch views. Scroll them sideways if needed. Search or filter below the chart to see matching cash flow.", () => new ActivityPage(), "activity-filters"),
        new("Explore spending by category", "In Analytics → Spending, tap a slice to see its purchases. Switch between categories and shops, or group similar products below the chart.", () => new ProductSpendingPage(), "expense-category-chart"),
        new("Money received", "Choose Earnings for each job or separate bonus. Enter the account, amount and date. This keeps the same period open. For a repayment, link the original purchase.", () => new OverviewPage(), "home-money-received"),
        new("Owed to me", "Under Activity → Owed to me, add each person’s share or link it from a purchase. Record repayments as they arrive.", () => new SharesPage(), "add-owed-share"),
        new("Scan a receipt", "Check products, fees and rounding against the total paid. For deliveries, enter service and delivery fees separately. Under Settings → Account you can share scanner feedback and see weekly correction rates.", () => new OverviewPage(), "home-scan-receipt"),
        new("Plan a repeat purchase", "Under Plans → Repeats, add a purchase and choose Custom to repeat it on specific weekdays. When it comes due, confirm the amount you paid.", () => new RecurringExpensesPage(), "add-recurring-expense"),
        new("Prepare for a future bill", "Add a bill and choose its reserve account. Each time you transfer money, tap Set money aside. Mark paid when the bill arrives to use the reserve and charge any remainder to the paying account.", () => new PaymentsPage(), "add-upcoming-payment"),
        new("Save for a goal", "Under Plans → Goals, choose a goal, then reserve money in its account or move it to savings. An internal transfer keeps total capital the same.", () => new SavingsPage(), "add-savings-goal"),
        new("Compare your months", "Analytics → Month and Year separate fixed costs, subscriptions and recurring expenses. Tap an invoice amount to adjust it. A logged purchase replaces the planned amount for that occurrence.", () => new YearOverviewPage(), "year-month-picker"),
        new("Add investments you already own", "Choose Investment account for holdings kept with a broker or metals provider. Add its cash and opening holdings, and filter the instrument search by category. For gold held with the provider, enter its fine weight in grams or troy ounces.", () => new CapitalPage(), "capital-add-account"),
        new("Review your investments", "Refresh your investment account to update prices. Open a holding for its chart or to record a full or partial sale, including the proceeds and fees.", () => new CapitalPage(), "guide-investment-account", "capital-add-account",
            "After you add an investment account, open it to refresh prices. Tap a holding to explore its price history."),
        new("Physical assets", "Use Capital → Assets to record cash, metals or a collectible. Enter its value, or weigh a precious metal and use its spot price.", () => new AssetsPage(), "capital-add-physical-asset"),
        new("Refresh total capital", "Tap Refresh beside Total capital to update investment prices and metals valued at spot. Cash and manually valued assets use your saved amounts. Tap a slice below to open its account or asset.", () => new CapitalPage(), "capital-refresh"),
        new("Set a spending budget", "Open an everyday account in Capital and add a period budget. Choose its categories and limit. Use Allocated to see how you split your budgets and Spent to see where your purchases went. Home shows what is left.", () => new CapitalPage(), "guide-everyday-account"),
#if WINDOWS
        new("PC approval", "On Windows, send your PC approval code to the beta organizer once per device and account. Personal vaults work without approval.", () => new AccountPage(), "copy-pc-approval"),
#endif
        new("Share account", "Copy your Vault ID in Settings → Account. In Capital, choose Share account and paste the other tester’s ID. Once accepted, a small group icon marks the account. Both can edit entries. Choose Account appearance on a joined account to set your own color and icon.", () => new AccountPage(), "account-public-id"),
        new("Notifications", "Tap the bell and choose Updates. Tap anywhere on a card to read the full release notes. You can also search messages, view pictures and respond to invitations. Mark all as read applies to the whole inbox.", () => new OverviewPage(), "inbox-bell"),
        new(Community.AlertHeading, Community.AlertGuide, () => new NotificationSettingsPage(), "push-invites"),
#if ANDROID
        new("About", !PlayUpdates.Enabled && OperatingSystem.IsAndroidVersionAtLeast(28)
            ? "Check your version in Settings → About. When you receive the Google Play test link, join the test and tap Update in Play. Keep Goblin Vault installed."
            : "Settings → About shows your installed version and release notes. You can also read what changed under the bell → Updates.", () => new AboutPage(), "about-version"),
#else
        new("About", "Settings → About shows your installed version and release notes. You can also read what changed under the bell → Updates.", () => new AboutPage(), "about-version"),
#endif
    ];

    private readonly Page _owner;
    private GuideStep[] _tour = Steps;

    private GettingStartedPage(Page owner)
    {
        _owner = owner;
        Prepare(this, L.T("Getting started"));
        var body = Body();
        body.MaximumWidthRequest = 660;
        var mascot = new Image { Source = "goblin_vault_logo.png", HeightRequest = 68, WidthRequest = 68, HorizontalOptions = LayoutOptions.Start };
        AutomationProperties.SetIsInAccessibleTree(mascot, false);
        var title = Text(L.T("Take a tour of your vault"), 28, Colors.White, true);
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        var introduction = L.T("Tap the highlighted control to try it. You can scroll, open a form and cancel or save it. Choose Skip step to move on.");
        var intro = BalanceCard(mascot, title, Text(introduction, 16, Colors.White));
        body.Add(intro);
        var start = Button(L.T("Start walkthrough"), () => {
            var pattern = PersonalFinances.Instance.Profile.SpendingCycle.Pattern;
            var targets = new List<string>();
            if (pattern is IncomePattern.Monthly or IncomePattern.Mixed)
                targets.AddRange(["add-usual-income", "cycle-mode", "income-deposit-*"]);
            if (pattern is IncomePattern.WeeklyOrFortnightly or IncomePattern.Irregular or IncomePattern.Mixed)
                targets.Add("home-money-received");
            targets.AddRange(["home-add-expense", "capital-main-account", "home-calculation"]);
            _tour = targets.Select(id => Steps.First(s => s.Target == id)).ToArray();
            return Show(0);
        }, true);
        start.AutomationId = "guide-start";
        body.Add(start);
        body.Add(Text(L.T("Jump to a topic"), 17, bold: true));
        Topic("Your monthly money", AppIcons.Income, "home-calculation");
        Topic("Everyday purchases", AppIcons.Expenses, "home-add-expense");
        Topic("Activity and analytics", AppIcons.Year, "activity-range");
        Topic("Planning ahead", AppIcons.Month, "add-upcoming-payment");
        Topic("Capital and investments", AppIcons.Bank, "capital-main-account");
#if WINDOWS
        Topic("Sharing and notifications", AppIcons.Bell, "copy-pc-approval");
#else
        Topic("Sharing and notifications", AppIcons.Bell, "account-public-id");
#endif
        body.Add(Button(L.T("Skip guide"), Close));
        SetSurface(Scroll(body));

        void Topic(string label, string icon, string firstTarget)
        {
            var first = Array.FindIndex(Steps, step => step.Target == firstTarget);
            var link = Button(L.T(label), () => { _tour = Steps; return Show(first); });
            link.ImageSource = AppIcons.Source(icon, Green);
            link.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 10);
            body.Add(link);
        }
    }

    internal static void OfferTopic(VerticalStackLayout body, string target)
    {
        var key = "topic-intro-" + AccountData.UserId + "-" + target;
        if (Preferences.Get(key, false)) return;
        var step = Steps.Single(s => s.Target == target);
        var tip = Stack();
        tip.Add(Info(Text(L.T(step.Title), 16, bold: true), L.T(step.Prompt)));
        var dismiss = Button(L.T("Got it"), () => {
            Preferences.Set(key, true);
            tip.IsVisible = false;
            return Task.CompletedTask;
        });
        dismiss.HorizontalOptions = LayoutOptions.Start;
        tip.Add(dismiss);
        body.Add(tip);
    }

    private bool _navigating;

    private async Task Show(int index)
    {
        if (_navigating) return;
        _navigating = true;
        try
        {
            var step = _tour[index];
            var page = step.Page();
            Func<Task> next = index + 1 == _tour.Length ? Close : () => Show(index + 1);
            if (page is SpendingPeriodPage period) period.ContinueGuide = next;
            var screen = page.Content!;
            page.Content = null;
            page.Content = new GuideSpotlight(page, screen, step, index, _tour.Length,
                () => Navigation.PopAsync(false), next, Close);
            await Navigation.PushAsync(page, false);
        }
        finally { _navigating = false; }
    }

    private async Task Close()
    {
        if (_navigating || Parent is not NavigationPage tour) return;
        _navigating = true;
        try
        {
            if (tour.CurrentPage != this) await tour.PopToRootAsync(false);
            if (_owner.Navigation.ModalStack.LastOrDefault() == tour)
                await _owner.Navigation.PopModalAsync(false);
        }
        finally { _navigating = false; }
    }

    public static async Task Open(Page owner)
    {
        if (owner.Navigation.ModalStack.OfType<NavigationPage>().Any(nav => nav.RootPage is GettingStartedPage)) return;
        var store = PersonalFinances.Instance;
        await owner.Navigation.PushModalAsync(new NavigationPage(new GettingStartedPage(owner)));
        store.MarkGuideSeen();
    }

    internal static async Task OfferIfNew(Page owner)
    {
        if (ShouldOffer() && owner.Navigation.ModalStack.Count == 0) await Open(owner);
    }

    internal static bool ShouldOffer()
    {
        var profile = PersonalFinances.Instance.Profile;
        return !profile.SeenGettingStarted && profile.Items.Count == 0 && profile.MainAccount is not null && profile.FundAccounts.Count == 0 && profile.PhysicalAssets.Count == 0
            && profile.IncomeReceipts.Count == 0 && profile.IncomingPayments.Count == 0 && profile.OwedShares.Count == 0 && profile.HistoricalSavings.Count == 0 && FinanceWorkspaceService.Instance.Transactions.Count == 0
            && PaymentPlanService.Instance.Book.Plans.Count == 0 && PaymentPlanService.Instance.Book.History.Count == 0 && SavingsGoalService.Instance.Goals.Count == 0;
    }
}
