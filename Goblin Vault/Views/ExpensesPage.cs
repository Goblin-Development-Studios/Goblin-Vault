using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Views;

public sealed class ExpensesPage : FinancePage
{
    protected override string SectionRoute => "expenses";
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private string _search = "";
    private bool _review;
    private Guid? _accountFilter; // Empty GUID selects the main account; null shows all.
    private bool _followCurrent = true;
    private static readonly int[] PageSizes = [10, 25, 50];
    private const string PageSizePreference = "expenses-page-size";
    private int _pageSize = Preferences.Get(PageSizePreference, PageSizes[0]);
    private int _pageIndex;
    private Transaction[] _matches = [];
    private Picker _pageSizePicker = null!;
    private PagingFooter _pageFooter = null!;
    private ExpensePeriodLedger _ledger = null!;
    private Dictionary<Guid, PaymentRecord> _payments = [];
    private CollectionView _list = null!;
    private Label _summary = null!;
    private View _empty = null!;
    public ExpensesPage() { Prepare(this, L.T("Activity")); RefreshWithAccount(this, Render); }
    internal void SelectMonth(DateOnly month) { _month = SpendingPeriod.MonthOf(month); _followCurrent = false; _review = false; _search = ""; _pageIndex = 0; Render(); }
    protected override void OnAppearing() { base.OnAppearing(); RenderIfChanged(Render); }
    private void Render()
    {
        Prepare(this, L.T("Activity"));
        var body = Body();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var profile = PersonalFinances.Instance.Profile;
        var active = SpendingPeriod.For(profile, today);
        _ledger = new(profile);
        _payments = PaymentPlanService.Instance.Book.Posted(FinanceWorkspaceService.Instance.Transactions)
            .Where(h => h.Reserve != null && h.FromSavingsChf > 0).ToDictionary(h => h.Id);
        if (_followCurrent && _month != active.ReportMonth) { _month = active.ReportMonth; _pageIndex = 0; }
        var history = FinanceWorkspaceService.Instance.Transactions.Select(_ledger.MonthFor).Append(_month).Distinct().OrderDescending().ToArray();
        var jump = new Picker { TextColor = Ink, ItemsSource = history.Select(m => L.Month(m)).ToArray(),
            SelectedIndex = Array.IndexOf(history, _month), AutomationId = "expense-history-month",
            HorizontalTextAlignment = TextAlignment.Center, MinimumWidthRequest = 0 };
        SemanticProperties.SetDescription(jump, L.T("Jump to a month with expenses"));
        jump.SelectedIndexChanged += (_, _) => {
            if (jump.SelectedIndex >= 0 && history[jump.SelectedIndex] != _month) SelectMonth(history[jump.SelectedIndex]);
        };
        var period = PeriodNavigation(L.Month(_month),
            () => { SelectMonth(_month.AddMonths(-1)); return Task.CompletedTask; },
            () => { SelectMonth(_month.AddMonths(1)); return Task.CompletedTask; },
            captionControl: InputSurface.Wrap(jump));
        var header = Stack(period);
        header.Spacing = 4;
        var dates = _ledger.DatesLabel(_month);
        if (dates.Length != 0)
        {
            var range = Text(dates, 13, Muted);
            range.HorizontalTextAlignment = TextAlignment.Center;
            header.Add(range);
        }
        body.Add(Columns(335, header, ActionGrid(Button(L.T("+ Add expense"), () => ExpenseEditor.Open(this, Render), true),
            Button(L.T("Scan receipt"), () => ExpenseEditor.Open(this, Render, scan: true)))));
        if (!_followCurrent || _review)
            body.Add(Actions(Button(L.T(active.Calendar ? "This month" : "Current spending period"), () => { _followCurrent = true; _review = false; _pageIndex = 0; Render(); return Task.CompletedTask; })));
        var accounts = profile.FundAccounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        View? accountFilter = null;
        if (accounts.Length > 0)
        {
            var ids = new List<Guid?> { null, Guid.Empty }; ids.AddRange(accounts.Select(a => (Guid?)a.Id));
            if (!ids.Contains(_accountFilter)) _accountFilter = null;
            var picker = new Picker { ItemsSource = new[] { L.T("All accounts"), profile.MainAccount?.Name ?? L.T("Main bank account") }
                .Concat(accounts.Select(a => a.Name)).ToArray(), SelectedIndex = ids.IndexOf(_accountFilter) };
            picker.SelectedIndexChanged += (_,_) => {
                if (picker.SelectedIndex < 0 || ids[picker.SelectedIndex] == _accountFilter) return;
                _accountFilter = ids[picker.SelectedIndex]; _pageIndex = 0; Render();
            };
            SemanticProperties.SetDescription(picker, L.T("Paid from"));
            accountFilter = InputSurface.Wrap(picker);
            AccountPresentation.ColorPicker(picker,ids,profile,hasAll:true);
        }
        else _accountFilter = null;
        var search = new SearchBar { Placeholder = L.T("Search product, shop, notes or category"), Text = _search,
            TextColor = Ink, PlaceholderColor = Muted, CancelButtonColor = Green, BackgroundColor = Colors.White };
        SemanticProperties.SetDescription(search, L.T("Search product, shop, notes or category"));
        search.SizeChanged += (_, _) => search.Placeholder = L.T(search.Width < 395 ? "Search transactions" : "Search product, shop, notes or category");
        search.TextChanged += (_, e) => { _search = e.NewTextValue ?? ""; _pageIndex = 0; RenderList(); };
        var searchBox = InputSurface.Wrap(search);
        body.Add(accountFilter == null ? searchBox : Columns(300, accountFilter, searchBox));
        if (_review || FinanceWorkspaceService.Instance.Transactions.Any(t => t.CanApprove))
            body.Add(Button(_review ? L.T("Show selected month") : L.T("Review earlier drafts"), () => { _review = !_review; _pageIndex = 0; Render(); return Task.CompletedTask; }));
        _summary = Text("", 16, bold: true);
        _empty = Card(Text(L.T("No expenses here yet"), 20, bold: true),
            Text(L.T("Use Add expense or Scan receipt. Past expenses stay in their original month."), 14, Muted));
        _pageSizePicker = CreatePageSizePicker();
        var pageSizeField = InputSurface.Wrap(_pageSizePicker);
        pageSizeField.HorizontalOptions = LayoutOptions.Start;
        body.Add(_summary); body.Add(_empty);
        body.Padding = new Thickness(0, 12, 0, 10);
        body.Spacing = 10;
        _pageFooter = new PagingFooter { Padding = new Thickness(0, 12, 0, 0) };
        _pageFooter.PageRequested += step => GoToPage(_pageIndex + step);
        _list = new CollectionView {
            Header = body, SelectionMode = SelectionMode.None,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 10 },
            ItemTemplate = new DataTemplate(CreateRow),
            Footer = new VerticalStackLayout { Padding = new Thickness(0, 0, 0, 24), Children = { _pageFooter, pageSizeField } }
        };
        var frame = new Grid { Padding = new Thickness(16, 0) };
        frame.Add(_list);
        frame.SizeChanged += (_, _) => {
            if (frame.Width > 0) frame.Padding = new Thickness(Inset(frame.Width), 0);
        };
        RenderList();
        PageBody = frame;
    }

    private bool MatchesAccount(Transaction t) => _accountFilter is null || (_payments.ContainsKey(t.Id)
        ? AmountInAccount(t) > 0 : (t.AccountId ?? Guid.Empty) == _accountFilter);

    private decimal AmountInAccount(Transaction t) => _accountFilter.HasValue && _payments.TryGetValue(t.Id, out var bill)
        ? bill.Debit(_accountFilter == Guid.Empty ? null : _accountFilter) : t.AmountChf;

    private bool InSelectedPeriod(Transaction t) => _ledger.MonthFor(t) == _month;

    private void RenderList()
    {
        _matches = FinanceWorkspaceService.Instance.Transactions.Where(t => MatchesAccount(t) && (_review ? t.CanApprove : InSelectedPeriod(t)))
            .Where(t => _search.Length == 0 || $"{t.Merchant} {t.Description} {string.Join(" ", ProductSpending.Groups(t).Select(p => p.CategoryName))}".Contains(_search, StringComparison.CurrentCultureIgnoreCase)
                || t.Items.Any(i => ProductGroups.Matches(i, _search)))
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.Id).ToArray();
        _summary.Text = _review ? L.F($"{_matches.Length} expense(s) to review") : L.F($"{Money(_matches.Where(t => t.ReviewStatus == ReviewStatus.Approved).Sum(AmountInAccount))} logged · {_matches.Length} expense(s)");
        _empty.IsVisible = _matches.Length == 0;
        ShowPage();
    }

    private Picker CreatePageSizePicker()
    {
        if (!PageSizes.Contains(_pageSize)) _pageSize = PageSizes[0];
        var size = new Picker { TextColor = Ink, HorizontalOptions = LayoutOptions.Start,
            ItemsSource = PageSizes.Select(n => L.F($"{n} per page")).ToArray(), SelectedIndex = Array.IndexOf(PageSizes, _pageSize) };
        SemanticProperties.SetDescription(size, L.T("Expenses per page"));
        size.SelectedIndexChanged += (_, _) => {
            if (size.SelectedIndex < 0) return;
            var count = PageSizes[size.SelectedIndex];
            if (count == _pageSize) return;
            _pageIndex = _pageIndex * _pageSize / count;
            _pageSize = count;
            Preferences.Set(PageSizePreference, count);
            ShowPage();
        };
        return size;
    }

    private int PageCount => _matches.Length == 0 ? 0 : 1 + (_matches.Length - 1) / _pageSize;

    private void ShowPage()
    {
        var pages = PageCount;
        _pageIndex = Math.Clamp(_pageIndex, 0, Math.Max(0, pages - 1));
        var start = _pageIndex * _pageSize;
        var rows = _matches.Skip(start).Take(_pageSize).ToArray();
        _list.ItemsSource = rows;
        _pageSizePicker.IsVisible = _matches.Length > PageSizes[0];
        _pageFooter.UpdateRange(start, rows.Length, _matches.Length);
    }

    private void GoToPage(int index)
    {
        if (index == _pageIndex || index < 0 || index >= PageCount) return;
        _pageIndex = index;
        ShowPage();
        var list = _list;
        var rows = list.ItemsSource;
        Dispatcher.Dispatch(() => {
            if (_list == list && list.ItemsSource == rows)
                list.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
        });
    }

    private View CreateRow()
    {
        var title = Text("", 16, bold: true);
        var amount = Text("", 16, Green, true);
        amount.HorizontalTextAlignment = TextAlignment.End;
        var heading = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        heading.Add(title); heading.Add(amount, 1);
        var date = Text("", 13, Muted);
        var products = Text("", 14, Muted);
        var note = Text("", 14, Muted);
        Transaction? transaction = null;
        bool bill = false;
        var edit = Button(L.T("Edit expense"), () => transaction is null ? Task.CompletedTask : bill
            ? ((AppShell)Shell.Current).OpenSectionAsync("payments") : ExpenseEditor.Open(this, Render, transaction));
        edit.HorizontalOptions = LayoutOptions.Start;
        var labels = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        void AddLabel(string name, Color color, bool shared = false)
        {
            var label = Text(name, 12, Ink, true);
            var chip = new Border { StrokeThickness = 0, BackgroundColor = color.WithAlpha(.11f),
                Padding = new Thickness(7, 3), Margin = new Thickness(0, 0, 5, 3),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 7 } };
            var line = new Grid { ColumnSpacing = 5, ColumnDefinitions = { new(8), new(GridLength.Star) } };
            line.Add(new BoxView { Color = color, WidthRequest = 8, HeightRequest = 8, CornerRadius = 4, VerticalOptions = LayoutOptions.Center });
            line.Add(AccountPresentation.WithGroup(label,color,shared), 1);
            chip.Content = line;
            labels.Add(chip);
        }
        var details = Stack(heading, date, labels, products, note);
        details.Spacing = 5;
        var row = Card(WithActions(details, edit, 570));
        row.Padding = new Thickness(14, 12);
        row.BindingContextChanged += (_, _) => {
            transaction = row.BindingContext as Transaction;
            if (transaction is not { } t) return;
            title.Text = t.CounterpartyDisplay;
            amount.Text = _accountFilter.HasValue && _payments.ContainsKey(t.Id) ? Money(AmountInAccount(t)) : t.AmountDisplay;
            date.Text = $"{t.DateDisplay} · {string.Join(" · ", ProductSpending.Groups(t).Select(p => p.CategoryName))}" + (t.IsPlannedPayment ? L.T(" · Bill payment") : t.CanApprove ? L.T(" · Needs review") : "");
            labels.Clear();
            var profile = PersonalFinances.Instance.Profile;
            bool hasAccent = false;
            void ShowAccount(Guid? id)
            {
                var account = profile.FundAccounts.FirstOrDefault(a => a.Id == id);
                var tint = AccountPresentation.Tint(AccountPresentation.Look(profile,id));
                if (!hasAccent || _accountFilter == (id ?? Guid.Empty))
                {
                    title.TextColor = tint;
                    row.Stroke = tint.WithAlpha(.32f);
                    hasAccent = true;
                }
                AddLabel(account?.Name ?? profile.MainAccount?.Name ?? L.T("Main bank account"), tint,AccountPresentation.Shared(id));
            }
            if (_payments.TryGetValue(t.Id, out var split))
            {
                ShowAccount(split.Reserve!.AccountId);
                if (split.FromSavingsChf < split.AmountChf && split.AccountId != split.Reserve.AccountId)
                    ShowAccount(split.AccountId);
            }
            else ShowAccount(t.AccountId);
            if (profile.Budgets.Count > 0 && !t.IsPlannedPayment && t.ReviewStatus == ReviewStatus.Approved)
            {
                var month = _ledger.MonthFor(t);
                var categories = ProductSpending.Groups(t).Select(p => PeriodBudgets.CategoryFor(profile, p)).ToHashSet();
                foreach (var budget in profile.Budgets.Where(b => b.Month == month && b.AccountId == t.AccountId && b.Categories.Any(id => categories.Contains(id))))
                    AddLabel(budget.Name, BudgetViews.Tint(budget.Name));
            }
            products.IsVisible = !t.IsPlannedPayment && t.Items.Count > 0;
            products.Text = string.Join(" · ", t.Items.Select(i => $"{i.ProductName} ({Money(i.AmountChf)})"));
            note.IsVisible = !string.IsNullOrWhiteSpace(t.Description);
            note.Text = t.Description;
            bill = t.IsPlannedPayment && PaymentPlanService.Instance.Book.History.Any(p => p.Id == t.Id);
            var action = bill ? "Manage in Plans" : t.CanApprove ? "Review & save" : "Edit expense";
            edit.Text = L.T(action);
            edit.ImageSource = AppIcons.ForAction(action) is { } glyph ? AppIcons.Source(glyph, Green) : null;
        };
        return row;
    }
}

