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
        RefreshWithAccount(this, Render);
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
        var money = MonthlySpendingMoney.Build(profile, workspace.Transactions, paymentService.Book, SavingsGoalService.Instance.Movements, today,
            RecurringExpenseStore.Current.Plans);
        var period = SpendingPeriod.For(profile.Profile, today);
        var rows = workspace.Transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && period.Includes(t, today)).ToArray();
        var dailySpend = money.Everyday;
        var body = Body();
        body.Add(Text(period.Calendar ? L.Month(today) : period.AwaitingFirstSalary ? L.T("Salary period")
            : L.F($"{L.Month(period.ReportMonth)} · from {L.Date(period.Start)}"), 26, bold: true));
        var balance = IncomeVisibility.Protect(Text(Money(money.Left), 38, Colors.White, true));
        balance.AutomationId = "monthly-spendable";
        var breakdown = Stack();
        void Line(string name, decimal amount)
        {
            var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
            row.Add(Text(L.T(name), 15, Colors.White));
            var value = Text(Money(amount), 15, Colors.White, true);
            row.Add(name == "Confirmed income" ? IncomeVisibility.Protect(value) : value, 1);
            breakdown.Add(row);
        }
        var carryoverHelp = L.T(period.Calendar ? "Money carried over from earlier months stays in Capital. An opening overdraft reduces what you can spend this month."
            : "An opening overdraft reduces spending money. A positive opening balance stays in Capital.");
        Line("Confirmed income", money.Received);
        if (money.MoneyIn > 0) Line("Money received", money.MoneyIn);
        if (money.OpeningOverdraft > 0) Line("Opening overdraft", -money.OpeningOverdraft);
        Line("Fixed costs", -money.FixedCosts);
        Line("Everyday expenses", -money.Everyday);
        if (money.PlannedPurchases > 0) Line("Planned recurring expenses", -money.PlannedPurchases);
        if (money.Bills > 0) Line("Other payments due", -money.Bills);
        if (money.BillReserve > 0) Line("Save for future bills", -money.BillReserve);
        if (money.GoalSaving > 0) Line("Savings", -money.GoalSaving);
        if (money.Transfers > 0) Line("Transfers from spending", -money.Transfers);
        breakdown.IsVisible = _breakdownOpen;
        var toggle = Button(L.T(_breakdownOpen ? "Hide calculation" : "Show calculation"), () => {
            _breakdownOpen = !_breakdownOpen;
            breakdown.IsVisible = _breakdownOpen;
            return Task.CompletedTask;
        });
        toggle.Clicked += (_, _) => toggle.Text = L.T(_breakdownOpen ? "Hide calculation" : "Show calculation");
        toggle.HorizontalOptions = LayoutOptions.Start;
        toggle.AutomationId = "home-calculation";
        toggle.BackgroundColor = Pine; toggle.TextColor = Colors.White;
        toggle.BorderColor = Color.FromArgb("#688576");
        var hero = period.AwaitingFirstSalary ? BalanceCard(Text(L.T("Confirm your first salary deposit below to start this period."), 20, Colors.White, true))
            : BalanceCard(Info(Text(L.T(period.Calendar ? "Left this month" : "Left this period"), 16, Brass, true), carryoverHelp),
                IncomeVisibility.WithEye(balance, "home-amount-visibility", Brass), toggle, breakdown);
        hero.AutomationId = "home-spending-card";
        body.Add(hero);
        var month = SpendingPeriod.MonthOf(today);
        if (!period.AwaitingFirstSalary && MonthlyIncome.ForMonth(profile.Profile, month).Any(i =>
            i.ExpectedDay is int day && PaydayPlanning.OnDay(month, day) <= today &&
            !profile.Profile.IncomeReceipts.Any(r => r.ItemId == i.ItemId && r.Month == month)))
            body.Add(Text(L.T("An expected deposit is still pending. Confirm the amount that reached your bank in Income deposits below."), 14, Muted));
        if (!period.Calendar && !period.AwaitingFirstSalary)
        {
            var periodLabel = profile.Profile.SpendingCycle.SalaryId.HasValue
                ? L.T("This period stays open until your next confirmed salary deposit.")
                : L.F($"This period ends on {L.Date(period.End)}.");
            body.Add(Text(periodLabel, 14, Muted));
        }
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
        body.Add(Actions(purchase, scan, received));
        body.Add(IncomeDeposits.CardFor(this, _depositMonth ?? new DateOnly(today.Year, today.Month, 1),
            month => { _depositMonth = month; Render(); }, Render, showMonthEditor: true));
        var categoryCard = Stack(Text(L.T("Where your money went"), 20, bold: true));
        var purchases = visiblePurchases.ToArray();
        var visibleTotal = purchases.Sum(p => p.Amount);
        foreach (var group in purchases
            .GroupBy(p => p.CategoryName).OrderByDescending(g => g.Sum(p => p.Amount)))
        {
            var sum = group.Sum(p => p.Amount);
            categoryCard.Add(Text($"{group.Key}   {Money(sum)}"));
            categoryCard.Add(new ProgressBar { Progress = visibleTotal > 0 ? (double)(sum / visibleTotal) : 0, ProgressColor = Green });
        }
        if (selected is not null)
            foreach (var p in purchases.OrderByDescending(p => p.Expense.Date).Take(5))
                categoryCard.Add(Text($"{L.Date(p.Expense.Date)} · {p.Expense.Merchant} · {Money(p.Amount)}", 14));
        if (purchases.Length == 0) categoryCard.Add(Text(L.T("No expenses in this period."), 14, Muted));
        body.Add(Card(categoryCard));
        body.Add(FixedCostsCard(profile, paymentService.Book, period, today));
        var prepare = Stack(Text(L.T("Set aside for upcoming bills"), 20, bold: true));
        foreach (var p in paymentService.Book.Plans.Where(p => !p.IsFinished && p.RepeatMonths != 1 && p.NextDueDate > period.End))
        {
            prepare.Add(Text(p.Name, 17, bold: true));
            prepare.Add(Text(L.F($"Due {PaymentPlanningUi.Due(p)} · {Money(p.Funded)} saved of {Money(p.AmountChf)}"), 13, Muted));
            prepare.Add(PaymentPlanningUi.Advice(p, today, this));
            if (p.Funded < p.AmountChf)
                prepare.Add(Button(L.T("Set money aside"), () => PaymentPlanningUi.SetAside(this, p, Render)));
        }
        if (prepare.Children.Count == 1) prepare.Add(Text(L.T("Add a future bill, such as January taxes, to see how much to put aside each month."), 14, Muted));
        prepare.Add(Button(L.T("Manage upcoming payments"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments"))); body.Add(Card(prepare));
        if (profile.Error.Length > 0) body.Add(Text(profile.Error, 14, Colors.DarkRed));
        var overdue = paymentService.Book.Plans.Count(p => !p.IsFinished && p.NextDueDate < today);
        if (overdue > 0) body.Add(Card(Info(Text(L.F($"{overdue} overdue payment(s)"), 17, Color.FromArgb("#A34E27"), true), L.T("Review them in Payments. Bills from earlier months are additional to this month's budget.")),
            Button(L.T("Review payments"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments"))));
        if (!string.IsNullOrEmpty(paymentService.Error)) body.Add(Text(paymentService.Error, 14, Colors.DarkRed));
        var upcoming = paymentService.Book.Plans.Where(p => !p.IsFinished).OrderBy(p => p.NextDueDate).Take(4).ToArray();
        var upcomingCard = Stack(Text(L.T("Coming up"), 20, bold: true));
        foreach (var p in upcoming) upcomingCard.Add(Text($"{L.Date(p.NextDueDate)}   {p.Name}   {Money(p.AmountChf)}", 15));
        if (upcoming.Length == 0) upcomingCard.Add(Text(L.T("Add a future bill, such as January taxes, to see how much to put aside each month."), 14, Muted));
        upcomingCard.Add(Button(L.T("View payment calendar"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments")));
        body.Add(Card(upcomingCard));
        var elapsed = today.DayNumber - period.Start.DayNumber + 1;
        var days = period.End.DayNumber - period.Start.DayNumber + 1;
        if (!period.AwaitingFirstSalary && elapsed >= 7 && today < period.End && rows.Count(t => !t.IsPlannedPayment) >= 3)
            body.Add(Card(Text(L.T("Everyday spending forecast"), 20, bold: true),
                Text(L.F($"{Money(dailySpend)} spent so far"), 16),
                Text(L.F($"At your current average of {Money(dailySpend / elapsed)} per day, your estimated total by {L.Date(period.End)} is {Money(dailySpend * days / elapsed)}."), 15, Muted)));
        var pending = workspace.Transactions.Count(t => t.CanApprove);
        if (pending > 0) body.Add(Card(Info(Text(L.F($"{pending} earlier expense(s) need review"), 17, bold: true), L.T("These are excluded from totals until you save them in Expenses.")),
            Button(L.T("Open expenses"), () => ((AppShell)Shell.Current).OpenSectionAsync("expenses"))));
        PageBody = Scroll(body);
    }
}

