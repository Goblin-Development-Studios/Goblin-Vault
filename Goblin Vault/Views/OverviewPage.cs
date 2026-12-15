using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Views;

public sealed partial class OverviewPage : FinancePage
{
    private DateOnly? _depositMonth;
    private bool _breakdownOpen;
    private Guid? _selectedBudget;
    protected override string SectionRoute => "home";
    public OverviewPage()
    {
        Prepare(this, L.T("Home"));
        RefreshOnLedgerChanges(this, () => RenderIfChanged(Render));
    }
    protected override void OnAppearing() { base.OnAppearing(); RenderIfChanged(Render); }
    private void Render()
    {
        Prepare(this, L.T("Home"));
        var workspace = FinanceWorkspaceService.Instance;
        var paymentService = PaymentPlanService.Instance;
        paymentService.EnsureExpenseRecords(workspace);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var profile = PersonalFinances.Instance;
        var period = SpendingPeriod.For(profile.Profile, today);
        // Past checklist blanks from older versions do not establish an outstanding debt.
        if (profile.Error.Length == 0 && profile.Profile.FixedCostCarryFrom == null && profile.Profile.Items.Any(i => i.Kind == RecurringItemKind.FixedCost))
            profile.SetFixedCostCarryFrom(period.Start);
        var (money, history) = MonthlySpendingMoney.WithHistory(profile.Profile, workspace.Transactions, paymentService.Book, SavingsGoalService.Instance.Movements, today,
            RecurringExpenseStore.Current.Plans);
        var rows = workspace.Transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && period.Includes(t, today)).ToArray();
        var body = Body();
        var monthHeading = Text(period.AwaitingFirstSalary ? L.T("Salary period")
            : L.Month(period.Calendar ? today : period.ReportMonth), 23, bold: true);
        if (period.Calendar || period.AwaitingFirstSalary) body.Add(monthHeading);
        else
        {
            var range = Text($"{L.Date(period.Start)} – {L.Date(period.End)}", 14, Muted);
            var header = WithActions(monthHeading, range, 440);
            header.RowSpacing = 2;
            body.Add(header);
        }
        var balance = IncomeVisibility.Protect(Text(Money(money.Left), 38, Colors.White, true));
        balance.AutomationId = "monthly-spendable";
        var breakdown = Stack();
        void Line(string name, decimal amount)
        {
            var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
            row.Add(Text(L.T(name), 15, Colors.White));
            var value = Text(Money(amount), 15, Colors.White, true);
            row.Add(name is "Confirmed income" or "Earnings" or "Main account opening balance" ? IncomeVisibility.Protect(value) : value, 1);
            breakdown.Add(row);
        }
        var carryoverHelp = L.T(profile.Profile.CycleOn(today).IncludeMainBalance
            ? "Home includes your main account balance at the start of this period. It counts new deposits, spending and commitments once. The opening balance does not count as income."
            : period.Calendar ? "Money carried over from earlier months stays in Capital. An opening overdraft reduces what you can spend this month."
            : "An opening overdraft reduces spending money. A positive opening balance stays in Capital.");
        if (money.OpeningCredit > 0) Line("Main account opening balance", money.OpeningCredit);
        if (money.Received > 0 || !profile.Profile.CycleOn(today).IncludeMainBalance) Line("Confirmed income", money.Received);
        if (money.OneOffEarnings > 0) Line("Earnings", money.OneOffEarnings);
        if (money.MoneyIn > money.OneOffEarnings) Line("Money received", money.MoneyIn - money.OneOffEarnings);
        if (money.OpeningOverdraft > 0) Line("Opening overdraft", -money.OpeningOverdraft);
        Line("Fixed costs", -(money.FixedCosts - money.Subscriptions));
        if (money.Subscriptions > 0) Line("Subscriptions", -money.Subscriptions);
        Line("Everyday expenses", -money.Everyday);
        if (money.PlannedPurchases > 0) Line("Planned recurring expenses", -money.PlannedPurchases);
        if (money.Bills > 0) Line("Other payments due", -money.Bills);
        if (money.BillReserve > 0) Line("Save for future bills", -money.BillReserve);
        if (money.GoalSaving > 0) Line("Savings", -money.GoalSaving);
        if (money.Transfers > 0) Line("Transfers from spending", -money.Transfers);
        if (money.Transfers < 0) Line("Transfers into spending", -money.Transfers);
        breakdown.IsVisible = _breakdownOpen;
        var toggle = Button(L.T(_breakdownOpen ? "Hide calculation" : "Show calculation"), () => {
            _breakdownOpen = !_breakdownOpen;
            breakdown.IsVisible = _breakdownOpen;
            return Task.CompletedTask;
        });
        toggle.Clicked += (_, _) => toggle.Text = L.T(_breakdownOpen ? "Hide calculation" : "Show calculation");
        toggle.HorizontalOptions = LayoutOptions.Start;
        toggle.AutomationId = "home-calculation";
        OnDarkCard(toggle);
        var hero = period.AwaitingFirstSalary ? BalanceCard(Text(L.T("Confirm your first salary deposit below to start this period."), 20, Colors.White, true))
            : BalanceCard(IncomeVisibility.WithEye(Info(Text(L.F($"Left until {L.Date(period.End)}"), 16, Brass, true), carryoverHelp),
                    "home-amount-visibility", Brass),
                balance, ActivityChart.Home(history), toggle, breakdown);
        hero.AutomationId = "home-spending-card";
        body.Add(hero);
        var month = SpendingPeriod.MonthOf(today);
        if (!period.AwaitingFirstSalary && MonthlyIncome.ForMonth(profile.Profile, month).Any(i =>
            i.ExpectedDay is int day && PaydayPlanning.OnDay(month, day) <= today &&
            !profile.Profile.IncomeReceipts.Any(r => r.ItemId == i.ItemId && r.Month == month)))
            body.Add(Text(L.T("An expected deposit is still pending. Confirm the amount that reached your bank in Income deposits below."), 14, Muted));
        if (!period.Calendar && !period.AwaitingFirstSalary && profile.Profile.CycleOn(today).SalaryId.HasValue)
            body.Add(Text(L.T("This period stays open until your next confirmed salary deposit."), 14, Muted));
        IEnumerable<ProductPurchase> visiblePurchases = rows.Where(t => !t.IsPlannedPayment).SelectMany(ProductSpending.Groups);
        PeriodBudget? selected = null;
        if (profile.Profile.Budgets.Any(b => b.Month == period.ReportMonth))
        {
            var ledger = new PeriodBudgets(period, money, profile.Profile, workspace.Transactions, RecurringExpenseStore.Current.Plans, today);
            selected = profile.Profile.Budgets.SingleOrDefault(b => b.Month == period.ReportMonth && b.Id == _selectedBudget);
            body.Add(BudgetViews.Switcher(ledger, profile.Profile, selected?.Id, id => { _selectedBudget = id; Render(); }));
            if (selected is not null) visiblePurchases = ledger.Charges.Where(c => !c.Planned && PeriodBudgets.Matches(selected, c)).Select(c => c.Purchase);
        }
        var purchase = Button(L.T("+ Add expense"), () => ExpenseEditor.Open(this, Render), true);
        purchase.AutomationId = "home-add-expense";
        var scan = Button(L.T("Scan receipt"), () => ExpenseEditor.Open(this, Render, scan: true));
        scan.AutomationId = "home-scan-receipt";
        var received = Button(L.T("Add money received"), () => MoneyReceivedView.Edit(this, Render));
        received.AutomationId = "home-money-received";
        body.Insert(2, ActionGrid(purchase, scan, received));
        var deposits = IncomeDeposits.CardFor(this, _depositMonth ?? new DateOnly(today.Year, today.Month, 1),
            month => { _depositMonth = month; Render(); }, Render, showMonthEditor: true);
        var categoryHeading = Text(L.T("Where your money went"), 20, bold: true);
        categoryHeading.VerticalOptions = LayoutOptions.Center;
        var categoryCard = Stack(new Grid { MinimumHeightRequest = 48, Children = { categoryHeading } });
        var purchases = visiblePurchases.ToArray();
        var visibleTotal = purchases.Sum(p => p.Amount);
        foreach (var group in purchases
            .GroupBy(p => p.CategoryName).OrderByDescending(g => g.Sum(p => p.Amount)))
        {
            var sum = group.Sum(p => p.Amount);
            var heading = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
            heading.Add(Text(group.Key, 14));
            heading.Add(Text(Money(sum), 14, Ink, true), 1);
            var category = Stack(heading, new ProgressBar { Progress = visibleTotal > 0 ? (double)(sum / visibleTotal) : 0,
                ProgressColor = Green, BackgroundColor = Sage });
            category.Spacing = 5;
            categoryCard.Add(category);
        }
        if (selected is not null)
            foreach (var p in purchases.OrderByDescending(p => p.Expense.Date).Take(5))
                categoryCard.Add(Text($"{L.Date(p.Expense.Date)} · {p.Expense.Merchant} · {Money(p.Amount)}", 14));
        if (purchases.Length == 0) categoryCard.Add(Text(L.T("No expenses in this period."), 14, Muted));
        body.Add(Columns(360, deposits, Card(categoryCard)));
        body.Add(FixedCostsCard(profile, paymentService.Book, period, today));
        var activeSubscriptions = new Dictionary<Guid, RecurringRevision>();
        foreach (var plan in profile.Profile.Items)
            if (plan.IsSubscription && plan.At(today) is { Active: true } revision)
                activeSubscriptions.Add(plan.Id, revision);
        if (activeSubscriptions.Count > 0)
            body.Add(FixedCostsCard(profile, paymentService.Book, period, today, activeSubscriptions));
        if (profile.Error.Length > 0) body.Add(Text(profile.Error, 14, Colors.DarkRed));
        if (!string.IsNullOrEmpty(paymentService.Error)) body.Add(Text(paymentService.Error, 14, Colors.DarkRed));
        var upcoming = paymentService.Book.Plans.Where(p => !p.IsFinished && p.RepeatMonths != 1).OrderBy(p => p.NextDueDate).ToArray();
        if (upcoming.Length > 0)
        {
            var prepare = Stack(Text(L.T("Coming up"), 20, bold: true));
            foreach (var p in upcoming.Take(4))
            {
                var overdue = p.DueMonthOnly ? p.NextDueDate < month : p.NextDueDate < today;
                prepare.Add(Text(p.Name + (overdue ? " · " + L.T("Overdue") : ""), 17, overdue ? Color.FromArgb("#A34E27") : Ink, true));
                prepare.Add(Text(L.F($"Due {PaymentPlanningUi.Due(p)} · {Money(p.Funded)} saved of {Money(p.AmountChf)}"), 13, Muted));
                if (p.NextDueDate <= period.End || p.Funded >= p.AmountChf) continue;
                prepare.Add(PaymentPlanningUi.Advice(p, today, this));
                prepare.Add(Button(L.T("Set money aside"), () => PaymentPlanningUi.SetAside(this, p, Render)));
            }
            prepare.Add(Button(L.T("Manage upcoming payments"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments")));
            body.Add(Card(prepare));
        }
        var elapsed = today.DayNumber - period.Start.DayNumber + 1;
        if (!period.AwaitingFirstSalary && elapsed >= 7 && today < period.End && money.Everyday > 0 &&
            rows.Count(t => !t.IsPlannedPayment && FundBalances.UsesPeriodMoney(profile.Profile, t.AccountId)) >= 3)
        {
            var projected = money.ProjectedLeft(period, today);
            var average = Money(money.Everyday / elapsed);
            var projection = IncomeVisibility.Protect(Text(Money(projected), 28, bold: true));
            projection.AutomationId = "home-projected-left";
            projection.SetBinding(Label.TextColorProperty, IncomeVisibility.Choose(projected < 0 ? Colors.DarkRed : Green, Muted));
            var summary = projected < 0
                ? L.F($"At {average} a day, you’d end the period short.")
                : L.F($"At {average} a day, you’d have this much left.");
            var explanation = L.T("We start with the spending money left on Home and subtract your average daily spending for each remaining day. The average includes one-off purchases. A negative amount shows how much you’d be short.");
            body.Add(Card(Info(Text(L.F($"Forecast for {L.Date(period.End)}"), 20, bold: true), explanation),
                projection, IncomeVisibility.Protect(Text(summary, 15, Muted), L.F($"Daily average · {average}"))));
        }
        var pending = workspace.Transactions.Count(t => t.CanApprove);
        if (pending > 0) body.Add(Card(Info(Text(L.F($"{pending} earlier expense(s) need review"), 17, bold: true), L.T("Save these drafts under Activity → Expenses to include them in totals.")),
            Button(L.T("Open expenses"), () => ((AppShell)Shell.Current).OpenSectionAsync("expenses"))));
        PageBody = Scroll(body);
    }
}