internal static class ExpenseEditor
{
    public static async Task Open(ContentPage owner, Action refresh, Transaction? existing = null, bool scan = false,
        PurchaseOccurrence? occurrence = null, bool scheduleOnly = false)
    {
        var workspace = FinanceWorkspaceService.Instance;
        var accountId = AccountData.UserId;
        var receipts = ReceiptCaptureService.Instance;
        var attachments = ReceiptAttachmentStorageService.Instance;
        var transactions = JsonTransactionRepository.Instance;
        var schedules = RecurringExpenseStore.Current;
        var related = existing is null ? null : schedules.ForExpense(existing);
        var expectedPlan = occurrence?.Plan;
        var initial = existing ?? expectedPlan?.Draft(occurrence!.Due, workspace.Categories);
        var form = new FinanceFormPage(L.T(scheduleOnly ? "Recurring expense" : existing is null ? "Add expense" : "Edit expense"));
        var shops = new ShopNames(PersonalFinances.Instance.Profile, workspace.Transactions);
        var merchant = Entry(L.T("Where did you spend it?"), initial?.Merchant);
        var merchantField = new SuggestionField(merchant, shops.Suggest);
        var amount = Entry("0.00", initial is null ? "" : Amount(initial.AmountChf), true);
        var description = Entry(L.T("Optional note"), initial?.Description);
        merchant.AutomationId = "expense-merchant"; amount.AutomationId = "expense-total"; description.AutomationId = "expense-notes";
        var date = new DatePicker { Format = L.Current.DateFormat, Date = (initial?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue), TextColor = Ink };
        if (occurrence is not null && !scheduleOnly && date.Date > DateTime.Today) date.Date = DateTime.Today;
        var activeMonth = SpendingPeriod.For(PersonalFinances.Instance.Profile, DateOnly.FromDateTime(DateTime.Today)).ReportMonth;
        var month = new MonthSelector(existing == null ? activeMonth : new ExpensePeriodLedger(PersonalFinances.Instance.Profile).MonthFor(existing)) { IsVisible = existing?.DateIsMonthOnly == true };
        date.IsVisible = !month.IsVisible;
        var precision = new Picker { Title = L.T("Date precision"), TextColor = Ink,
            ItemsSource = new[] { L.T("Exact date"), L.T("Month only") }, SelectedIndex = month.IsVisible ? 1 : 0 };
        precision.SelectedIndexChanged += (_, _) => { date.IsVisible = precision.SelectedIndex == 0; month.IsVisible = !date.IsVisible; };
        var choices = workspace.Categories.Where(c => c.IsActive || c.Id == initial?.Category?.Id).ToList();
        if (initial?.Category is Category previous && choices.All(c => c.Id != previous.Id)) choices.Add(previous);
        var category = new Picker { Title = L.T("Choose category"), ItemsSource = choices, ItemDisplayBinding = new Binding(nameof(Category.DisplayName)), TextColor = Ink };
        category.SelectedItem = choices.FirstOrDefault(c => c.Id == initial?.Category?.Id)
            ?? StarterExpenseCategories.Other(choices);
        async Task<Category?> AddCategory()
        {
            var name = await form.DisplayPromptAsync(L.T("New category"), L.T("Category name"), L.T("Save"), L.T("Cancel"));
            if (string.IsNullOrWhiteSpace(name) || !IsCurrent()) return null;
            PersonalFinances.Instance.SaveCategory(null, name);
            var previous = (category.SelectedItem as Category)?.Id;
            choices = workspace.Categories.Where(c => c.IsActive || c.Id == initial?.Category?.Id).ToList();
            category.ItemsSource = choices;
            category.SelectedItem = choices.FirstOrDefault(c => c.Id == previous);
            return choices.Single(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        var hint = Text("", 13, Muted);
        hint.IsVisible = false;
        hint.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Label.Text)) hint.IsVisible = !string.IsNullOrWhiteSpace(hint.Text); };
        var photo = new Image { HeightRequest = 220, Aspect = Aspect.AspectFit, IsVisible = false };
        var receipt = existing?.ReceiptId is Guid receiptId ? receipts.Receipts.FirstOrDefault(r => r.Id == receiptId) : null;
        ReceiptAttachmentImport? attachment = null;
        var ocrText = receipt?.OcrText ?? "";
        if (receipt is not null && File.Exists(receipt.ImagePath)) { photo.Source = receipt.ImagePath; photo.IsVisible = true; }
        var busy = false;
        var saved = false;
        var closed = false;
        bool IsCurrent() => !closed && AccountData.UserId == accountId && FirebaseAuthService.Instance.UserId == accountId;
        var products = new ExpenseItemsEditor(amount, initial, scan, merchant, category.SelectedItem as Category, AddCategory);
        void CleanUpPhoto()
        {
            if (!saved && !busy && attachment is not null && receipt?.ImagePath != attachment.StoredPath)
                attachments.TryDeleteStoredAttachment(attachment.StoredPath);
        }
        var transactionId = initial?.Id ?? Guid.NewGuid();
        async Task ReadReceipt(string path, string? frameText = null)
        {
            hint.Text = L.T("Reading receipt on this device…");
            try
            {
                ocrText = frameText ?? await DeviceReceiptOcr.ReadAsync(path);
                if (!IsCurrent()) return;
                var suggestion = ReceiptOcrParserService.Instance.BuildSuggestion(ocrText, "");
                if (products.HasProducts && !await form.DisplayAlertAsync(L.T("Use scanned receipt details?"),
                    L.T("Replace the current products, shop, date and total with the detected receipt details?"), L.T("Replace"), L.T("Keep current details")))
                { hint.Text = L.T("Photo attached. Your existing expense details were kept."); return; }
                if (!IsCurrent()) return;
                var scannedShop = shops.FromReceipt(suggestion.Merchant, ocrText);
                if (scannedShop.Length > 0) merchant.Text = scannedShop;
                amount.Text = suggestion.AmountChf.HasValue ? Amount(suggestion.AmountChf.Value) : "";
                if (suggestion.Date.HasValue) { date.Date = suggestion.Date.Value.ToDateTime(TimeOnly.MinValue); precision.SelectedIndex = 0; }
                products.ApplyReceipt(suggestion, scannedShop, DateOnly.FromDateTime(date.Date ?? DateTime.Today));
                hint.Text = (suggestion.Items.Count > 0
                    ? L.F($"Read {suggestion.Items.Count} product line(s). Review the names, prices, shop, date and total before saving.") + "\n" : "")
                    + string.Join("\n", suggestion.Warnings.Select(L.T));
            }
            catch (Exception ex) { hint.Text = L.F($"Photo attached. Enter the details manually. {ex.Message}"); }
        }
        async Task Capture(bool camera)
        {
            if (busy || !IsCurrent()) return;
            busy = true;
            try
            {
                FileResult? file;
                string? frameText = null;
                string? temporary = null;
                if (camera)
                {
#if ANDROID
                    var scanResult = await LiveReceiptActivity.ScanAsync();
                    if (scanResult is null) return;
                    temporary = scanResult.Path;
                    frameText = scanResult.Text;
                    file = new FileResult(temporary);
#else
                    if (!MediaPicker.Default.IsCaptureSupported) { hint.Text = L.T("Camera unavailable. Choose a receipt photo instead."); return; }
                    file = await MediaPicker.Default.CapturePhotoAsync();
#endif
                }
                else file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = L.T("Choose a receipt photo"), FileTypes = FilePickerFileType.Images });
                ReceiptAttachmentImport? next;
                try {
                    if (file is null || !IsCurrent()) return;
                    next = await attachments.CopyIntoAppStorageAsync(file, L.T("Receipt photo"));
                }
                finally { if (temporary is not null) File.Delete(temporary); }
                if (next is null) return;
                if (!IsCurrent()) { attachments.TryDeleteStoredAttachment(next.StoredPath); return; }
                if (attachment is not null) attachments.TryDeleteStoredAttachment(attachment.StoredPath);
                attachment = next; photo.Source = attachment.StoredPath; photo.IsVisible = false;
                await ReadReceipt(attachment.StoredPath, frameText);
            }
            finally { busy = false; if (!IsCurrent()) CleanUpPhoto(); }
        }
        if (!scheduleOnly) form.Form.Add(Actions(Button(DeviceInfo.Platform == DevicePlatform.Android ? L.T("Scan receipt") : L.T("Take photo"), () => Capture(true)), Button(L.T("Choose photo"), () => Capture(false))));
        if (receipt is not null && File.Exists(receipt.ImagePath)) form.Form.Add(Button(L.T("Read receipt again"), async () => {
            if (busy || !IsCurrent()) return;
            busy = true;
            try { await ReadReceipt(attachment?.StoredPath ?? receipt.ImagePath); }
            finally { busy = false; if (!IsCurrent()) CleanUpPhoto(); }
        }));
        var previewToggle = Button(L.T("Receipt photo"), () => { photo.IsVisible = !photo.IsVisible; return Task.CompletedTask; });
        previewToggle.IsVisible = photo.Source is not null;
        photo.IsVisible = false;
        photo.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Image.Source)) previewToggle.IsVisible = photo.Source is not null; };
        form.Form.Add(hint); form.Form.Add(previewToggle); form.Form.Add(photo);
        var amountLabel = Text("", 14, Ink, true);
        form.Form.Add(new VerticalStackLayout { Spacing = 5, Children = { amountLabel, InputSurface.Wrap(amount) } });
        form.Form.Add(Field(L.T("Shop or payee"), merchantField));
        var sourceAccount = new PayingAccountField(initial?.AccountId, initial is null ? merchant : null);
        form.Form.Add(sourceAccount);
        var precisionField = Field(L.T("Date precision"), precision);
        form.Form.Add(precisionField);
        form.Form.Add(scheduleOnly ? Field(L.T("Next purchase"), date) : Stack(InputSurface.Wrap(date), month));
        var canRepeat = related is null && (occurrence is null || scheduleOnly);
        var frequencies = Enum.GetValues<ExpenseFrequency>();
        var repeat = new Picker { TextColor = Ink, AutomationId = "expense-repeat",
            ItemsSource = (scheduleOnly ? Array.Empty<string>() : new[] { L.T("Does not repeat") })
                .Concat(frequencies.Select(f => L.T(f.ToString()))).Append(L.T("Custom…")).ToArray() };
        repeat.SelectedIndex = scheduleOnly ? Array.IndexOf(frequencies, expectedPlan?.Frequency ?? ExpenseFrequency.Monthly) : 0;
        var customIndex = frequencies.Length + (scheduleOnly ? 0 : 1);
        if (expectedPlan?.Pattern != null && scheduleOnly) repeat.SelectedIndex = customIndex;
        var custom = new ScheduleEditor(expectedPlan?.Pattern, DateOnly.FromDateTime(date.Date ?? DateTime.Today));
        date.DateSelected += (_,_) => custom.FollowStart(DateOnly.FromDateTime(date.Date ?? DateTime.Today));
        ExpenseFrequency? Frequency() => !canRepeat || (!scheduleOnly && repeat.SelectedIndex <= 0) ? null
            : repeat.SelectedIndex == customIndex ? ExpenseFrequency.Weekly : frequencies[repeat.SelectedIndex - (scheduleOnly ? 0 : 1)];
        if (canRepeat) { form.Form.Add(Field(L.T("Repeat"), repeat, L.T("The amount is an estimate for future purchases. Confirm what you paid in Recurring expenses."))); form.Form.Add(custom); }
        if (related is not null)
            form.Form.Add(Button(L.T("Recurring expenses"), () => form.Navigation.PushModalAsync(new NavigationPage(new RecurringExpensesPage()))));
        bool PlanOnly() => scheduleOnly || (existing is null && Frequency().HasValue && date.Date > DateTime.Today);
        void UpdateRepeat()
        {
            custom.IsVisible = repeat.SelectedIndex == customIndex;
            var exact = Frequency().HasValue || occurrence is not null;
            if (exact) precision.SelectedIndex = 0;
            precisionField.IsVisible = !exact;
        }
        repeat.SelectedIndexChanged += (_, _) => UpdateRepeat();
        UpdateRepeat();
        var categoryRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        categoryRow.Add(InputSurface.Wrap(category));
        var addCategory = Button("+", async () => {
            if (await AddCategory() is { } added)
            {
                category.SelectedItem = added;
                products.RefreshCategoryChoices();
            }
        });
        SemanticProperties.SetDescription(addCategory, L.T("New category"));
        categoryRow.Add(addCategory, 1);
        var receiptCategory = Field(L.T("Category"), categoryRow);
        receiptCategory.IsVisible = products.TotalOnly;
        products.ModeChanged += () => receiptCategory.IsVisible = products.TotalOnly;
        form.Form.Add(receiptCategory);
        form.Form.Add(products); form.Form.Add(Field(L.T("Notes (optional)"), description));
        var submit = form.Finish(async () => {
            if (!IsCurrent()) return;
            if (busy) throw new InvalidOperationException(L.T("Wait for receipt reading to finish."));
            var money = ReadMoney(amount, "amount", false);
            if (string.IsNullOrWhiteSpace(merchant.Text)) throw new ArgumentException(L.T("Add the shop or payee."));
            var transactionDate = precision.SelectedIndex == 1 ? month.Value : DateOnly.FromDateTime(date.Date ?? DateTime.Today);
            var today = DateOnly.FromDateTime(DateTime.Today);
            var latest = precision.SelectedIndex == 1
                ? SpendingPeriod.For(PersonalFinances.Instance.Profile, today).ReportMonth : today;
            var planOnly = PlanOnly();
            if (!planOnly && transactionDate > latest) throw new ArgumentException(L.T("Choose Repeat to schedule a future purchase, or use Payments for a bill."));
            if (planOnly && attachment is not null) throw new ArgumentException(L.T("Use the purchase date to save a receipt photo with an expense."));
            if (occurrence is not null)
            {
                schedules.CheckCurrent(expectedPlan!);
                if (expectedPlan!.Next(RecurringExpense.LoggedIds(workspace.Transactions)) != occurrence.Due)
                    throw new InvalidOperationException(L.T("This schedule changed. Reopen it and try again."));
            }
            var payingAccount = sourceAccount.Read();
            var note = description.Text?.Trim() ?? "";
            var items = products.Read(money);
            var selectedCategory = category.SelectedItem as Category;
            if (items.Count > 0)
            {
                var primary = items.GroupBy(i => i.CategoryId).OrderByDescending(g => g.Sum(i => i.AmountChf)).First().Key;
                selectedCategory = workspace.Categories.FirstOrDefault(c => c.Id == primary) ?? selectedCategory ?? choices.FirstOrDefault();
            }
            if (selectedCategory is null) throw new ArgumentException(L.T("Choose a category."));
            merchant.Text = shops.Canonical(merchant.Text);
            if (Frequency() is { } frequency)
            {
                // Keep the original monthly anchor through a short month when editing the estimate.
                var pattern = custom.IsVisible ? custom.Read() : null;
                frequency = pattern?.Unit ?? frequency;
                var keepDates = expectedPlan is not null && expectedPlan.Pattern == pattern && frequency == expectedPlan.Frequency && transactionDate == occurrence?.Due;
                var plan = new RecurringExpense { Id = expectedPlan?.Id ?? transactionId, OriginalDate = expectedPlan?.OriginalDate ?? transactionDate,
                    First = keepDates ? expectedPlan!.First : transactionDate, SkippedThrough = keepDates ? expectedPlan!.SkippedThrough : null,
                    AccountId = payingAccount, Pattern = pattern, Frequency = frequency, Merchant = merchant.Text, Description = note, AmountChf = money, Items = items,
                    ReceiptAdjustment = products.Rounding + products.Fees.Total, Fees = products.Fees, CategoryId = selectedCategory.Id };
                schedules.Change(expectedPlan, plan);
                expectedPlan = plan;
                if (planOnly)
                {
                    await owner.Navigation.PopModalAsync(); refresh(); return;
                }
            }
            if (attachment is not null)
            {
                receipt = receipts.SaveReceipt(receipt?.Id, attachment.FileName, attachment.StoredPath, attachment.ContentType,
                    attachment.SourceRef, merchant.Text, money, transactionDate, ocrText, null, "", ReviewStatus.Approved);
                if (!string.IsNullOrWhiteSpace(receipts.LastError)) throw new IOException(receipts.LastError);
            }
            else if (receipt is not null && ocrText != (receipt.OcrText ?? ""))
            {
                receipt = receipts.SaveReceipt(receipt.Id, receipt.FileName, receipt.ImagePath, receipt.ContentType,
                    receipt.OriginalSourceRef ?? "", merchant.Text, money, transactionDate, ocrText, null,
                    receipt.Notes ?? "", ReviewStatus.Approved);
                if (!string.IsNullOrWhiteSpace(receipts.LastError)) throw new IOException(receipts.LastError);
            }
            RecurringExpense? matchedPlan = null;
            if (existing is null && occurrence is null && !Frequency().HasValue && precision.SelectedIndex == 0)
            {
                matchedPlan = schedules.MatchPurchase(transactionDate, merchant.Text, items, workspace.Transactions, payingAccount);
                if (matchedPlan is not null) transactionId = matchedPlan.ExpenseId(transactionDate);
            }
            var current = workspace.Transactions.FirstOrDefault(t => t.Id == transactionId);
            if (current is not null)
            {
                workspace.UpdateTransaction(current.Id, transactionDate, note, merchant.Text, money, selectedCategory, items, precision.SelectedIndex == 1, products.Rounding, payingAccount, changeAccount: true, fees: products.Fees);
                // Replacing through the workspace retains import IDs, payment flags and audit dates.
                if (receipt is not null && current.ReceiptId != receipt.Id) workspace.AttachReceipt(current.Id, receipt.Id);
                workspace.ApproveTransaction(current.Id);
            }
            else
            {
                workspace.AddImportedTransactions([new Transaction { Id = transactionId, Date = transactionDate, Description = note, Merchant = merchant.Text.Trim(),
                    AccountId = payingAccount, AmountChf = money, Items = items, RoundingChf = products.Rounding, Fees = products.Fees, DateIsMonthOnly = precision.SelectedIndex == 1, Category = selectedCategory, ReviewStatus = ReviewStatus.Approved,
                    SourceType = receipt is null ? SourceType.Manual : SourceType.Receipt, ReceiptId = receipt?.Id,
                    OriginalSourceRef = (occurrence?.Plan ?? matchedPlan ?? expectedPlan)?.SourceRef() }]);
            }
            if (!string.IsNullOrWhiteSpace(transactions.LastError)) throw new IOException(transactions.LastError);
            PersonalFinances.Instance.RememberShop(merchant.Text);
            products.ConfirmNames(merchant.Text, transactionDate, money, items);
            saved = true;
            await owner.Navigation.PopModalAsync(); refresh();
        }, existing is null ? L.T("Save expense") : L.T("Save changes"));
        void UpdateSubmit()
        {
            var planning = PlanOnly();
            amountLabel.Text = planning ? L.F($"Estimated amount ({L.Currency})") : L.F($"Amount ({L.Currency})");
            submit.Text = L.T(planning ? "Save schedule" : existing is null ? "Save expense" : "Save changes");
        }
        repeat.SelectedIndexChanged += (_, _) => UpdateSubmit();
        date.DateSelected += (_, _) => UpdateSubmit();
        UpdateSubmit();
        if (existing is { ReviewStatus: ReviewStatus.Approved, IsPlannedPayment: false })
        {
            var returned = PersonalFinances.Instance.Profile.IncomingPayments.Where(p => p.ExpenseId == existing.Id).Sum(p => p.Amount);
            if (returned > 0) form.Form.Add(Text(L.F($"My share · {L.Money(existing.AmountChf - returned)}"), 17, Green, true));
            form.Form.Add(Button(L.T("Record a repayment"), () => MoneyReceivedView.Edit(form, refresh, expense: existing)));
            form.Form.Add(Button(L.T("Owed to me"), () => OwedSharesView.Open(form, existing)));
        }
        if (existing is not null) form.Form.Add(Button(L.T("Delete expense"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Delete expense?"), L.F($"Remove {existing.CounterpartyDisplay} ({existing.AmountDisplay})?"), L.T("Delete"), L.T("Cancel"))) return;
            if (!IsCurrent()) return;
            if (PersonalFinances.Instance.Profile.OwedShares.Any(s => s.ExpenseId == existing.Id))
                throw new InvalidOperationException(L.T("Remove the tracked shares before deleting this purchase."));
            if (PersonalFinances.Instance.Profile.IncomingPayments.Any(p => p.ExpenseId == existing.Id))
                throw new InvalidOperationException(L.T("Unlink the repayment in Money received before deleting this purchase."));
            workspace.DeleteTransaction(existing.Id);
            if (!string.IsNullOrWhiteSpace(transactions.LastError)) throw new IOException(transactions.LastError);
            await owner.Navigation.PopModalAsync(); refresh();
        }));
        // Visiting Settings also hides this page; only closing the modal abandons its draft.
        var modal = new NavigationPage(form);
        var window = owner.Window;
        var root = window.Page;
        void CloseDraft()
        {
            if (IsCurrent()) products.AbandonScan();
            closed = true;
            window.ModalPopped -= ModalPopped;
            window.PropertyChanged -= RootChanged;
            CleanUpPhoto();
        }
        void ModalPopped(object? sender, ModalPoppedEventArgs e) { if (ReferenceEquals(e.Modal, modal)) CloseDraft(); }
        void RootChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        { if (e.PropertyName == nameof(Window.Page) && !ReferenceEquals(window.Page, root)) CloseDraft(); }
        window.ModalPopped += ModalPopped;
        window.PropertyChanged += RootChanged;
        try { await owner.Navigation.PushModalAsync(modal); }
        catch { CloseDraft(); throw; }
        if (scan) await Capture(DeviceInfo.Platform == DevicePlatform.Android);
    }
}

