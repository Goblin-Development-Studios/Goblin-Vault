using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class MonthReportPage : YearOverviewPage
{
    protected override string SectionRoute => "month";
    public MonthReportPage() : base(false) { }
}

public class YearOverviewPage : FinancePage
{
    protected override string SectionRoute => "year";
    private const double MonthGap = 12, MinimumMonthWidth = 300;
    private double _monthWidth = 340;
    private static readonly Color MonthColor = Color.FromArgb("#DAEAE2");
    private static readonly Color PaidColor = Color.FromArgb("#DCEEDC");
    private static readonly Color TotalColor = Color.FromArgb("#EEF1EC");
    private int _year, _month;
    private DateOnly _lastCurrent;
    private readonly bool _wholeYear;
    private bool _categories;
    private ScrollView? _sheet;
    private double _scrollX, _scrollY;
    private bool _focusMonth = true;

    private static DateOnly CurrentMonth => SpendingPeriod.For(PersonalFinances.Instance.Profile, DateOnly.FromDateTime(DateTime.Today)).ReportMonth;
    public YearOverviewPage() : this(true) { }
    protected YearOverviewPage(bool wholeYear)
    {
        _wholeYear = wholeYear;
        _lastCurrent = CurrentMonth; _year = _lastCurrent.Year; _month = _lastCurrent.Month;
        Prepare(this, L.T("Analytics")); RefreshWithAccount(this, Render);
    }

