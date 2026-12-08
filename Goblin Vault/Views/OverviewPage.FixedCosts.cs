using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed partial class OverviewPage
{
    private const int FixedCostsPerPage = 5;
    private int _fixedCostsPage;
    private DateOnly _fixedCostsPeriodStart;

    private sealed record FixedCostRow(string Name, decimal Amount, DateOnly? Due, bool Paid, string Detail,
        Guid Id, DateOnly Month, bool ManagedInPayments = false);

    private View FixedCostsCard(FinanceProfileStore store, PaymentBook payments, SpendingPeriod period, DateOnly today)
    {
        if (_fixedCostsPeriodStart != period.Start)
        {
            _fixedCostsPeriodStart = period.Start;
            _fixedCostsPage = 0;
        }
        var costs = new List<FixedCostRow>();
        var paidMonths = store.Profile.FixedCostStatuses.Where(s => s.Paid).ToDictionary(s => s.Id);
        foreach (var (month, item) in period.FixedCosts(store.Profile))
        {
            DateOnly? due = item.ExpectedDay is int day ? PaydayPlanning.OnDay(month, day) : null;
            paidMonths.TryGetValue(FixedCostStatus.Key(item.ItemId, month), out var paid);
            var detail = paid?.PaidOn is DateOnly posted ? L.F($"Paid on {L.Date(posted)}")
                : due.HasValue ? L.F($"Usually due {L.Date(due.Value)}") : L.Month(month);
            if (item.IsAdjusted) detail += " · " + L.T("Adjusted for this month");
            if (item.AccountId is Guid source && store.Profile.FundAccounts.FirstOrDefault(a => a.Id == source) is { } payingAccount)
                detail += " · " + payingAccount.Name;
            costs.Add(new(item.Name, item.Amount, due, paid != null, detail, item.ItemId, month));
        }
        // Older monthly payment plans still use Payments for editing and recording payments.
        foreach (var (plan, due, receipt) in period.MonthlyBills(payments))
        {
            var detail = receipt is null ? L.F($"Usually due {(plan.DueMonthOnly ? L.Month(due) : L.Date(due))}") : L.F($"Paid on {L.Date(receipt.PaidDate)}");
            costs.Add(new(receipt?.Name ?? plan.Name, receipt?.AmountChf ?? plan.AmountChf, due, receipt != null, detail, plan.Id, SpendingPeriod.MonthOf(due), ManagedInPayments: true));
        }
        // A pay period can cover two instalments of the same subscription. Keep each
        // month's edit target while giving the subscription one place in the checklist.
        var rows = costs.OrderBy(r => r.Paid).ThenByDescending(r => r.Paid ? r.Month : DateOnly.MinValue)
            .ThenBy(r => r.Due ?? DateOnly.MaxValue).ThenBy(r => r.Name, StringComparer.Create(L.LanguageCulture, true)).ThenBy(r => r.Month)
            .GroupBy(r => (r.ManagedInPayments, r.Id)).Select(g => g.ToArray()).ToArray();
        var regular = Stack(Info(Text(L.T("Your fixed costs"), 20, bold: true), L.T("Green means paid. This monthly checklist does not add another expense or change the fixed-cost total.")));
        if (rows.Length > 0)
        {
            var table = Stack();
            var pager = new PagingFooter();
            pager.PageRequested += step => { _fixedCostsPage += step; ShowPage(); };
            void ShowPage()
            {
                _fixedCostsPage = Math.Clamp(_fixedCostsPage, 0, (rows.Length - 1) / FixedCostsPerPage);
                var start = _fixedCostsPage * FixedCostsPerPage;
                var count = Math.Min(FixedCostsPerPage, rows.Length - start);
                table.Clear();
                for (var i = 0; i < count; i++)
                {
                    if (i > 0) table.Add(new BoxView { Color = Line, HeightRequest = 1 });
                    table.Add(Subscription(rows[start + i]));
                }
                pager.UpdateRange(start, count, rows.Length);
            }
            ShowPage();
            regular.Add(table);
            regular.Add(pager);
        }
        else regular.Add(Text(L.T("Add your rent, phone, insurance and other regular monthly costs in Settings → Monthly planning → Fixed costs."), 14, Muted));

        var editCosts = Button(L.T("Edit this month's fixed costs"), () => MonthlyFixedCostEditor.Open(this, today, RefreshChecklist));
        editCosts.AutomationId = "edit-month-fixed-costs";
        regular.Add(editCosts);
        regular.Add(Button(L.T("Manage usual fixed costs"), () => ((AppShell)Shell.Current).OpenSettingsAsync("fixed-cost-settings")));
        return Card(regular);

        View Subscription(FixedCostRow[] months)
        {
            var lead = months[0];
            var summary = BuildRow(lead);
            if (months.Length == 1) return summary;
            var history = Stack();
            history.IsVisible = false;
            var otherMonths = months.Skip(1).ToArray();
            var unpaid = otherMonths.Count(r => !r.Paid);
            var more = unpaid == 0 ? L.F($"Other months ({otherMonths.Length})")
                : L.F($"Other months ({otherMonths.Length}) · {unpaid} unpaid");
            var toggle = Button(more);
            toggle.AutomationId = $"fixed-cost-months-{lead.Id:N}";
            toggle.HorizontalOptions = LayoutOptions.Start;
            toggle.Clicked += (_, _) => {
                if (history.Count == 0)
                    foreach (var row in otherMonths)
                        history.Add(BuildRow(row, row.Name == lead.Name ? L.Month(row.Month) : $"{row.Name} · {L.Month(row.Month)}"));
                history.IsVisible = !history.IsVisible;
                toggle.Text = history.IsVisible ? L.T("Hide other months") : more;
            };
            return Stack(summary, toggle, history);
        }

        View BuildRow(FixedCostRow row, string? monthTitle = null)
        {
            var info = new Grid { ColumnSpacing = 12, RowSpacing = 3, VerticalOptions = LayoutOptions.Center,
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) } };
            var title = Button(monthTitle ?? row.Name, async () => {
                var form = new FinanceFormPage(row.Name);
                form.Form.Add(Text(L.F($"{L.Month(row.Month)} · {L.Money(row.Amount)}"), 17, bold: true));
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
            info.Add(Text(L.Money(row.Amount), 15, bold: true), 1);
            var detail = Text(row.Detail, 12, Muted);
            detail.IsVisible = row.Detail != monthTitle;
            info.Add(detail, 0, 1); Grid.SetColumnSpan(detail, 2);
            if (row.ManagedInPayments)
                return Columns(300, info, Button(L.T("Manage in Payments"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments")));
            var id = row.Id;
            var actionId = monthTitle == null ? id.ToString("N") : $"{id:N}-{row.Month:yyyy-MM}";
            var edit = Button(L.T("Edit"), () => MonthlyFixedCostEditor.Open(this, row.Month, RefreshChecklist, id));
            edit.AutomationId = $"edit-fixed-cost-{actionId}";
            var status = Button(L.T(row.Paid ? "Paid · Edit date" : "Mark paid"),
                () => MonthlyFixedCostEditor.PaymentDate(this, id, row.Month, RefreshChecklist));
            status.AutomationId = $"home-fixed-paid-{actionId}";
            if (row.Paid) status.BackgroundColor = Color.FromArgb("#D7EDDB");
            var actions = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
            actions.Add(edit); actions.Add(status, 1);
            return Columns(300, info, actions);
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
