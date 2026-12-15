using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed partial class ActivityPage : FinancePage
{
    protected override string SectionRoute => "activity";
    private ActivityFilter _filter = new();
    private ActivityRange? _range = new(); // A custom From/Until pair has no period anchor.
    private bool _advanced, _expanded;
    private int _page;
    private const int PageSize = 15;

    public ActivityPage() => RefreshOnLedgerChanges(this, Render);

    private static string KindLabel(MovementKind kind) => L.T(kind switch {
        MovementKind.Expense => "Expense", MovementKind.Recurring => "Recurring expense",
        MovementKind.FixedCost => "Fixed cost", MovementKind.Subscription => "Subscription", MovementKind.Bill => "Bill payment",
        MovementKind.Received => "Money received", MovementKind.Salary => "Salary",
        MovementKind.Transfer => "Transfer", MovementKind.Reserve => "Set aside",
        MovementKind.Goal => "Savings goal", MovementKind.Investment => "Investment",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    });

    private void Render()
    {
        Prepare(this, L.T("Activity"));
        var profile = PersonalFinances.Instance.Profile;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var period = (_range ?? new ActivityRange()).Resolve(profile, today);
        var through = period.End < today ? period.End : today;
        if (_range != null)
        {
            if (through == today) _range = _range with { Anchor = null };
            if (_filter.From != period.Start || _filter.Until != through) _page = 0;
            _filter = _filter with { From = period.Start, Until = through };
        }
        var expenses = FinanceWorkspaceService.Instance.Transactions;
        var bills = PaymentPlanService.Instance.Book;
        var goals = SavingsGoalService.Instance.Movements;
        ActivityRow[] Index(DateOnly start, DateOnly end) => ActivityLedger.Index(profile,
            ActivityLedger.Events(profile, expenses, bills, goals, start, end));
        // Keep the common phone path proportional to this period. Older history
        // is only indexed when requested, including options for advanced filters.
        var current = new Lazy<ActivityRow[]>(() => Index(_filter.From ?? DateOnly.MinValue, _filter.Until ?? today));
        var history = new Lazy<ActivityRow[]>(() => Index(DateOnly.MinValue, today));
        var spending = new Lazy<(DateOnly Date, decimal Left)[]>(() =>
            MonthlySpendingMoney.SpendingHistory(profile, expenses, bills, goals, through, RecurringExpenseStore.Current.Plans));
        if (_filter.Account is Guid id && id != Guid.Empty && !profile.FundAccounts.Any(a => a.Id == id))
            _filter = _filter with { Account = null };
        var body = Body();
        var graph = new ContentView();
        var search = new SearchBar {
            AutomationId = "activity-search", Placeholder = L.T("Search transactions"), Text = _filter.Search,
            TextColor = Ink, PlaceholderColor = Muted, CancelButtonColor = Green, BackgroundColor = Colors.White
        };
        var filterButton = Button(L.T("Filters"));
        filterButton.Padding = new Thickness(12, 8);
        filterButton.AutomationId = "activity-filters";
        var controls = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        controls.Add(InputSurface.Wrap(search));
        controls.Add(filterButton, 1);
        var filterCaption = L.T("Filters");
        var filterCount = 0;
        void FilterCaption()
        {
            filterButton.Text = controls.Width is > 0 and < 330
                ? (!_expanded && filterCount > 0 ? filterCount.ToString() : "") : filterCaption;
            filterButton.MinimumWidthRequest = 48;
            filterButton.ImageSource = AppIcons.Source(_expanded ? AppIcons.Close : AppIcons.Plans, Green);
            SemanticProperties.SetDescription(filterButton, filterCaption);
            ToolTipProperties.SetText(filterButton, filterCaption);
        }
        controls.SizeChanged += (_, _) => FilterCaption();
        var form = new ContentView();
        var count = Text("", 16, Ink, true);
        count.AutomationId = "activity-results";
        var list = Stack();
        list.Spacing = 7;
        var footer = new PagingFooter();
        var scroll = Scroll(body);
        body.Add(graph);
        body.Add(Columns(342, RangeNavigation(period, today), controls));
        body.Add(form);
        body.Add(count);
        body.Add(list);
        body.Add(footer);
        ActivityMatch[] matches = [];
        void PageResults()
        {
            list.Clear();
            _page = Math.Clamp(_page, 0, Math.Max(0, (matches.Length - 1) / PageSize));
            var first = _page * PageSize;
            DateOnly? last = null;
            foreach (var match in matches.Skip(first).Take(PageSize))
            {
                var entry = match.Row.Entry;
                if (entry.Date != last || entry.MonthOnly)
                {
                    var date = Text(entry.MonthOnly ? L.Month(entry.Date) : L.Date(entry.Date), 13, Muted, true);
                    date.Margin = new Thickness(2, 6, 0, 1);
                    list.Add(date);
                    last = entry.MonthOnly ? null : entry.Date;
                }
                list.Add(TransactionRow(match, profile));
            }
            footer.UpdateRange(first, Math.Min(PageSize, matches.Length - first), matches.Length);
        }
        void Refresh()
        {
            matches = _filter.Apply(current.Value).ToArray();
            var filters = (_range == null ? 1 : 0) + _filter.Kinds.Count + new object?[] { _filter.Account, _filter.Shop,
                _filter.Category, _filter.Product, _filter.Group, _filter.Budget, _filter.Minimum, _filter.Maximum }.Count(v => v != null);
            graph.Content = _range is { Calendar: false } && filters == 0 && string.IsNullOrWhiteSpace(_filter.Search)
                && (!period.AwaitingFirstSalary || through == today)
                ? ActivityChart.Remaining(period, spending)
                : ActivityChart.Filtered(matches, _filter);
            filterCount = filters;
            filterCaption = _expanded ? L.T("Close") : filters == 0 ? L.T("Filters") : L.F($"Filters ({filters})");
            FilterCaption();
            count.Text = matches.Length == 0 ? L.T("No transactions match these filters.") : L.F($"{matches.Length} transactions");
            PageResults();
        }
        void ShowFilters(bool open)
        {
            _expanded = form.IsVisible = open;
            form.Content = open ? FilterFields(profile, history.Value, today, (query, advanced, useCurrent) => {
                _page = 0;
                _advanced = advanced;
                if (useCurrent) _range = new();
                else if (query.From != _filter.From || query.Until != _filter.Until) _range = null;
                _filter = query;
                _expanded = false;
                Render();
            }) : null;
            Refresh();
        }
        filterButton.Clicked += async (_, _) => {
            ShowFilters(!_expanded);
            if (_expanded) await scroll.ScrollToAsync(controls, ScrollToPosition.Start, false);
        };
        search.TextChanged += (_, args) => {
            _filter = _filter with { Search = args.NewTextValue ?? "" };
            _page = 0;
            Refresh();
        };
        footer.PageRequested += delta => {
            _page += delta; PageResults();
            Dispatcher.Dispatch(async () => await scroll.ScrollToAsync(count, ScrollToPosition.Start, false));
        };
        ShowFilters(_expanded);
        PageBody = scroll;
    }

    private Grid RangeNavigation(SpendingPeriod period, DateOnly today)
    {
        var bar = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        void Select(ActivityRange range)
        {
            _range = range;
            _page = 0;
            _expanded = false;
            Render();
        }
        Button Arrow(int direction)
        {
            var previous = direction < 0;
            var button = Button("", () => {
                if (_range != null) Select(_range.Move(period, today, direction));
                return Task.CompletedTask;
            });
            button.AutomationId = previous ? "activity-previous" : "activity-next";
            button.ImageSource = AppIcons.Source(previous ? AppIcons.Previous : AppIcons.Next, Green);
            button.WidthRequest = 48;
            button.Padding = 10;
            button.IsEnabled = _range != null && (previous ? period.Start > new DateOnly(1900, 1, 1) : period.End < today);
            SemanticProperties.SetDescription(button, L.T(previous ? "Previous period" : "Next period"));
            return button;
        }
        var choices = new List<string> { L.T("Spending period"), L.T("Calendar month") };
        var selected = _range == null ? 2 : _range.Calendar ? 1 : 0;
        if (_range == null) choices.Add(L.T(_filter.From == null && _filter.Until == null ? "All time" : "Custom dates"));
        else
        {
            choices[selected] = L.T(_range.Calendar ? "Month" : "Period") + " · " + L.Month(period.ReportMonth, "MMM yyyy");
            if (_range.Anchor != null) choices.Add(L.T("Current spending period"));
        }
        var picker = new Picker { ItemsSource = choices, SelectedIndex = selected, TextColor = Ink,
            AutomationId = "activity-range", HorizontalTextAlignment = TextAlignment.Center, FontSize = 14, MinimumWidthRequest = 0 };
        picker.SelectedIndexChanged += (_, _) => {
            var index = picker.SelectedIndex;
            if (index < 0 || index == selected) return;
            Select(index == 2 ? new ActivityRange() : new ActivityRange(index == 1, _range?.Anchor == null ? null : period.ReportMonth));
        };
        bar.Add(Arrow(-1));
        bar.Add(InputSurface.Wrap(picker), 1);
        bar.Add(Arrow(1), 2);
        return bar;
    }

    private Guid? DisplayAccount(MoneyMovement entry) => _filter.Account is Guid selected
        ? (selected == Guid.Empty ? null : selected) : entry.Legs.FirstOrDefault().Account;

    private View TransactionRow(ActivityMatch match, FinanceProfile profile)
    {
        var row = match.Row;
        var e = row.Entry;
        var account = DisplayAccount(e);
        var look = AccountPresentation.Look(profile,account);
        var tint = AccountPresentation.Tint(look);
        var icon = new Border {
            StrokeThickness = 0, WidthRequest = 36, HeightRequest = 36, VerticalOptions = LayoutOptions.Center,
            BackgroundColor = tint.WithAlpha(.1f),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Content = new Image { Source = AccountPresentation.Icon(look), Margin = 7 }
        };
        var kind = KindLabel(e.Kind);
        var name = e.Kind == MovementKind.Transfer || string.IsNullOrWhiteSpace(e.Name) ? kind : e.Name;
        var title = Text(name, 15, tint, true);
        var description = e.Kind == MovementKind.Transfer ? kind : kind + " · " + row.Accounts;
        var labels = row.Tags.Select(t => t.Budget ?? t.Category).Distinct().ToArray();
        var sub = e.Legs.Length > 1
            ? AccountPresentation.Names(profile,e.Legs.Select(l => l.Account),e.Kind == MovementKind.Bill ? " + " : " → ",12)
            : Text(description, 12, Muted);
        var item = Stack(title,AccountPresentation.WithGroup(sub,tint,e.Legs.Any(l => AccountPresentation.Shared(l.Account))));
        item.Spacing = 2;
        if (labels.Length > 0) item.Add(Text(string.Join(" · ", labels), 12, tint));
        else if (e.Invoice != null) item.Add(Text(e.Note, 12, Muted));
        var value = match.Change == 0 ? "↔ " + L.Money(e.Amount) : ActivityChart.Signed(match.Change);
        var amount = Text(value, 15, match.Change > 0 ? Green : match.Change == 0 ? Muted : Ink, true);
        amount.VerticalOptions = LayoutOptions.Center;
        if (e.Kind == MovementKind.Salary || e.Receipt?.IsEarnings == true) IncomeVisibility.Protect(amount);
        var grid = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        grid.Add(icon); grid.Add(item, 1); grid.Add(amount, 2);
        var card = Card(grid);
        card.Stroke = tint.WithAlpha(.32f);
        card.Padding = new Thickness(12, 10);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Details(match);
        card.GestureRecognizers.Add(tap);
        SemanticProperties.SetHint(card, L.T("Transaction details"));
        return card;
    }

    private async Task Details(ActivityMatch match)
    {
        var row = match.Row;
        var e = row.Entry;
        var form = new FinanceFormPage(L.T("Transaction details"));
        var profile = PersonalFinances.Instance.Profile;
        var tint = AccountPresentation.Tint(AccountPresentation.Look(profile,DisplayAccount(e)));
        var date = e.MonthOnly ? L.Month(e.Date) : L.Date(e.Date);
        form.Form.Add(Text(e.Name, 21, tint, true));
        form.Form.Add(Text($"{date} · {KindLabel(e.Kind)}", 15, Muted));
        var amount = Text(L.Money(e.Amount), 26, Green, true);
        form.Form.Add(e.Kind == MovementKind.Salary || e.Receipt?.IsEarnings == true ? IncomeVisibility.Protect(amount) : amount);
        if (e.Legs.Length > 1)
        {
            foreach (var leg in e.Legs)
            {
                var account = AccountPresentation.Name(profile,leg.Account);
                var color = AccountPresentation.Tint(AccountPresentation.Look(profile,leg.Account));
                form.Form.Add(AccountPresentation.WithGroup(Text($"{account} · {ActivityChart.Signed(leg.Amount)}",15,color),
                    color,AccountPresentation.Shared(leg.Account)));
            }
        }
        else form.Form.Add(AccountPresentation.WithGroup(Text(row.Accounts,15,tint),tint,AccountPresentation.Shared(e.Legs.FirstOrDefault().Account)));
        if (e.Note.Length != 0 && e.Note != e.Name) form.Form.Add(Text(e.Note, 14, Muted));
        if (e.Purchase is { IsPlannedPayment: false } t)
        {
            foreach (var item in t.Items)
                form.Form.Add(Text($"{item.ProductName} · {ProductSpending.CategoryOf(t, item)} · {L.Money(item.AmountChf)}"));
            if (t.Fees.Service > 0) form.Form.Add(Text(L.T("Service fee") + " · " + L.Money(t.Fees.Service), 14, Muted));
            if (t.Fees.Delivery > 0) form.Form.Add(Text(L.T("Delivery fee") + " · " + L.Money(t.Fees.Delivery), 14, Muted));
            form.Form.Add(Button(L.T("Edit expense"), () => ExpenseEditor.Open(form, CloseDetails, t), true));
        }
        else if (e.Receipt is { } p)
            form.Form.Add(Button(L.T("Edit"), () => MoneyReceivedView.Edit(form, CloseDetails, p), true));
        else if (e.Invoice is { } f)
            form.Form.Add(Button(L.T("Edit payment date"), () => MonthlyFixedCostEditor.PaymentDate(form, f.ItemId, f.Month, CloseDetails), true));
        await Navigation.PushModalAsync(new NavigationPage(form));

        void CloseDetails() => Dispatcher.Dispatch(async () => {
            if (Navigation.ModalStack.LastOrDefault() is NavigationPage modal && modal.RootPage == form)
                await Navigation.PopModalAsync();
            Render();
        });
    }
}
