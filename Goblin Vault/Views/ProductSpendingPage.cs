using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class ProductSpendingPage : FinancePage
{
    protected override string SectionRoute => "analytics";
    private DateOnly _month;
    private int _period;
    private string? _merchant, _category;
    private bool _byShop;
    private bool _byProductGroup;
    private bool? _filtersExpanded;
    private int _visible = 60;
    private string _search = "";
    private VerticalStackLayout _list = Stack();

    private ExpensePeriodLedger _ledger = null!;

    public ProductSpendingPage()
    {
        _month = SpendingPeriod.For(PersonalFinances.Instance.Profile, DateOnly.FromDateTime(DateTime.Today)).ReportMonth;
        RefreshOnLedgerChanges(this, Render);
    }

    private IEnumerable<Transaction> Expenses() => FinanceWorkspaceService.Instance.Transactions
        .Where(t => _period == 2 || (_period == 1 ? _ledger.MonthFor(t).Year == _month.Year : _ledger.MonthFor(t) == _month));
    private string PeriodLabel => _period == 1 ? _month.Year.ToString() : L.Month(_month);

    private void Render()
    {
        Prepare(this, L.T("Analytics"));
        var body = Body();
        _ledger = new(PersonalFinances.Instance.Profile);
        var choices = new[] { L.T("Spending period"), L.T("Year"), L.T("All time") };
        var period = new Picker { TextColor = Ink, AutomationId = "product-period", ItemsSource = choices, SelectedIndex = _period };
        period.SelectedIndexChanged += (_, _) => {
            if (period.SelectedIndex < 0 || _period == period.SelectedIndex) return;
            _period = period.SelectedIndex; _visible = 60; Render();
        };
        SemanticProperties.SetDescription(period, L.T("Period"));
        var periodField = InputSurface.Wrap(period);
        body.Add(_period == 2 ? periodField : Columns(260, periodField,
            PeriodNavigation(PeriodLabel, () => Move(-1), () => Move(1), _period == 1)));
        if (_period == 0 && _ledger.DatesLabel(_month) is { Length: > 0 } dates) body.Add(Text(dates, 14, Muted));
        var available = Expenses().Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment).ToArray();
        Action? updateFilters = null;
        View FilterField(string title, IEnumerable<string> values, string? selected, Action<string?> set)
        {
            var options = values.Where(s => !string.IsNullOrWhiteSpace(s)).Append(selected ?? "").Where(s => s.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            var picker = new Picker { ItemsSource = new[] { L.T("All") }.Concat(options).ToArray(),
                SelectedIndex = selected is null ? 0 : options.FindIndex(s => s.Equals(selected, StringComparison.CurrentCultureIgnoreCase)) + 1, TextColor = Ink };
            picker.SelectedIndexChanged += (_, _) => { set(picker.SelectedIndex <= 0 ? null : options[picker.SelectedIndex - 1]); updateFilters?.Invoke(); _visible = 60; RenderList(); };
            return Field(L.T(title), picker);
        }
        var shops = FilterField("Shop or payee", available.Select(t => t.Merchant), _merchant, v => _merchant = v);
        var categories = FilterField("Category", available.SelectMany(ProductSpending.Groups).Select(p => p.CategoryName), _category, v => _category = v);
        var search = new SearchBar { Placeholder = L.T("Search products"), Text = _search, TextColor = Ink,
            PlaceholderColor = Muted, BackgroundColor = Colors.White, CancelButtonColor = Green };
        search.TextChanged += (_, e) => { _search = e.NewTextValue ?? ""; updateFilters?.Invoke(); _visible = 60; RenderList(); };
        var filters = Columns(210, shops, categories, Field(L.T("Product"), search));
        var clear = Button(L.T("Clear filters"), () => {
            _merchant = _category = null; _search = ""; _visible = 60; Render(); return Task.CompletedTask;
        });
        Task SelectMode(bool shopsSelected)
        {
            _byShop = shopsSelected; RenderList(); return Task.CompletedTask;
        }
        var categoryMode = Button(L.T("By category"), () => SelectMode(false));
        var shopMode = Button(L.T("By shop"), () => SelectMode(true));
        void ShowMode()
        {
            foreach (var (button, selected) in new[] { (categoryMode, !_byShop), (shopMode, _byShop) })
            {
                button.BackgroundColor = selected ? Green : Color.FromArgb("#EAF0E8");
                button.TextColor = selected ? Colors.White : Green;
            }
        }
        categoryMode.Clicked += (_, _) => ShowMode();
        shopMode.Clicked += (_, _) => ShowMode();
        ShowMode();
        var filterFields = Stack(filters, clear);
        clear.HorizontalOptions = LayoutOptions.Start;
        var toggle = Button(L.T("Filters"), () => {
            _filtersExpanded = !filterFields.IsVisible; updateFilters?.Invoke(); return Task.CompletedTask;
        });
        toggle.ImageSource = AppIcons.Source(AppIcons.Plans, Green);
        var chartModes = new Grid { ColumnSpacing = 6, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Auto) } };
        categoryMode.Padding = shopMode.Padding = new Thickness(6, 8);
        toggle.Padding = new Thickness(10, 8);
        var filterCard = Card(chartModes, filterFields);
        filterCard.Padding = new Thickness(10);
        chartModes.Add(categoryMode); chartModes.Add(shopMode, 1); chartModes.Add(toggle, 2);
        updateFilters = () => {
            var count = (_merchant is null ? 0 : 1) + (_category is null ? 0 : 1) + (string.IsNullOrWhiteSpace(_search) ? 0 : 1);
            filterFields.IsVisible = _filtersExpanded ?? filterCard.Width >= 640;
            clear.IsVisible = count > 0;
            var caption = filterFields.IsVisible ? L.T("Hide filters") : count == 0 ? L.T("Filters") : L.F($"Filters ({count})");
            toggle.Text = filterCard.Width < 530 ? (count > 0 ? count.ToString() : "") : caption;
            toggle.MinimumWidthRequest = 48;
            toggle.BackgroundColor = filterFields.IsVisible ? Sage : Colors.White;
            SemanticProperties.SetDescription(toggle, caption);
            ToolTipProperties.SetText(toggle, caption);
        };
        filterCard.SizeChanged += (_, _) => updateFilters();
        updateFilters(); body.Add(filterCard);
        _list = Stack(); body.Add(_list);
        PageBody = Scroll(body); RenderList();
    }

    private Task Move(int delta)
    {
        _month = _period == 0 ? _month.AddMonths(delta) : _month.AddYears(delta);
        _visible = 60; Render(); return Task.CompletedTask;
    }

    private void RenderList()
    {
        _list.Clear();
        IEnumerable<ProductPurchase> Purchases() => ProductSpending.Filter(Expenses(), _merchant, _category, _search);
        var purchasesInScope = Purchases().ToArray();
        var report = ProductSpending.BuildFiltered(purchasesInScope, _byProductGroup);
        var chart = SpendingPie.Chart(this, Purchases, _byShop, _period == 2 ? L.T("All time") : PeriodLabel);
        chart.AutomationId = "expense-category-chart";
        _list.Add(chart);
        if (report.Unitemized.Count > 0)
            _list.Add(Card(WithActions(Info(Text(L.F($"Products not recorded: {L.Money(report.UnitemizedAmount)}"), 18, bold: true), L.T("These expenses count in your overall spending, but are missing from the product totals. Add product names to include them.")),
                Button(L.T("Add missing products"), () => OpenDetails(null)))));
        var grouping = new Switch { IsToggled = _byProductGroup };
        SemanticProperties.SetDescription(grouping, L.T("Group similar products"));
        grouping.Toggled += (_, e) => { _byProductGroup = e.Value; _visible = 60; RenderList(); };
        _list.Add(Actions(Text(L.T("Group similar products"), 16, bold: true), grouping));
        var rows = report.Products.ToArray();
        foreach (var product in rows.Take(_visible))
        {
            var entries = product.Purchases.Count;
            var shopCount = product.Purchases.Select(p => p.Expense.Merchant).Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
            var heading = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
            heading.Add(Text(product.Name, 18, bold: true));
            heading.Add(Text(L.Money(product.Amount), 18, Green, true), 1);
            var view = Button(L.T("View purchases"), () => OpenDetails(product.Key));
            _list.Add(Card(WithActions(Stack(heading, Text(L.F($"{entries} purchase(s) · {shopCount} shop(s)"), 14, Muted)), view)));
        }
        if (rows.Length == 0) _list.Add(Text(L.T("No products found for this period. Add a product when logging an expense, or update an older expense."), 14, Muted));
        if (rows.Length > _visible) _list.Add(Button(L.T("Show more"), () => { _visible += 60; RenderList(); return Task.CompletedTask; }));
    }

    private Task OpenDetails(string? key)
    {
        ProductReport Report() => ProductSpending.BuildFiltered(ProductSpending.Filter(Expenses(), _merchant, _category, _search), _byProductGroup);
        var title = key is null ? L.T("Products not recorded") : Report().Products.FirstOrDefault(p => p.Key == key)?.Name ?? L.T("Product purchases");
        IEnumerable<ProductPurchase> Purchases()
        {
            var report = Report();
            return key is null ? report.Unitemized.Select(t => new ProductPurchase(t, t.AmountChf)) : report.Products.FirstOrDefault(p => p.Key == key)?.Purchases ?? [];
        }
        return ShowPurchases(this, title, _period == 2 ? L.T("All time") : PeriodLabel, Purchases);
    }

    internal static Task ShowPurchases(ContentPage owner, string title, string period, Func<IEnumerable<ProductPurchase>> source)
    {
        var page = new VaultPage();
        int index = 0;
        void RenderDetails()
        {
            Prepare(page, title);
            var body = Body(); body.Add(Text(period, 16, Muted));
            var purchases = source().GroupBy(p => p.Expense.Id)
                .Select(g => new ProductPurchase(g.First().Expense, g.Sum(p => p.Amount)) { Items = g.SelectMany(p => p.Items).ToArray() })
                .OrderByDescending(p => p.Expense.Date).ThenByDescending(p => p.Expense.CreatedAt).ThenBy(p => p.Expense.Id).ToArray();
            body.Add(Text(L.Money(purchases.Sum(p => p.Amount)), 24, Green, true));
            const int size = 10;
            index = Math.Clamp(index, 0, Math.Max(0, (purchases.Length - 1) / size));
            var rows = purchases.Skip(index * size).Take(size).ToArray();
            foreach (var purchase in rows)
            {
                var expense = purchase.Expense;
                var card = Card(Text($"{expense.Merchant} · {expense.DateDisplay}", 18, bold: true),
                    Text(L.Money(purchase.Amount), 20, Green, true));
                if (purchase.Items.Count > 0) ((VerticalStackLayout)card.Content!).Add(Text(string.Join(" · ", purchase.Items.Select(i => i.ProductName)), 14, Muted));
                if (!string.IsNullOrWhiteSpace(expense.Description)) ((VerticalStackLayout)card.Content!).Add(Text(expense.Description, 14, Muted));
                ((VerticalStackLayout)card.Content!).Add(Button(L.T("Edit expense"), () => ExpenseEditor.Open(page, RenderDetails, expense)));
                body.Add(card);
            }
            if (rows.Length == 0) body.Add(Text(L.T("No spending matches these filters."), 14, Muted));
            var pager = new PagingFooter();
            pager.UpdateRange(index * size, rows.Length, purchases.Length);
            pager.PageRequested += delta => { index += delta; RenderDetails(); };
            body.Add(pager);

            page.SetSurface(Scroll(body));
        }
        RefreshWithAccount(page, RenderDetails);
        page.Appearing += (_, _) => RenderDetails();
        return owner.Parent is NavigationPage ? owner.Navigation.PushAsync(page) : owner.Navigation.PushModalAsync(new NavigationPage(page));
    }
}
