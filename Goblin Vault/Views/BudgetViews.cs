using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class BudgetViews
{
    // A copied period budget keeps its color when its name is reused.
    internal static Color Tint(string name)
    {
        uint hash = 2166136261;
        foreach (var c in name.Trim().ToUpperInvariant()) hash = unchecked((hash ^ c) * 16777619);
        return Color.FromHsla((hash % 360) / 360f, .55f, .36f);
    }
    private static PeriodBudgets Current(FinanceProfile profile)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var transactions = FinanceWorkspaceService.Instance.Transactions;
        var schedules = RecurringExpenseStore.Current.Plans;
        var money = MonthlySpendingMoney.Build(profile, transactions, PaymentPlanService.Instance.Book,
            SavingsGoalService.Instance.Movements, today, schedules);
        return new(SpendingPeriod.For(profile, today), money, profile, transactions, schedules, today);
    }

    public static void ForAccount(ContentPage page, VerticalStackLayout body, Guid? account, Action refresh)
    {
        var store = PersonalFinances.Instance;
        var ledger = Current(store.Profile);
        var usage = ledger.Usage(store.Profile.Budgets).Where(b => b.Budget.AccountId == account).ToArray();
        body.Add(Button(L.T("Add period budget"), () => Edit(page, account, ledger.Month, null, refresh)));
        var previous = store.Profile.Budgets.Where(b => b.AccountId == account && b.Month < ledger.Month).MaxBy(b => b.Month);
        if (previous != null)
        {
            var taken = usage.SelectMany(b => b.Budget.Categories).ToHashSet();
            var available = store.Profile.Categories.Where(c => c.IsActive && !taken.Contains(c.Id)).Select(c => c.Id).ToHashSet();
            foreach (var last in store.Profile.Budgets.Where(b => b.Month == previous.Month && b.AccountId == account && b.Categories.Any(available.Contains)))
                body.Add(Button(L.F($"Use {last.Name} again"), () => Edit(page, account, ledger.Month, null, refresh,last)));
        }
        if (usage.Length == 0)
        {
            var spending = ledger.Charges.Where(c => !c.Planned && c.AccountId == account).Sum(c => c.Purchase.Amount);
            if (spending != 0) body.Add(Text(L.F($"{L.Money(spending)} spent this period"), 15));
            return;
        }
        body.Add(Text(L.Month(ledger.Month), 18, bold:true));
        var totals = usage.Select(b => new PieEntry(b.Budget.Name, b.Spent, Tint: Tint(b.Budget.Name))).ToList();
        var other = ledger.Charges.Where(c => c.AccountId == account && !c.Planned && !usage.Any(b => PeriodBudgets.Matches(b.Budget,c))).Sum(c => c.Purchase.Amount);
        if (other != 0) totals.Add(new(L.T("Outside budgets"), other, Tint: Muted));
        var chart = Stack();
        var allocated = Button(L.T("Allocated"));
        var spent = Button(L.T("Spent"));
        allocated.Clicked += (_, _) => ShowChart(true);
        spent.Clicked += (_, _) => ShowChart(false);
        allocated.AutomationId = "budget-chart-allocated"; spent.AutomationId = "budget-chart-spent";
        var modes = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 4 };
        modes.Add(allocated); modes.Add(spent, 1);
        void ShowChart(bool showAllocation)
        {
            foreach (var button in new[] { allocated, spent }) {
                bool active = (button == allocated) == showAllocation;
                button.BackgroundColor = active ? Pine : Colors.White;
                button.TextColor = active ? Colors.White : Green;
                SemanticProperties.SetDescription(button, active ? button.Text + " · " + L.T("Selected") : button.Text);
            }
            var groups = showAllocation ? usage.Select(b => new PieEntry(b.Budget.Name, b.Funded, Tint: Tint(b.Budget.Name))).ToList() : totals;
            chart.Clear();
            chart.Add(SpendingPie.ChartAmounts(groups,
                L.T(showAllocation ? "Budget allocation" : "Spending by budget"),
                L.T(showAllocation ? "No period funds allocated yet." : "No spending on this account this period.")));
        }
        ShowChart(true);
        body.Add(Stack(modes, chart));
        foreach (var row in usage)
            body.Add(Card(Summary(row), Button(L.T("Edit budget"), () => Edit(page, account, ledger.Month, row.Budget, refresh))));
    }

    private static View Summary(BudgetUsage row, bool showName = true)
    {
        var view = Stack();
        if (showName) view.Add(Text(row.Budget.Name,18,bold:true));
        view.Add(Text(L.F($"{L.Money(row.Remaining)} left"), 24, row.Remaining < 0 ? Colors.DarkRed : Green, true));
        view.Add(Text(L.F($"{L.Money(row.Spent)} spent of {L.Money(row.Funded)}"), 14));
        if (row.Upcoming > 0) view.Add(Text(L.F($"{L.Money(row.Upcoming)} reserved for recurring purchases"), 14, Muted));
        if (row.Funded < row.Budget.Limit) view.Add(Text(L.F($"Period funds cover {L.Money(row.Funded)} of your {L.Money(row.Budget.Limit)} target."), 14, Muted));
        return view;
    }

    public static View Switcher(PeriodBudgets ledger, FinanceProfile profile, Guid? selectedId, Action<Guid?> select)
    {
        var budgets = ledger.Usage(profile.Budgets);
        var index = budgets.FindIndex(b => b.Budget.Id == selectedId) + 1;
        void Move(int step)
        {
            var next = (index + step + budgets.Count + 1) % (budgets.Count + 1);
            select(next == 0 ? null : budgets[next - 1].Budget.Id);
        }
        var title = index == 0 ? L.T("All spending") : budgets[index - 1].Budget.Name;
        var header = new Grid { ColumnDefinitions = { new(48), new(GridLength.Star), new(48) }, ColumnSpacing = 8 };
        var label = Text(title, 18, bold:true); label.HorizontalTextAlignment = TextAlignment.Center; label.VerticalOptions = LayoutOptions.Center;
        var prev = Button("‹", () => { Move(-1); return Task.CompletedTask; });
        var next = Button("›", () => { Move(1); return Task.CompletedTask; });
        SemanticProperties.SetDescription(prev, L.T("Previous budget")); SemanticProperties.SetDescription(next, L.T("Next budget"));
        header.Add(prev); header.Add(label,1); header.Add(next,2);
        var content = Stack(header);
        if (index > 0)
        {
            var b = budgets[index - 1];
            content.Add(Text(profile.FundAccounts.FirstOrDefault(a => a.Id == b.Budget.AccountId)?.Name ?? profile.MainAccount?.Name ?? L.T("Everyday spending"), 14, Muted));
            content.Add(Summary(b,showName:false));
        }
        foreach (var (direction, delta) in new[] { (SwipeDirection.Left, 1), (SwipeDirection.Right,-1) })
        {
            var swipe = new SwipeGestureRecognizer { Direction = direction };
            swipe.Swiped += (_,_) => Move(delta); content.GestureRecognizers.Add(swipe);
        }
        return Card(content);
    }

    private static async Task Edit(ContentPage owner, Guid? account, DateOnly month, PeriodBudget? existing, Action refresh, PeriodBudget? template = null)
    {
        var store = PersonalFinances.Instance;
        var user = AccountData.UserId;
        var page = new FinanceFormPage(L.T(existing is null ? "Add period budget" : "Edit budget"));
        GettingStartedPage.OfferTopic(page.Form, "guide-everyday-account");
        var preset = existing ?? template;
        var name = Entry(L.T("Budget name"), preset?.Name);
        var limit = Entry("0.00", preset is null ? "" : Amount(preset.Limit), true);
        page.Form.Add(Text(L.Month(month), 18, bold:true));
        page.Form.Add(Field(L.T("Budget name"), name)); page.Form.Add(Field(L.T("Period limit"), limit));
        page.Form.Add(Text(L.T("Include purchases in these categories"), 15, bold:true));
        var taken = store.Profile.Budgets.Where(b => b.Month == month && b.AccountId == account && b.Id != existing?.Id)
            .SelectMany(b => b.Categories).ToHashSet();
        var choices = new Dictionary<Guid,CheckBox>();
        var ledger = Current(store.Profile);
        var available = Text("",14,Muted);
        page.Form.Add(available);
        void ShowLimit()
        {
            var candidate = new PeriodBudget(existing?.Id ?? Guid.Empty,account,month,"",0,
                choices.Where(x => x.Value.IsChecked).Select(x => x.Key).ToArray());
            available.Text = L.F($"Available for this budget · {L.Money(ledger.Maximum(candidate,store.Profile.Budgets))}");
        }
        foreach (var cat in store.Profile.Categories.Where(c => !taken.Contains(c.Id) && (c.IsActive || existing?.Categories.Contains(c.Id) == true)))
        {
            var box = new CheckBox { IsChecked = preset?.Categories.Contains(cat.Id) == true };
            SemanticProperties.SetDescription(box, cat.DisplayName);
            var label = Text(cat.DisplayName); label.VerticalOptions = LayoutOptions.Center;
            var tap = new TapGestureRecognizer(); tap.Tapped += (_,_) => box.IsChecked = !box.IsChecked; label.GestureRecognizers.Add(tap);
            box.CheckedChanged += (_,_) => ShowLimit();
            choices.Add(cat.Id,box); page.Form.Add(new HorizontalStackLayout { Children = { box, label } });
        }
        ShowLimit();
        void CheckCurrent()
        {
            if (user != AccountData.UserId || existing != null && !ReferenceEquals(existing,store.Profile.Budgets.SingleOrDefault(b => b.Id == existing.Id)))
                throw new InvalidOperationException(L.T("Reopen this budget to see the latest changes."));
        }
        page.Finish(async () => {
            CheckCurrent();
            var budget = new PeriodBudget(existing?.Id ?? Guid.NewGuid(), account, month, name.Text?.Trim() ?? "",
                ReadMoney(limit, "budget", false), choices.Where(c => c.Value.IsChecked).Select(c => c.Key).ToArray());
            store.SaveBudget(budget, Current(store.Profile));
            await page.Navigation.PopModalAsync(); refresh();
        });
        if (existing != null) page.Form.Add(Button(L.T("Remove budget"), async () => {
            if (!await page.DisplayAlertAsync(L.T("Remove budget"), existing.Name, L.T("Remove"), L.T("Cancel"))) return;
            CheckCurrent(); store.RemoveBudget(existing.Id); await page.Navigation.PopModalAsync(); refresh();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(page));
    }
}
