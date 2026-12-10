using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed partial class OverviewPage
{
    private const int FixedCostsPerPage = 5;
    private int _fixedCostsPage, _subscriptionsPage;
    private bool _subscriptionsExpanded = true;
    private DateOnly _fixedCostsPeriodStart;

    private sealed record FixedCostRow(string Name, decimal Amount, DateOnly? Due, bool Paid, string Detail,
        Guid Id, DateOnly Month, bool ManagedInPayments = false);

    private View FixedCostsCard(FinanceProfileStore store, PaymentBook payments, SpendingPeriod period, DateOnly today, bool subscriptions = false)
    {
        if (_fixedCostsPeriodStart != period.Start)
        {
            _fixedCostsPeriodStart = period.Start;
            _fixedCostsPage = _subscriptionsPage = 0;
        }
        var costs = new List<FixedCostRow>();
        decimal carried = 0;
        var paidMonths = store.Profile.FixedCostStatuses.Where(s => s.Paid).ToDictionary(s => s.Id);
        foreach (var (month, item) in period.FixedCosts(store.Profile))
        {
            if (item.IsSubscription != subscriptions) continue;
            var due = item.DueDate(month);
            paidMonths.TryGetValue(FixedCostStatus.Key(item.ItemId, month), out var paid);
            var detail = MonthlyFixedCostEditor.InvoiceDetails(item, month);
            if (paid?.PaidOn is DateOnly posted) detail += " · " + L.F($"Paid on {L.Date(posted)}");
            if (paid == null && (due.HasValue ? due < period.Start : month < period.ReportMonth))
            {
                carried += item.Amount;
                detail += " · " + L.T("Carried forward");
            }
            if (item.IsAdjusted) detail += " · " + L.T("Adjusted invoice amount");
            if (item.AccountId is Guid source && store.Profile.FundAccounts.FirstOrDefault(a => a.Id == source) is { } payingAccount)
                detail += " · " + payingAccount.Name;
            costs.Add(new(item.Name, item.Amount, due, paid != null, detail, item.ItemId, month));
        }
        // Older monthly payment plans still use Payments for editing and recording payments.
        foreach (var (plan, due, receipt) in period.MonthlyBills(payments).Where(_ => !subscriptions))
        {
            var detail = receipt is null ? L.F($"Usually due {(plan.DueMonthOnly ? L.Month(due) : L.Date(due))}") : L.F($"Paid on {L.Date(receipt.PaidDate)}");
            if (receipt is null && due < (plan.DueMonthOnly ? period.ReportMonth : period.Start))
            {
                carried += plan.AmountChf;
                detail += " · " + L.T("Carried forward");
            }
            costs.Add(new(receipt?.Name ?? plan.Name, receipt?.AmountChf ?? plan.AmountChf, due, receipt != null, detail, plan.Id, SpendingPeriod.MonthOf(due), ManagedInPayments: true));
        }
        // A pay period can cover two instalments of the same subscription. Keep each
        // month's edit target while giving the subscription one place in the checklist.
        var rows = costs.OrderBy(r => r.Paid).ThenByDescending(r => r.Paid ? r.Month : DateOnly.MinValue)
            .ThenBy(r => r.Due ?? DateOnly.MaxValue).ThenBy(r => r.Name, StringComparer.Create(L.LanguageCulture, true)).ThenBy(r => r.Month)
            .GroupBy(r => (r.ManagedInPayments, r.Id)).Select(g => g.ToArray()).ToArray();
        var heading = Info(Text(L.T(subscriptions ? "Subscriptions" : "Your fixed costs"), 20, bold: true), L.T("This list includes bills due or paid this period and earlier unpaid bills. For an early payment, choose Pay a bill by due month and enter the bank date."), subscriptions ? "subscription-checklist-info" : "fixed-checklist-info");
        var regular = Stack();
        if (carried > 0) regular.Add(Text(L.F($"Unpaid from earlier periods · {L.Money(carried)}"), 16, bold: true));
        if (rows.Length > 0)
        {
            var table = Stack();
            var pager = new PagingFooter();
            var page = subscriptions ? _subscriptionsPage : _fixedCostsPage;
            pager.PageRequested += step => { page += step; ShowPage(); };
            void ShowPage()
            {
                page = Math.Clamp(page, 0, (rows.Length - 1) / FixedCostsPerPage);
                if (subscriptions) _subscriptionsPage = page; else _fixedCostsPage = page;
                var start = page * FixedCostsPerPage;
                var count = Math.Min(FixedCostsPerPage, rows.Length - start);
                table.Clear();
                for (var i = 0; i < count; i++)
                {
                    if (i > 0) table.Add(new BoxView { Color = Line, HeightRequest = 1 });
                    table.Add(InvoiceRows(rows[start + i]));
                }
                pager.UpdateRange(start, count, rows.Length);
            }
            ShowPage();
            regular.Add(table);
            regular.Add(pager);
        }
        else regular.Add(Text(L.T(subscriptions ? "No subscriptions due this period." : "Add rent or insurance under Plans → Fixed costs."), 14, Muted));

        var manageLabel = L.T(subscriptions ? "Manage subscriptions" : "Manage fixed costs");
        var manage = Button(manageLabel);
        manage.AutomationId = subscriptions ? "manage-subscriptions" : "manage-fixed-costs";
        var editCosts = Button(L.T(subscriptions ? "Edit this month's subscriptions" : "Edit this month's fixed costs"), () => MonthlyFixedCostEditor.Open(this, today, RefreshChecklist, subscriptions: subscriptions));
        editCosts.AutomationId = subscriptions ? "edit-month-subscriptions" : "edit-month-fixed-costs";
        var options = Stack(editCosts);
        if (store.Profile.Items.Any(i => i.Kind == RecurringItemKind.FixedCost && i.IsSubscription == subscriptions))
            options.Add(Button(L.T("Pay a bill by due month"), () => MonthlyFixedCostEditor.ChoosePayment(this, today, RefreshChecklist, subscriptions)));
        options.Add(Button(L.T(subscriptions ? "View subscriptions" : "Manage usual fixed costs"), () => ((AppShell)Shell.Current).OpenSectionAsync(subscriptions ? "subscriptions" : "fixed")));
        options.IsVisible = false;
        manage.Clicked += (_, _) => {
            options.IsVisible = !options.IsVisible;
            manage.Text = options.IsVisible ? L.T("Close") : manageLabel;
        };
        regular.Add(manage);
        regular.Add(options);
        if (!subscriptions) return Card(heading, regular);
        var toggle = Button("");
        toggle.AutomationId = "home-subscriptions";
        var reminders = SubscriptionPlanner.Reminders(store.Profile, today).ToArray();
        void Expand(bool open)
        {
            _subscriptionsExpanded = regular.IsVisible = open;
            toggle.Text = (open ? "− " : "+ ") + L.Money(costs.Sum(r => r.Amount));
        }
        toggle.Clicked += (_, _) => Expand(!_subscriptionsExpanded);
        Expand(_subscriptionsExpanded);
        var panel = Stack(WithActions(heading, toggle, 360));
        foreach (var reminder in reminders) panel.Add(Text(reminder, 14, Color.FromArgb("#81591C"), true));
        panel.Add(regular);
        return Card(panel);

        View InvoiceRows(FixedCostRow[] months)
        {
            var lead = months[0];
            var summary = BuildRow(lead);
            if (months.Length == 1) return summary;

            var history = Stack();
            history.IsVisible = false;
            var unpaid = months.Skip(1).Count(r => !r.Paid);
            var more = unpaid == 0 ? L.F($"Other months ({months.Length - 1})")
                : L.F($"Other months ({months.Length - 1}) · {unpaid} unpaid");
            var toggle = Button(more);
            toggle.AutomationId = $"fixed-cost-months-{lead.Id:N}";
            toggle.HorizontalOptions = LayoutOptions.Start;
            toggle.Clicked += (_, _) => {
                if (history.Count == 0)
                    foreach (var row in months.Skip(1)) history.Add(BuildRow(row, additional: true));
                history.IsVisible = !history.IsVisible;
                toggle.Text = history.IsVisible ? L.T("Hide other months") : more;
            };
            return Stack(summary, toggle, history);
        }

        View BuildRow(FixedCostRow row, bool additional = false)
        {
            var info = new Grid { ColumnSpacing = 12, RowSpacing = 3, VerticalOptions = LayoutOptions.Center,
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) } };
            var title = Button(row.Name, async () => {
                var form = new FinanceFormPage(row.Name);
                form.Form.Add(Text(L.Money(row.Amount), 17, bold: true));
                form.Form.Add(Text(row.Detail, 15));
                form.Form.Add(PostedChargesView.Build(store.Profile, payments, row.Id, row.Name));
                await Navigation.PushModalAsync(new NavigationPage(form));
            });
            title.HorizontalOptions = LayoutOptions.Start;
            title.BorderWidth = 0;
            title.BackgroundColor = Colors.Transparent;
            title.Padding = new Thickness(0, 4);
            SemanticProperties.SetHint(title, L.T("Posted charges"));
            info.Add(title);
            var amount = Text(L.Money(row.Amount), 15, bold: true);
            amount.VerticalOptions = LayoutOptions.Center;
            info.Add(amount, 1);
            var detail = Text(row.Detail, 12, Muted);
            info.Add(detail, 0, 1); Grid.SetColumnSpan(detail, 2);
            if (row.ManagedInPayments)
                return Columns(300, info, Button(L.T("Manage in Plans"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments")));
            var id = row.Id;
            var actionId = additional ? $"{id:N}-{row.Month:yyyy-MM}" : id.ToString("N");
            var edit = Button(L.T("Edit"), () => MonthlyFixedCostEditor.Open(this, row.Month, RefreshChecklist, id));
            edit.AutomationId = $"edit-fixed-cost-{actionId}";
            var status = Button(L.T(row.Paid ? "Paid · Edit date" : "Mark paid"),
                () => MonthlyFixedCostEditor.PaymentDate(this, id, row.Month, RefreshChecklist));
            status.AutomationId = $"home-fixed-paid-{actionId}";
            if (row.Paid) status.BackgroundColor = Color.FromArgb("#D7EDDB");
            var actions = ActionGrid(edit, status);
            return WithActions(info, actions, 630, 340);
        }
    }

    private void RefreshChecklist()
    {
        var offset = (PageBody as ScrollView)?.ScrollY ?? 0;
        Render();
        if (offset > 0 && PageBody is ScrollView scroll)
            scroll.Dispatcher.Dispatch(async () => await scroll.ScrollToAsync(0, offset, false));
    }
}