    internal void FollowSelection(YearOverviewPage source)
    {
        _year = source._year; _month = source._month;
        _focusMonth = true; _scrollY = 0; Render();
    }
    protected override void OnAppearing() { base.OnAppearing(); RenderIfChanged(Render); }
    private IReadOnlyList<YearReportRow> Report() => YearReport.Build(PersonalFinances.Instance,
        PaymentPlanService.Instance.Book, FinanceWorkspaceService.Instance.Transactions, _year, SavingsGoalService.Instance.Movements, RecurringExpenseStore.Current.Plans);
    private void ChangeYear(int year)
    {
        _year = Math.Clamp(year, 1900, 9998);
        var rows = Report();
        _month = _year == CurrentMonth.Year ? CurrentMonth.Month
            : Enumerable.Range(1, 12).FirstOrDefault(m => rows.Any(r => !r.IsSection && !r.IsTotal && r.Values[m - 1] is > 0), 1);
        _scrollY = 0; _focusMonth = true; Render();
    }
    private void Render()
    {
        Prepare(this, L.T("Analytics"));
        var active = CurrentMonth;
        if (active != _lastCurrent && _year == _lastCurrent.Year && _month == _lastCurrent.Month)
        {
            _year = active.Year; _month = active.Month; _focusMonth = true;
        }
        _lastCurrent = active;
        var rows = Report();
        var top = new VerticalStackLayout { Padding = new Thickness(16, 12, 16, 8), Spacing = 6 };
        var previous = CompactButton("Previous year", () => { ChangeYear(_year - 1); return Task.CompletedTask; });
        var next = CompactButton("Next year", () => { ChangeYear(_year + 1); return Task.CompletedTask; });
        previous.AutomationId = "year-previous"; next.AutomationId = "year-next";
        foreach (var button in new[] { previous, next }) { button.Text = ""; button.WidthRequest = 44; }
        var year = Text(_year.ToString(), 19, bold: true); year.VerticalOptions = LayoutOptions.Center;
        var monthPicker = new Picker { TextColor = Ink, FontSize = 14,
            ItemsSource = Enumerable.Range(1, 12).Select(m => L.Month(new(_year, m, 1), "MMMM")).ToArray(),
            SelectedIndex = _month - 1, MinimumWidthRequest = 0, AutomationId = "year-month-picker" };
        SemanticProperties.SetDescription(monthPicker, L.T("Month"));
        monthPicker.SelectedIndexChanged += async (_, _) => {
            if (monthPicker.SelectedIndex < 0) return;
            _month = monthPicker.SelectedIndex + 1;
            if (_wholeYear && _sheet is not null) await _sheet.ScrollToAsync((_month - 1) * (_monthWidth + MonthGap), _scrollY, false);
            else { _scrollY = 0; Render(); }
        };
        var categories = CompactButton(_categories ? "Hide categories" : "Show categories", () => { _categories = !_categories; Render(); return Task.CompletedTask; });
        var guide = CompactButton("How to read this", ShowGuide);
        guide.Text = ""; guide.ImageSource = AppIcons.Source(AppIcons.Info); guide.WidthRequest = 44;
        SemanticProperties.SetDescription(guide, L.T("How to read this"));
        ToolTipProperties.SetText(guide, L.T("How to read this"));
        if (!_wholeYear)
        {
            categories.Text = ""; categories.ImageSource = AppIcons.Source(AppIcons.Categories); categories.WidthRequest = 44;
            categories.BackgroundColor = _categories ? PaidColor : TotalColor;
        }
        var yearControls = new Grid { ColumnSpacing = 6,
            ColumnDefinitions = { new(44), new(GridLength.Auto), new(44), new(GridLength.Star) } };
        yearControls.Add(previous);
        yearControls.Add(year, 1);
        yearControls.Add(next, 2);
        yearControls.Add(CompactButton("This year", () => { ChangeYear(CurrentMonth.Year); return Task.CompletedTask; }), 3);
        var monthControls = new Grid { ColumnSpacing = 6,
            ColumnDefinitions = { new(GridLength.Star), new(_wholeYear ? new GridLength(1.2, GridUnitType.Star) : new GridLength(44)), new(44) } };
        monthControls.Add(InputSurface.Wrap(monthPicker));
        monthControls.Add(categories, 1);
        monthControls.Add(guide, 2);
        top.Add(Columns(278, yearControls, monthControls));
        if (_wholeYear) top.Add(YearTotals(rows));
        if (PersonalFinances.Instance.Profile.HistoricalSavings.Any(s => s.Month.Year == _year))
            top.Add(Text(L.T("Imported plan · includes forecasts"), 12, Muted));

        var months = _wholeYear ? Enumerable.Range(1, 12).ToArray() : [_month];
        var headers = new Grid { ColumnSpacing = MonthGap };
        var table = new Grid { ColumnSpacing = MonthGap, RowSpacing = 0, AutomationId = "year-worksheet" };
        var ledger = new ExpensePeriodLedger(PersonalFinances.Instance.Profile);
        foreach (var m in months)
        {
            headers.ColumnDefinitions.Add(new(_wholeYear ? new GridLength(_monthWidth) : GridLength.Star));
            table.ColumnDefinitions.Add(new(_wholeYear ? new GridLength(_monthWidth) : GridLength.Star));
            var title = Text(L.Month(new(_year, m, 1), "MMMM"), 19, bold: true);
            title.VerticalOptions = LayoutOptions.Center;
            var dates = ledger.DatesLabel(new(_year, m, 1));
            var caption = new VerticalStackLayout { Spacing = 0, Children = { title } };
            if (dates.Length != 0) caption.Add(Text(dates, 12, Muted));
            headers.Add(new Border { Content = caption, BackgroundColor = MonthColor, Stroke = Line,
                Padding = new Thickness(10, 8), StrokeThickness = 1 }, headers.ColumnDefinitions.Count - 1);
        }
        BuildWorksheet(table, rows, months);
        var header = new ScrollView { Orientation = _wholeYear ? ScrollOrientation.Horizontal : ScrollOrientation.Neither,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = headers, InputTransparent = true };
        var sheet = new ScrollView { Orientation = _wholeYear ? ScrollOrientation.Both : ScrollOrientation.Vertical,
            HorizontalScrollBarVisibility = _wholeYear ? ScrollBarVisibility.Always : ScrollBarVisibility.Never,
            Content = table, AutomationId = "year-sheet-scroll" };
        _sheet = sheet;
        sheet.Scrolled += async (_, e) => {
            if (_sheet != sheet) return;
            _scrollX = e.ScrollX; _scrollY = e.ScrollY;
            await header.ScrollToAsync(e.ScrollX, 0, false);
        };
        var paper = new Grid { Margin = new Thickness(16, 0, 16, 12), RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        paper.Add(header); paper.Add(sheet, 0, 1);
        var layout = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        var position = _focusMonth ? _month - 1 : _scrollX / (_monthWidth + MonthGap);
        var y = _scrollY;
        _focusMonth = false;
        var loaded = false;
        void RestorePosition(double column, double offset)
        {
            sheet.Dispatcher.Dispatch(async () => {
                if (_sheet != sheet || !sheet.IsLoaded) return;
                var x = _wholeYear ? column * (_monthWidth + MonthGap) : 0;
                await sheet.ScrollToAsync(x, offset, false);
                await header.ScrollToAsync(sheet.ScrollX, 0, false);
            });
        }
        layout.SizeChanged += (_, _) => {
            if (layout.Width <= 0) return;
            var margin = _wholeYear ? Gutter(layout.Width) : Inset(layout.Width, 740);
            top.Padding = new Thickness(margin, 12, margin, 10);
            paper.Margin = new Thickness(margin, 0, margin, 12);
            // Use the same measured width for the fixed headings and scrollable
            // cells. Preserve the first visible month when a window changes size.
            var available = Math.Max(1, Math.Floor(layout.Width) - paper.Margin.HorizontalThickness);
            if (!_wholeYear)
            {
                paper.WidthRequest = available;
                headers.ColumnDefinitions[0].Width = table.ColumnDefinitions[0].Width = new GridLength(available);
                return;
            }
            var count = Math.Clamp((int)((available + MonthGap) / (MinimumMonthWidth + MonthGap)), 1, months.Length);
            var width = (available - (count - 1) * MonthGap) / count;
            if (loaded && Math.Abs(width - _monthWidth) < .01) return;
            if (loaded)
            {
                position = _scrollX / (_monthWidth + MonthGap);
                y = _scrollY;
            }
            _monthWidth = width;
            for (var i = 0; i < months.Length; i++)
                headers.ColumnDefinitions[i].Width = table.ColumnDefinitions[i].Width = new GridLength(width);
            if (loaded) RestorePosition(position, y);
        };
        if (!_wholeYear) paper.HorizontalOptions = LayoutOptions.Center;
        layout.Add(top); layout.Add(paper, 0, 1);
        sheet.Loaded += (_, _) => {
            if (loaded) return;
            loaded = true;
            RestorePosition(position, y);
        };
        PageBody = layout;
    }

    private void BuildWorksheet(Grid table, IReadOnlyList<YearReportRow> rows, int[] months)
    {
        double height = _wholeYear ? 34 : 46;
        void LineOf(Func<int, View> create, double? rowHeight = null, bool autoHeight = false)
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new(autoHeight ? GridLength.Auto : new GridLength(rowHeight ?? height)));
            for (var column = 0; column < months.Length; column++) table.Add(create(months[column]), column, row);
        }
        void Gap() => LineOf(_ => new BoxView { Color = Canvas }, 8);
        void Heading(string label) => LineOf(_ => PlainRow(L.T(label), "", true, TotalColor), 30);
        void Summary(string label, Func<int, decimal?> amount, Color? fill = null) =>
            LineOf(m => PlainRow(L.T(label), amount(m) is decimal value ? L.Number(value) : "—", true, fill ?? TotalColor, label == "Total income"));
        decimal Value(string label, int m) => rows.FirstOrDefault(r => (r.IsTotal || r.IsBuiltIn) && r.Label == label)?.Values[m - 1] ?? 0;
        void Group(string title, Func<int, YearReportRow[]> select, string total, Func<int, decimal?>? sum = null)
        {
            Heading(title);
            var lists = months.ToDictionary(m => m, select);
            var length = Math.Max(1, lists.Values.Max(a => a.Length));
            for (var i = 0; i < length; i++)
            {
                var index = i;
                LineOf(m => index < lists[m].Length ? ItemRow(lists[m][index], m, height) : PlainRow("", ""));
            }
            Summary(total, sum ?? (m => Value(total, m))); Gap();
        }
        LineOf(_ => PlainRow(L.T("Description"), L.Currency, true), 28);
        Group("Income", m => rows.Where(r => (r.IncomeId.HasValue || r.IsBuiltIn && r.Label is "Money received" or "Earnings") && r.Values[m - 1].HasValue).ToArray(), "Total income");
        var monthlyPayments = rows.Where(r => r.IsMonthlyPayment).ToArray();
        decimal ScheduledMonthly(int m) => monthlyPayments.Sum(r => r.Values[m - 1] ?? 0);
        Group("Fixed costs", m => rows.Where(r => r.FixedCostId.HasValue && !r.IsSubscription && r.Values[m - 1].HasValue ||
            r.IsMonthlyPayment && r.Values[m - 1] is > 0).ToArray(), "Total fixed costs",
            m => Value("Total fixed costs", m) + ScheduledMonthly(m));
        Group("Subscriptions", m => rows.Where(r => r.IsSubscription && r.Values[m - 1].HasValue).ToArray(), "Total subscriptions");
        Group("Recurring expenses", m => rows.Where(r => r.RepeatId.HasValue && r.Values[m - 1].HasValue).ToArray(), "Total recurring expenses");
        var saving = rows.Where(r => r.IsSavingAllocation).ToList();
        var extraSaving = Enumerable.Range(1, 12).Select(m => (decimal?)(Value("Goal-saving plan", m)
            - saving.Sum(r => r.Values[m - 1] ?? 0))).ToArray();
        if (extraSaving.Any(v => v > 0)) saving.Add(new("Goal-saving plan", extraSaving, IsBuiltIn: true));
        if (saving.Count > 0)
        {
            Heading("Saving set-asides");
            var lists = months.ToDictionary(m => m, m => saving.Where(r => r.Values[m - 1].HasValue && (r.IsSavingAllocation || r.Values[m - 1] != 0)).ToArray());
            for (var i = 0; i < Math.Max(1, lists.Values.Max(a => a.Length)); i++)
            {
                var index = i;
                LineOf(m => index < lists[m].Length ? ItemRow(lists[m][index], m, height) : PlainRow("", ""));
            }
            Summary("Total planned set-asides", m => Value("Goal-saving plan", m)); Gap();
        }
        var bills = SectionRows(rows, "BILLS · by due month, paid + upcoming").Where(r => !r.IsTotal && !r.IsMonthlyPayment).ToArray();
        if (rows.Any(r => r.IsBuiltIn && r.Label == "Bill set-asides"))
            Summary("Bill set-asides", m => Value("Bill set-asides", m));
        if (bills.Any(r => r.Values.Any(v => v != 0 && v.HasValue)))
            Group("Upcoming payments", m => bills.Where(r => r.Values[m - 1] != 0 && r.Values[m - 1].HasValue).ToArray(), "Total bills due",
                m => Value("Total bills due", m) - ScheduledMonthly(m));
        Heading("Expenses");
        if (_categories)
        {
            var categories = SectionRows(rows, "EXPENSES · recorded spending").Where(r => !r.IsTotal && !r.IsBuiltIn).ToArray();
            var lists = months.ToDictionary(m => m, m => categories.Where(r => r.Values[m - 1] is > 0).ToArray());
            for (var i = 0; i < lists.Values.Max(a => a.Length); i++)
            {
                var index = i;
                LineOf(m => index < lists[m].Length ? ItemRow(lists[m][index], m, height) : PlainRow("", ""));
            }
        }
        Summary("Everyday expenses", m => Value("Everyday expenses", m));
        if (rows.Any(r => r.RepeatId.HasValue && !r.IsEstimate))
            Summary("Recurring expenses logged", m => Value("Recurring expenses logged", m));
        if (rows.Any(r => r.Label == "Bills marked paid" && r.Total != 0)) Summary("Bills marked paid", m => Value("Bills marked paid", m));
        Summary("Total expenses logged", m => Value("Total expenses logged", m));
        LineOf(m => {
            var button = CompactButton("Open expenses", () => OpenExpenses(m));
            button.BackgroundColor = Colors.White; button.AutomationId = $"year-expenses-{m}"; return button;
        }, _wholeYear ? 38 : 46);
        Gap();
        var transfers = rows.Any(r => r.Label == "Transfers from spending" && r.IsBuiltIn);
        if (transfers) Summary("Transfers from spending", m => Value("Transfers from spending", m));
        if (rows.Any(r => r.Label == "Everyday spending budget" && r.Total != 0))
            Summary("Everyday spending budget", m => Value("Everyday spending budget", m));
        var closing = YearReport.MonthEnds(PersonalFinances.Instance, PaymentPlanService.Instance.Book,
            FinanceWorkspaceService.Instance.Transactions, _year, SavingsGoalService.Instance.Movements, RecurringExpenseStore.Current.Plans);
        var current = CurrentMonth;
        var availableNow = MonthlySpendingMoney.Build(PersonalFinances.Instance, FinanceWorkspaceService.Instance.Transactions,
            PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements, DateOnly.FromDateTime(DateTime.Today), RecurringExpenseStore.Current.Plans).Left;
        LineOf(m => {
            var previous = new DateOnly(_year, m, 1).AddMonths(-1);
            var heading = L.F($"vs. {L.Month(previous, m == 1 ? "MMM yyyy" : "MMM")}");
            return ClosingRow(L.T("Month-end summary"), L.Currency, heading, TotalColor, Muted, true);
        }, autoHeight: true);
        void Compare(Func<DateOnly, string> title, Func<WorksheetMonth, decimal> select, bool remainder = false, bool confirmed = false)
        {
            LineOf(m => {
                var date = new DateOnly(_year, m, 1);
                var label = L.T(title(date));
                decimal? AmountOn(DateOnly period)
                {
                    closing.TryGetValue(period, out var result);
                    if (remainder && period == current)
                        return availableNow + (confirmed ? 0 : result?.PendingIncome ?? 0);
                    if (result == null || (confirmed && period > current)) return null;
                    return select(result);
                }
                var value = AmountOn(date);
                var prior = AmountOn(date.AddMonths(-1));
                var trend = "—";
                var color = Muted;
                if (value is decimal amount && prior is decimal baseline)
                {
                    var delta = amount - baseline;
                    if (delta == 0) trend = "=";
                    else
                    {
                        var arrow = delta > 0 ? "↑ " : "↓ ";
                        trend = arrow + (WorksheetMonth.ComparisonRate(amount, baseline) is decimal rate
                            ? L.Money(Math.Abs(delta)) + " · " + Math.Abs(rate).ToString("P1", L.NumberCulture) : L.Money(Math.Abs(delta)));
                        color = (delta > 0) == remainder ? Green : Color.FromArgb("#9A3731");
                    }
                }
                var row = ClosingRow(label, value.HasValue ? L.Number(value.Value) : "—", trend,
                    remainder ? MonthColor : Colors.White, color, remainder);
                if (confirmed) row.AutomationId = $"year-remaining-{m}";
                return row;
            }, autoHeight: true);
        }
        Compare(_ => "Everyday expenses", m => m.Everyday);
        Compare(_ => "Recurring expenses", m => m.Recurring);
        Compare(_ => "Bills & set-asides", m => m.Commitments);
        Compare(_ => "Total allocated", m => m.TotalAllocated);
        Compare(date => date < current ? "Left at month-end" : "Remaining so far", m => m.ConfirmedRemaining, remainder: true, confirmed: true);
        Compare(_ => "Expected at period end", m => m.Remaining, remainder: true);
        var targets = PersonalFinances.Instance.Profile.HistoricalSavings.Where(s => s.IsTarget && s.Month.Year == _year).ToArray();
        if (targets.Length > 0)
        {
            Gap(); Heading("Saving targets · Excel snapshot");
            var lists = months.ToDictionary(m => m, m => targets.Where(t => t.Month.Month == m).ToArray());
            for (var i = 0; i < lists.Values.Max(a => a.Length); i++)
            {
                var index = i;
                LineOf(m => index < lists[m].Length ? PlainRow(lists[m][index].Name, L.Number(lists[m][index].AmountChf)) : PlainRow("", ""));
                LineOf(m => index < lists[m].Length ? PlainRow(L.T("Remaining in Excel"), lists[m][index].OpenChf is decimal open ? L.Number(open) : "—") : PlainRow("", ""));
            }
        }
    }

    private View ItemRow(YearReportRow row, int month, double height)
    {
        var date = row.SourceMonths?[month - 1] ?? new DateOnly(_year, month, 1);
        var paid = row.Paid?[month - 1];
        var adjusted = row.IncomeAdjusted?[month - 1] == true || row.FixedCostAdjusted?[month - 1] == true;
        var amount = (adjusted ? "• " : "") + L.Number(row.Values[month - 1] ?? 0);
        var invoice = row.InvoiceMonths?[month - 1] ?? date;
        var differentMonth = row.FixedCostId.HasValue && (invoice != new DateOnly(_year, month, 1) || invoice != date);
        var name = differentMonth ? $"{row.DisplayLabel} · {L.Month(invoice, invoice.Year == _year ? "MMM" : "MMM yyyy")}" : row.DisplayLabel;
        if (row.RepeatId.HasValue) name = L.T(row.IsEstimate ? "Planned" : "Logged") + " · " + name;
        var cell = RowGrid(name, paid == true ? PaidColor : row.IsEstimate ? Color.FromArgb("#FFFAEF") : Colors.White);
        if (row.IncomeId.HasValue || row.FixedCostId.HasValue)
        {
            var edit = CompactButton(amount, () => row.Deposits?[month - 1] is IncomeReceipt deposit
                ? IncomeDeposits.Edit(this, deposit.ItemId, date, deposit.Name, deposit.Amount, deposit, Render)
                : row.IncomeId is Guid income ? MonthlyIncomeEditor.Open(this, date, Render, income)
                : MonthlyFixedCostEditor.Open(this, date, Render, row.FixedCostId));
            edit.ImageSource = null; edit.CornerRadius = 0; edit.HeightRequest = height; edit.MinimumHeightRequest = height;
            edit.BackgroundColor = paid == true ? PaidColor : Colors.White; edit.TextColor = Ink; edit.FontSize = 13;
            edit.Padding = new Thickness(4, 0, 8, 0);
            edit.AutomationId = row.IncomeId is Guid id ? $"year-income-{id:N}-{month}" : $"year-fixed-cost-{row.FixedCostId:N}-{month}";
            SemanticProperties.SetDescription(edit, $"{row.DisplayLabel}, {L.Month(date)}, {amount}, {L.T("Edit amount")}");
            if (row.IncomeId.HasValue)
            {
                edit.SetBinding(Microsoft.Maui.Controls.Button.TextProperty, IncomeVisibility.Choose(amount, IncomeVisibility.Mask));
                edit.SetBinding(SemanticProperties.DescriptionProperty, IncomeVisibility.Choose(SemanticProperties.GetDescription(edit),
                    $"{row.DisplayLabel}, {L.Month(date)}, {L.T("Edit amount")}"));
            }
            ToolTipProperties.SetText(edit, L.T(adjusted ? "Adjusted for this month" : "Edit amount"));
            edit.HandlerChanged += (_, _) => AlignAmount(edit);
            cell.Add(edit, 1); if (row.FixedCostId is null) Grid.SetColumnSpan(edit, 2);
        }
        else
        {
            var number = NumberLabel(amount); cell.Add(number, 1);
            if (row.IsBuiltIn && row.Label == "Earnings") IncomeVisibility.Protect(number);
            if (!paid.HasValue) Grid.SetColumnSpan(number, 2);
        }
        if (row.FixedCostId is Guid cost && paid.HasValue)
        {
            var action = L.T(paid.Value ? "Paid · Edit date" : "Mark paid");
            var status = CompactButton("", () => MonthlyFixedCostEditor.PaymentDate(this, cost, date, Render));
            if (paid.Value) status.ImageSource = AppIcons.Source(AppIcons.Check, Green, 21);
            else { status.Text = "☐"; status.FontSize = 21; }
            status.Padding = 0; status.TextColor = Green;
            status.MinimumHeightRequest = Math.Min(48, height);
            status.BackgroundColor = Colors.Transparent; status.BorderWidth = 0;
            status.AutomationId = $"fixed-paid-{cost:N}-{date:yyyy-MM}";
            ToolTipProperties.SetText(status, action);
            SemanticProperties.SetDescription(status, $"{row.DisplayLabel}, {L.Month(date)}, {action}");
            cell.Add(status, 2);
        }
        else if (paid.HasValue)
        {
            var status = Text(paid.Value ? "✓" : "○", 16, paid.Value ? Green : Muted);
            status.HorizontalTextAlignment = TextAlignment.Center; status.VerticalOptions = LayoutOptions.Center;
            var description = L.T(row.IsSavingAllocation ? (paid.Value ? "Set aside" : "Planned") : (paid.Value ? "Paid" : "Unpaid"));
            SemanticProperties.SetDescription(status, description); ToolTipProperties.SetText(status, description);
            cell.Add(status, 2);
        }
        return PaperRow(cell);
    }
    private Grid RowGrid(string name, Color? background = null)
    {
        var grid = new Grid { BackgroundColor = background ?? Colors.White, ColumnSpacing = 0,
            ColumnDefinitions = { new(GridLength.Star), new(100), new(44) } };
        var label = Text(name, 13); label.Padding = new Thickness(8, 0); label.VerticalOptions = LayoutOptions.Center;
        label.LineBreakMode = _wholeYear ? LineBreakMode.TailTruncation : LineBreakMode.WordWrap; ToolTipProperties.SetText(label, name);
        label.BackgroundColor = Colors.Transparent; grid.Add(label); return grid;
    }
    private View PlainRow(string name, string amount, bool strong = false, Color? fill = null, bool income = false)
    {
        var grid = RowGrid(name, fill);
        var label = (Label)grid.Children[0]; label.BackgroundColor = fill ?? Colors.White;
        if (strong) { label.FontAttributes = FontAttributes.Bold; label.FontSize = 12; label.LineBreakMode = LineBreakMode.WordWrap; }
        if (string.IsNullOrEmpty(amount)) Grid.SetColumnSpan(label, 3);
        var number = NumberLabel(amount); if (strong) number.FontAttributes = FontAttributes.Bold;
        if (income && amount != "—") IncomeVisibility.Protect(number);
        grid.Add(number, 1); Grid.SetColumnSpan(number, 2); return PaperRow(grid);
    }
    private static Label NumberLabel(string text)
    {
        var label = Text(text, 13); label.HorizontalTextAlignment = TextAlignment.End;
        label.VerticalOptions = LayoutOptions.Center; label.Padding = new Thickness(4, 0, 8, 0);
        label.LineBreakMode = LineBreakMode.NoWrap; return label;
    }
    private static View ClosingRow(string title, string amount, string comparison, Color fill, Color trendColor, bool bold)
    {
        var grid = new Grid { Padding = new Thickness(8, 6), ColumnSpacing = 6, MinimumHeightRequest = 38, BackgroundColor = fill,
            ColumnDefinitions = { new(new GridLength(1.45, GridUnitType.Star)), new(GridLength.Star), new(GridLength.Star) } };
        var label = Text(title, 13, bold: bold);
        label.VerticalOptions = LayoutOptions.Center;
        var value = Text(amount, 13, bold: bold);
        value.HorizontalTextAlignment = TextAlignment.End;
        value.VerticalOptions = LayoutOptions.Center;
        var trend = Text(comparison, 13, trendColor, true);
        trend.HorizontalTextAlignment = TextAlignment.End;
        trend.VerticalOptions = LayoutOptions.Center;
        grid.Add(label); grid.Add(value, 1); grid.Add(trend, 2);
        return PaperRow(grid);
    }
    private static Border PaperRow(View content) => new() { Content = content, Stroke = Line, StrokeThickness = 0.5, Padding = 0, BackgroundColor = Colors.White };
    private static Button CompactButton(string label, Func<Task> action)
    {
        var button = Button(L.T(label), action); button.MinimumHeightRequest = 48; button.MinimumWidthRequest = 0;
        button.Padding = new Thickness(10, 4); button.FontSize = 13; button.CornerRadius = 10;
        ToolTipProperties.SetText(button, L.T(label)); SemanticProperties.SetDescription(button, L.T(label)); return button;
    }
    private static void AlignAmount(Button button)
    {
#if WINDOWS
        if (button.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Button native)
            native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right;
#elif ANDROID
        if (button.Handler?.PlatformView is Android.Widget.Button native)
            native.Gravity = Android.Views.GravityFlags.Right | Android.Views.GravityFlags.CenterVertical;
#elif IOS || MACCATALYST
        if (button.Handler?.PlatformView is UIKit.UIButton native)
            native.HorizontalAlignment = UIKit.UIControlContentHorizontalAlignment.Right;
#endif
    }
    private static decimal Total(IReadOnlyList<YearReportRow> rows, string label) => rows.Single(r => r.IsTotal && r.Label == label).Total;
    private static IEnumerable<YearReportRow> SectionRows(IReadOnlyList<YearReportRow> rows, string section) =>
        rows.SkipWhile(r => r.Label != section).Skip(1).TakeWhile(r => !r.IsSection);
    private async Task OpenExpenses(int month)
    {
        var date = new DateOnly(_year, month, 1);
        if (Shell.Current is AppShell shell)
        {
            await shell.OpenSectionAsync("expenses");
            if (shell.CurrentPage is ExpensesPage page) page.SelectMonth(date);
        }
    }
    private static Label YearTotals(IReadOnlyList<YearReportRow> rows, bool guide = false)
    {
        var fixedCosts = L.Money(Total(rows, "Total fixed costs") + rows.Where(r => r.IsMonthlyPayment).Sum(r => r.Total));
        var subscriptions = L.Money(Total(rows, "Total subscriptions"));
        var recurring = L.Money(Total(rows, "Total recurring expenses"));
        var everyday = L.Money(Total(rows, "Everyday expenses"));
        string Caption(string income) => L.F($"Year totals · Income {income} · Fixed costs {fixedCosts} · Subscriptions {subscriptions} · Recurring expenses {recurring} · Everyday expenses {everyday}");
        return IncomeVisibility.Protect(Text(Caption(L.Money(Total(rows, "Total income"))), guide ? 16 : 13,
            guide ? Ink : Muted, guide), Caption(IncomeVisibility.Mask));
    }
    private async Task ShowGuide()
    {
        var form = new FinanceFormPage(L.T("How to read this"));
        var rows = Report();
        form.Form.Add(YearTotals(rows, true));
        form.Form.Add(Text(L.T("Tap an income, fixed cost or subscription amount to adjust one month. A green check means paid. A dot marks an adjustment."), 16));
        form.Form.Add(Text(L.T("Recurring expenses show logged purchases and remaining estimates separately. Logging a purchase replaces the estimate. Only actual purchases count in Total expenses logged.")));
        form.Form.Add(Text(L.T("Expenses follow your spending period. Imported expenses keep their original worksheet. The summary deducts expenses, fixed costs, bills, set-asides and net transfers from the income for that period.")));
        form.Form.Add(Text(L.T("The arrows compare consecutive periods. Green means lower costs or more money left. Percentage changes use the previous period as their baseline.")));
        form.Form.Add(Text(L.T("The imported yearly plan includes forecasts. Saving set-asides are separate from spending; their green marks mean set aside. Target balances are the original workbook snapshot, not today's balances.")));
        form.Form.Add(Button(L.T("Close"), () => Navigation.PopModalAsync()));
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
}
