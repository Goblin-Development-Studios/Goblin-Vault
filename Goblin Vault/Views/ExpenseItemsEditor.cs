using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class ExpenseItemsEditor : VerticalStackLayout
{
    private sealed class Row(Entry name, Entry amount, SuggestionField field, Entry group, SuggestionField groupField, string source, string recognized)
    {
        public Entry Name { get; } = name;
        public Entry Amount { get; } = amount;
        public Entry Group { get; } = group;
        public SuggestionField GroupField { get; } = groupField;
        public bool GroupEdited { get; set; }
        public bool SuggestingGroup { get; set; }
        public Picker Picker { get; } = new() { TextColor = Ink, AutomationId = "product-category",
            ItemDisplayBinding = new Binding(nameof(Models.Category.DisplayName)) };
        public Grid CategoryField { get; } = new() { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        public bool UpdatingPicker { get; set; }
        public SuggestionField ProductField { get; } = field;
        public string SourceText { get; } = source;
        public string Recognized { get; } = recognized;
        public Category? Category { get; set; }
        public bool Chosen { get; set; }
        public bool KeepAssignment { get; set; }
    }
    private readonly ReceiptProductMemory memory = ReceiptProductMemory.Current;
    private readonly List<Row> _rows = [];
    private readonly Entry _total;
    private readonly string[] _known;
    private readonly Picker _mode = new() { Title = L.T("Products on this expense"), TextColor = Ink, AutomationId = "product-mode" };
    private readonly VerticalStackLayout _fields = Stack();
    private readonly Label _balance = Text("", 14, Muted);
    private bool _applyingScan;
    private readonly Entry _rounding = Entry("0.00", money: true);
    private readonly Entry _service = Entry("0.00", money: true);
    private readonly Entry _delivery = Entry("0.00", money: true);
    private readonly Button _addFees = Button(L.T("Add service or delivery fees"));
    private readonly Grid _feeFields;
    private bool _hasRounding;
    private readonly Entry _shop;
    private readonly Func<Task<Category?>> _addCategory;
    private readonly Category? _fallback;
    private readonly ProductCategorySuggestions _suggestions;
    private readonly ProductGroups _groups;
    private sealed record ShownRow(Row Row, string Name, decimal? Price, bool Personal, bool Shared);
    private readonly List<ShownRow> shown = [];
    private ReceiptOcrSuggestion? scanBaseline;
    private string initialShop = "";
    private DateOnly initialDate;
    private bool shareReview;
    private string scanVersion = "";
    internal static string QualityVersion => AppInfo.Current.VersionString.Replace('.', '-') + "_m" +
        (ReceiptLineParser.Models?.Current ?? ReceiptLineModel.Bundled).Revision + "_p" + ScannerLearning.Current.Active;
    internal void AbandonScan()
    {
        if (scanBaseline != null && shareReview) ScannerLearning.Current.RecordQuality(scanVersion, ["abandoned"]);
        scanBaseline = null;
    }
    public bool TotalOnly => _mode.SelectedIndex == 2;
    public OrderFees Fees => TryFees(out var fees) ? fees :
        throw new ArgumentException(L.T("Check the service and delivery fees. They must be positive or zero and fit within the total."));

    private bool TryFees(out OrderFees fees)
    {
        fees = default;
        if (!_feeFields.IsVisible) return true;
        static bool ReadFee(Entry field, out decimal value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(field.Text) || L.TryMoney(field.Text, out value) && value >= 0;
        }
        if (!ReadFee(_service, out var service) || !ReadFee(_delivery, out var delivery)) return false;
        fees = new(service, delivery);
        return true;
    }

    private void ShowFees(OrderFees fees, bool visible)
    {
        _feeFields.IsVisible = visible;
        _addFees.IsVisible = !visible;
        _service.Text = fees.Service == 0 ? "" : Amount(fees.Service);
        _delivery.Text = fees.Delivery == 0 ? "" : Amount(fees.Delivery);
        UpdateBalance();
    }
    public event Action? ModeChanged;
    public decimal Rounding => !_hasRounding ? 0 : L.TryMoney(_rounding.Text, out var amount) ? amount
        : throw new ArgumentException(L.T("Enter the signed rounding amount."));

    public ExpenseItemsEditor(Entry total, Transaction? existing, bool scan, Entry shop,
        Category? fallback, Func<Task<Category?>> addCategory)
    {
        Spacing = 10; _total = total;
        _shop = shop; _addCategory = addCategory; _fallback = StarterExpenseCategories.Other(Categories);
        _suggestions = new(FinanceWorkspaceService.Instance.Transactions, existing?.Id);
        _groups = new(FinanceWorkspaceService.Instance.Transactions);
        _hasRounding = existing?.RoundingChf is not null and not 0;
        _rounding.Text = Amount(existing?.RoundingChf ?? 0);
        _rounding.Keyboard = Keyboard.Text;
        _rounding.TextChanged += (_, _) => UpdateBalance();
        _known = FinanceWorkspaceService.Instance.Transactions.OrderByDescending(t => t.Date)
            .SelectMany(t => t.Items).Select(i => ProductSpending.CleanName(i.ProductName))
            .DistinctBy(ProductSpending.Key).ToArray();
        _mode.ItemsSource = new[] { L.T("One product or service"), L.T("Products and prices"), L.T("Total only — products not recorded") };
        foreach (var item in existing?.Items ?? [])
            AddRow(item.ProductName, Amount(item.AmountChf), saved: item, legacyCategory: fallback);
        if (_rows.Count == 0) AddRow();
        _mode.SelectedIndex = existing is null ? (scan ? 2 : 0) : _hasRounding && existing.Items.Count > 0 ? 1 : existing.Items.Count switch { 0 => 2, 1 => 0, _ => 1 };
        _mode.SelectedIndexChanged += (_, _) => {
            if (_applyingScan) return;
            if (_mode.SelectedIndex == 1 && _rows.Count == 1)
            {
                if (L.TryMoney(_total.Text, out var value) && TryFees(out var fees) && (!_hasRounding || L.TryMoney(_rounding.Text, out _)))
                    _rows[0].Amount.Text = Amount(value - fees.Total - Rounding);
                AddRow();
            }
            Render(); ModeChanged?.Invoke();
        };
        _shop.TextChanged += (_, _) => {
            if (_applyingScan || TotalOnly) return;
            SuggestCategories();
            foreach (var row in _rows) SuggestGroup(row);
        };
        _total.TextChanged += (_, _) => UpdateBalance();
        _service.AutomationId = "service-fee";
        _delivery.AutomationId = "delivery-fee";
        _addFees.AutomationId = "add-order-fees";
        _feeFields = Columns(150, Field(L.T("Service fee"), _service), Field(L.T("Delivery fee"), _delivery));
        _service.TextChanged += (_, _) => UpdateBalance();
        _delivery.TextChanged += (_, _) => UpdateBalance();
        _addFees.Clicked += (_, _) => { ShowFees(default, true); _service.Focus(); };
        Add(Field(L.T("Products on this expense"), _mode, L.T("This expense counts in your spending, but stays under Products not recorded until you add its products.") + "\n\n" + L.T("Enter prices after discounts. The total includes service and delivery fees and rounding. Fees stay out of product prices.")));
        Add(_addFees); Add(_feeFields); Add(_fields);
        ShowFees(existing?.Fees ?? default, existing?.Fees.Total > 0);
        Render();
    }

    public bool HasProducts => _rows.Any(r => !string.IsNullOrWhiteSpace(r.Name.Text)) ||
        !string.IsNullOrWhiteSpace(_service.Text) || !string.IsNullOrWhiteSpace(_delivery.Text);

    public void ApplyReceipt(ReceiptOcrSuggestion suggestion, string shop, DateOnly shownDate)
    {
        _applyingScan = true;
        try
        {
            AbandonScan(); _rows.Clear(); shown.Clear(); scanBaseline = suggestion;
            scanVersion = QualityVersion;
            initialShop = _shop.Text?.Trim() ?? ""; initialDate = shownDate;
            var learning = ScannerLearning.Current;
            shareReview = learning.Enabled;
            var patterns = learning.Active;
            _hasRounding = suggestion.HasRounding || suggestion.RoundingChf != 0;
            _rounding.Text = suggestion.Warnings.Contains("Check the printed rounding amount.") ? "" : Amount(suggestion.RoundingChf);
            ShowFees(suggestion.Fees, suggestion.HasFeeLines || suggestion.Fees.Total > 0);
            foreach (var item in suggestion.Items)
            {
                var name = memory.Suggest(shop, item.ProductName);
                var personal = memory.HasSuggestion(shop, item.ProductName);
                if (!personal)
                {
                    var known = _known.FirstOrDefault(n => ProductSpending.Key(n) == ProductSpending.Key(name));
                    personal = known != null && known != name;
                    name = personal ? known! : SharedScannerModel.Suggest(name, patterns);
                }
                AddRow(name, item.AmountChf.HasValue ? Amount(item.AmountChf.Value) : null, item.SourceText, item.ProductName);
                shown.Add(new(_rows[^1], name, item.AmountChf, personal, !personal && name != item.ProductName));
            }
            if (_rows.Count == 0) AddRow();
            // Even a single scanned item keeps its detected price. Never silently
            // replace a partial extraction with the full receipt total.
            _mode.SelectedIndex = suggestion.Items.Count == 0 ? 2 : 1;
            ModeChanged?.Invoke();
            Render();
        }
        finally { _applyingScan = false; }
    }

    public void ConfirmNames(string shop, DateOnly date, decimal total, IReadOnlyList<ExpenseItem> finalItems)
    {
        var scan = scanBaseline;
        scanBaseline = null;
        if (scan != null && shareReview && TotalOnly) ScannerLearning.Current.RecordQuality(scanVersion, ["totalOnly"]);
        if (scan != null && shareReview && !TotalOnly && ScannerLearning.Current.Enabled)
        {
            var kept = (_mode.SelectedIndex == 0 ? _rows.Take(1) : _rows).ToList();
            var summary = scan.SummaryCandidate;
            var originals = shown.Select(s => new SharedScannerModel.ShownProduct(s.Row.Recognized, s.Name, s.Price,
                s.Personal, kept.IndexOf(s.Row), summary != null && s.Row.SourceText == summary.SourceText)).ToArray();
            var headerChanged = !string.Equals(initialShop, shop.Trim(), StringComparison.OrdinalIgnoreCase) ||
                initialDate != date || scan.AmountChf != total || scan.RoundingChf != Rounding || scan.Fees != Fees;
            var fields = new List<string>();
            if (!string.Equals(initialShop, shop.Trim(), StringComparison.OrdinalIgnoreCase)) fields.Add("shop");
            if (initialDate != date) fields.Add("date");
            if (scan.AmountChf != total || scan.Fees != Fees) fields.Add("total");
            if (scan.RoundingChf != Rounding) fields.Add("rounding");
            if (originals.Length != finalItems.Count || originals.Any(o => o.FinalIndex < 0 || o.FinalIndex >= finalItems.Count)) fields.Add("items");
            if (originals.Any(o => o.FinalIndex >= 0 && o.FinalIndex < finalItems.Count && finalItems[o.FinalIndex].ProductName != o.Displayed)) fields.Add("name");
            if (originals.Any(o => o.FinalIndex >= 0 && o.FinalIndex < finalItems.Count && finalItems[o.FinalIndex].AmountChf != o.Price)) fields.Add("price");
            if (fields.Count == 0) fields.Add("unchanged");
            fields.Add("saved");
            ScannerLearning.Current.RecordQuality(scanVersion, fields.ToArray());
            ScannerLearning.Current.Record(SharedScannerModel.Review(originals, finalItems, headerChanged, summary, total, Rounding + Fees.Total, DateTimeOffset.UtcNow));
        }
        RememberNames(shop);
    }

    private void RememberNames(string shop)
    {
        if (_mode.SelectedIndex == 2) return;
        var reviewed = _mode.SelectedIndex == 0 ? _rows.Take(1) : _rows;
        var shared = shown.Where(s => s.Shared).ToDictionary(s => s.Row);
        memory.Confirm(shop, reviewed.Where(r => !shared.ContainsKey(r)).Select(r => (r.Recognized, r.Name.Text ?? "")));
        memory.Confirm(shop, reviewed.Where(r => shared.TryGetValue(r, out var s) && s.Name != r.Name.Text)
            .Select(r => (r.Recognized, r.Name.Text ?? "")), rememberOriginal: true);
    }

    private IReadOnlyList<Category> Categories => FinanceWorkspaceService.Instance.Categories;

    private void AddRow(string? name = null, string? amount = null, string sourceText = "", string recognized = "", ExpenseItem? saved = null,
        Category? legacyCategory = null)
    {
        var entry = Entry(L.T("e.g. Coca-Cola Zero 500 ml"), name); entry.MaxLength = 120;
        entry.AutomationId = "product-name";
        var money = Entry("0.00", amount, true); money.AutomationId = "product-amount";
        var field = new SuggestionField(entry, query => {
            var clean = ProductSpending.CleanName(query);
            return _known.Where(n => n.Contains(clean, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(n => n.StartsWith(clean, StringComparison.CurrentCultureIgnoreCase));
        });
        money.TextChanged += (_, _) => UpdateBalance();
        var groupEntry = Entry(L.T("Optional"), saved?.ProductGroup);
        groupEntry.AutomationId = "product-group"; groupEntry.MaxLength = 80;
        var groupField = new SuggestionField(groupEntry, query =>
            _groups.Names.Where(n => n.Contains(query, StringComparison.CurrentCultureIgnoreCase)));
        var row = new Row(entry, money, field, groupEntry, groupField, sourceText, recognized) { GroupEdited = saved?.ProductGroup != null };
        groupEntry.TextChanged += (_, _) => { if (!row.SuggestingGroup) row.GroupEdited = true; };
        SuggestGroup(row);
        if (saved is not null)
        {
            row.Category = Categories.FirstOrDefault(c => c.Id == saved.CategoryId)
                ?? (saved.CategoryId is Guid id && saved.CategoryName is string label ? new Category { Id = id, Name = label, IsActive = false }
                    : saved.CategoryName is null ? legacyCategory : null);
            row.KeepAssignment = true; row.Chosen = saved.CategoryChosen;
        }
        row.CategoryField.Add(InputSurface.Wrap(row.Picker));
        row.Picker.Title = _fallback?.DisplayName ?? L.T("Uncategorized");
        SemanticProperties.SetDescription(row.Picker, L.T("Category"));
        var add = Button("+", async () => {
            if (await _addCategory() is not Category created) return;
            row.Category = created; row.KeepAssignment = row.Chosen = true;
            RefreshCategoryChoices();
        });
        SemanticProperties.SetDescription(add, L.T("New category"));
        row.CategoryField.Add(add, 1);
        LoadChoices(row);
        row.Picker.SelectedIndexChanged += (_, _) => {
            if (row.UpdatingPicker || row.Picker.SelectedItem is not Category choice) return;
            row.Category = choice;
            row.KeepAssignment = row.Chosen = true;
        };
        _rows.Add(row);
        entry.TextChanged += (_, _) => {
            SuggestGroup(row);
            if (!row.Chosen) row.KeepAssignment = false;
            if (!_applyingScan && !TotalOnly) SuggestCategories();
        };
    }

    private void SuggestGroup(Row row)
    {
        if (row.GroupEdited) return;
        row.SuggestingGroup = true;
        try { row.Group.Text = _groups.Suggest(_shop.Text ?? "", row.Name.Text ?? ""); }
        finally { row.SuggestingGroup = false; }
    }

    private void LoadChoices(Row row)
    {
        var options = Categories.Where(c => c.IsActive).ToList();
        if (row.Category is { } previous && options.All(c => c.Id != previous.Id)) options.Add(previous);
        row.UpdatingPicker = true;
        try
        {
            row.Picker.ItemsSource = options;
            row.Picker.SelectedItem = options.FirstOrDefault(c => c.Id == row.Category?.Id);
        }
        finally { row.UpdatingPicker = false; }
    }

    public void RefreshCategoryChoices()
    {
        foreach (var row in _rows) LoadChoices(row);
        if (!TotalOnly) SuggestCategories();
    }

    private void SuggestCategories()
    {
        var rows = _mode.SelectedIndex == 0 ? _rows.Take(1).ToArray() : _rows.ToArray();
        var basket = ProductCategorySuggestions.Basket.From(rows.Select(r => r.Name.Text ?? ""));
        foreach (var row in rows.Where(r => !r.KeepAssignment))
        {
            row.Category = _suggestions.Suggest(row.Name.Text ?? "", basket, _shop.Text ?? "", Categories);
            if ((row.Picker.SelectedItem as Category)?.Id == row.Category?.Id) continue;
            row.UpdatingPicker = true;
            try { row.Picker.SelectedItem = row.Category; }
            finally { row.UpdatingPicker = false; }
        }
    }

    private void Render()
    {
        foreach (var row in _rows)
            foreach (var view in new View[] { row.ProductField, row.CategoryField, row.GroupField, row.Amount })
                if (view.Parent is Layout parent) parent.Remove(view);
        if (_rounding.Parent is Layout prior) prior.Remove(_rounding);
        _fields.Clear();
        if (!TotalOnly) SuggestCategories();
        if (_hasRounding) _fields.Add(Field(L.T("Receipt rounding (+/−)"), _rounding));
        if (_mode.SelectedIndex == 2) return;
        if (_mode.SelectedIndex == 0)
        {
            _fields.Add(Field(L.T("Product or service"), _rows[0].ProductField, L.T("The product price excludes fees and rounding.")));
            _fields.Add(Field(L.T("Category"), _rows[0].CategoryField));
            _fields.Add(Field(L.T("Product group"), _rows[0].GroupField));
            return;
        }
        foreach (var row in _rows.ToArray())
        {
            var card = Card(Field(L.T("Product or service"), row.ProductField),
                Field(L.T("Category"), row.CategoryField),
                Field(L.T("Product group"), row.GroupField),
                Field(L.F($"Product amount ({L.Currency})"), row.Amount));
            if (!string.IsNullOrEmpty(row.SourceText) && string.IsNullOrWhiteSpace(row.Amount.Text))
            {
                var review = Text(L.F($"Check this price. Receipt text: {row.SourceText}"), 13, Color.FromArgb("#9B4C00"));
                ((VerticalStackLayout)card.Content!).Add(review);
                // The source line stays visible while correcting uncertain OCR.
            }
            if (_rows.Count > 1) ((VerticalStackLayout)card.Content!).Add(Button(L.T("Remove product"), () => {
                _rows.Remove(row); Render(); return Task.CompletedTask;
            }));
            _fields.Add(card);
        }
        _fields.Add(Button(L.T("Add another product"), () => { AddRow(); Render(); return Task.CompletedTask; }));
        _fields.Add(_balance); UpdateBalance();
    }

    private void UpdateBalance()
    {
        if (_mode.SelectedIndex != 1) return;
        if (_hasRounding && !L.TryMoney(_rounding.Text, out _)) { _balance.Text = L.T("Enter the signed rounding amount."); return; }
        if (!TryFees(out var fees)) { _balance.Text = L.T("Enter a non-negative amount with at most two decimal places."); return; }
        var sum = Rounding + fees.Total;
        var missing = 0;
        foreach (var row in _rows)
        {
            if (L.TryMoney(row.Amount.Text, out var amount)) sum += amount;
            else if (string.IsNullOrWhiteSpace(row.Amount.Text)) missing++;
            else { _balance.Text = L.T("Enter all product amounts to check the receipt total."); return; }
        }
        if (!L.TryMoney(_total.Text, out var total) || missing > 0)
        {
            _balance.Text = missing == 1 && total > sum && !string.IsNullOrWhiteSpace(_total.Text)
                ? L.F($"{L.Money(total - sum)} unassigned. Check the missing price on the receipt.")
                : L.T("Enter all product amounts to check the receipt total.");
            return;
        }
        _balance.Text = sum == total ? fees.Total > 0 ? L.F($"Products and fees match the total of {L.Money(total)}.") : L.F($"Products match the total: {L.Money(total)}")
            : sum < total ? L.F($"Still to assign to products: {L.Money(total - sum)}")
            : L.F($"Product amounts exceed the total by {L.Money(sum - total)}");
    }

    public IReadOnlyList<ExpenseItem> Read(decimal total)
    {
        var fees = Fees;
        if (TotalOnly) return ProductSpending.Validate([], total, Rounding, fees);
        SuggestCategories();
        var single = _mode.SelectedIndex == 0;
        return ProductSpending.Validate((single ? _rows.Take(1) : _rows).Select(r => new ExpenseItem {
            ProductName = r.Name.Text ?? "", AmountChf = single ? total - Rounding - fees.Total : ReadMoney(r.Amount, "product amount"),
            ProductGroup = r.Group.Text?.Trim() ?? (r.GroupEdited ? "" : null),
            CategoryId = (r.Category ?? _fallback)?.Id, CategoryName = (r.Category ?? _fallback)?.Name ?? "Uncategorized",
            CategoryChosen = r.Chosen
        }), total, Rounding, fees);
    }
}
