using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed record GuideStep(string Title, string Prompt, Func<VaultPage> Page, string Target, string? Fallback = null, string? FallbackPrompt = null);

internal sealed class GettingStartedPage : VaultPage
{
    private static readonly GuideStep[] Steps = [
        new("What can I spend?", "Home shows what is left for this spending period after confirmed income, purchases and reserved costs. You can open the calculation here.", () => new OverviewPage(), "home-calculation", "home-spending-card",
            "Home is waiting for your first salary deposit. Once you confirm it, this card shows what you can spend."),
        new("Set up your income", "Add your usual salary and expected payday. If one paycheque is different, adjust that month on Home.", () => new IncomeSettingsPage(), "add-usual-income"),
        new("Choose when your month starts", "Open Spending period to use calendar months, a fixed day or the day your salary arrives.", () => new SettingsDirectoryPage(), "settings-spending-period"),
        new("Add monthly costs", "Choose the paying account and first billing month. On Home, tap Mark paid and enter the bank date. Tap Paid to correct it. Under Other months you can edit each charge separately.", () => new FixedCostSettingsPage(), "add-usual-cost"),
        new("When your salary arrives", "Open the deposit to check its amount and bank date. Confirm it once the money arrives.", () => new OverviewPage(), "income-deposit-*", "income-deposits-title",
            "This is where you confirm a deposit. Once you add an income for this month, its confirmation button appears here."),
        new("Log a purchase", "Tap Add expense. Choose the paying account and a category for each item. Use Product group to compare similar items while keeping their receipt names and prices.", () => new OverviewPage(), "home-add-expense"),
        new("Explore spending by category", "Touch a slice to highlight it, then release to open its purchases. The colored labels on expenses show the paying account and any matching budgets.", () => new ExpensesPage(), "pie-entry-0", "expense-category-chart",
            "After you log a purchase, tap its category in this chart to see the items and amounts behind it."),
        new("Money received", "Record a gift or repayment here and choose the account it reached. For a shared bill, open the original expense and tap Record a repayment. Find and edit incoming payments in Expenses.", () => new OverviewPage(), "home-money-received"),
        new("Scan a receipt", "Check the products, prices and rounding before saving. In Settings → Account you can choose whether to share scanner feedback and see weekly correction rates. This device remembers your choice across updates.", () => new OverviewPage(), "home-scan-receipt"),
        new("Plan a repeat purchase", "In Recurring expenses, add a purchase and choose Custom to repeat it on specific weekdays. When it comes due, confirm the amount you paid.", () => new RecurringExpensesPage(), "add-recurring-expense"),
        new("Prepare for a future bill", "Add a bill and choose its reserve account. Each time you transfer money, tap Set money aside. Mark paid when the bill arrives to use the reserve and charge any remainder to the paying account.", () => new PaymentsPage(), "add-upcoming-payment"),
        new("See what is in the bank", "Enter the balance from your bank statement and choose start or end of day. A closing balance already includes that day's activity. In Capital you can also delete a mistaken transfer, including one in the archive.", () => new CapitalPage(), "add-main-account", "capital-main-account",
            "Open your main account to see its balance across months. Home shows what is left to spend in the current period."),
        new("Save for a goal", "Give a goal a target amount. Add a date if you want a monthly saving amount. Ongoing investments can be tracked in Capital.", () => new SavingsPage(), "add-savings-goal"),
        new("Compare your months", "Compare closing amounts across spending periods. Tap a fixed-cost amount and choose Delete this occurrence to remove a single charge. Tap the payment status to record or correct its date.", () => new YearOverviewPage(), "year-layout-mode"),
        new("Add investments you already own", "Choose Investment account for holdings kept with a broker or metals provider. Add its cash and opening holdings, and filter the instrument search by category. For gold held with the provider, enter its fine weight in grams or troy ounces.", () => new CapitalPage(), "capital-add-account"),
        new("Review your investments", "Open your investment account and tap Refresh beside its value to check linked prices. Tap a holding for its price chart. Choose a period below the chart or switch to candlesticks when available.", () => new CapitalPage(), "guide-investment-account", "capital-add-account",
            "After you add an investment account, open it to refresh prices. Tap a holding to explore its price history."),
        new("Physical assets", "Add cash you keep at home, metals or a collectible here. Enter its value, or weigh a precious metal in grams and use its spot price. The value counts toward Capital.", () => new CapitalPage(), "capital-add-physical-asset"),
        new("Refresh total capital", "Tap Refresh beside Total capital to update investment prices and metals valued at spot. Cash and manually valued assets use your saved amounts. Tap a slice below to open its account or asset.", () => new CapitalPage(), "capital-refresh"),
        new("Set a spending budget", "Open an everyday account in Capital and add a period budget. Choose its categories and limit. Use Allocated to see how you split your budgets and Spent to see where your purchases went. Home shows what is left.", () => new CapitalPage(), "guide-everyday-account", "add-main-account",
            "Start with an everyday account. You can add category budgets from its account screen whenever you want them.")
    ];

    private readonly Page _owner;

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
        var introduction = AccountData.Generation is not null && !PersonalFinances.Instance.Profile.SeenGettingStarted
            ? L.T("Your vault has been reset. You’re still signed in. Start here to set up your accounts again.")
            : L.T("Tap the highlighted control to try it. You can scroll, open a form and cancel or save it. Choose Skip step to move on.");
        var intro = Card(mascot, title, Text(introduction, 16, Colors.White));
        intro.BackgroundColor = Pine; intro.Stroke = Pine;
        body.Add(intro);
        var start = Button(L.T("Start walkthrough"), () => Show(0), true);
        start.AutomationId = "guide-start";
        body.Add(start);
        body.Add(Text(L.T("Jump to a topic"), 17, bold: true));
        Topic("Your monthly money", AppIcons.Income, "home-calculation");
        Topic("Everyday purchases", AppIcons.Expenses, "home-add-expense");
        Topic("Planning ahead", AppIcons.Month, "add-upcoming-payment");
        Topic("Capital and investments", AppIcons.Bank, "capital-add-account");
        body.Add(Button(L.T("Skip guide"), Close));
        SetSurface(Scroll(body));

        void Topic(string label, string icon, string firstTarget)
        {
            var first = Array.FindIndex(Steps, step => step.Target == firstTarget);
            var link = Button(L.T(label), () => Show(first));
            link.ImageSource = AppIcons.Source(icon, Green);
            link.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 10);
            body.Add(link);
        }
    }

    private bool _navigating;

    private async Task Show(int index)
    {
        if (_navigating) return;
        _navigating = true;
        try
        {
            var step = Steps[index];
            var page = step.Page();
            var screen = page.Content!;
            page.Content = null;
            page.Content = new GuideSpotlight(page, screen, step, index, Steps.Length,
                () => Navigation.PopAsync(false), index + 1 == Steps.Length ? Close : () => Show(index + 1), Close);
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
        return !profile.SeenGettingStarted && profile.Items.Count == 0 && profile.MainAccount is null && profile.FundAccounts.Count == 0 && profile.PhysicalAssets.Count == 0
            && profile.IncomeReceipts.Count == 0 && profile.IncomingPayments.Count == 0 && profile.HistoricalSavings.Count == 0 && FinanceWorkspaceService.Instance.Transactions.Count == 0
            && PaymentPlanService.Instance.Book.Plans.Count == 0 && PaymentPlanService.Instance.Book.History.Count == 0 && SavingsGoalService.Instance.Goals.Count == 0;
    }
}
