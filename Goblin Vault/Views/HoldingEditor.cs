using System.Globalization;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed record HoldingDraft(InvestmentHolding Holding, PriceHistory? History);

internal sealed class HoldingEditor
{
    private const decimal GramsPerTroyOunce = PhysicalAsset.GramsPerTroyOunce;
    private readonly FinanceFormPage page;
    private readonly MarketPrices provider;
    private bool purchase;
    private readonly string user = AccountData.UserId;
    private readonly string currency = L.Currency;
    private NativeQuote? nativeQuote;
    private readonly Entry search = Entry(L.T("Name, ticker or ISIN"));
    private readonly Entry units = Entry("1");
    private readonly Picker weightUnit = new() { AutomationId = "holding-weight-unit", IsVisible = false };
    private readonly Entry statementValue = Entry("", money: true);
    private readonly Entry paid = Entry("0.00", money: true);
    private readonly DatePicker date = new() { MaximumDate = DateTime.Today, Date = DateTime.Today, Format = L.Current.DateFormat };
    private readonly Label message = Text("", 14, Muted);
    private readonly Label caption = Text("", 17, bold: true);
    private readonly Label listingDetails = Text("", 14, Muted);
    private readonly Label quote = Text("", 14, Muted);
    private readonly Label total = Text("", 23, Green, true);
    private readonly Picker kind = new();
    private readonly Picker category = new() { AutomationId = "instrument-category" };
    private readonly SuggestionField suggestions;
    private readonly VerticalStackLayout lookup, selected, valuation, statementFields;
    private readonly Button manual, retry, save, more;
    private readonly View kindField;
    private readonly Label unitsLabel = Text(L.T("Units held"), 13, Ink, true);
    private Dictionary<string, MarketSymbol> matches = [];
    private MarketSymbol[]? listings;
    private int visibleMatches = 6;
    private readonly InvestmentHolding? originalListing;
    private CancellationTokenSource? pending;
    private MarketSymbol? instrument;
    private PriceHistory? history;
    private decimal? unitValue;
    private DateOnly asOf;
    private bool Active => user == AccountData.UserId && currency == L.Currency;

    public static Task Open(ContentPage owner, MarketPrices provider, Guid account, InvestmentHolding? existing,
        bool purchase, string title, Action<HoldingDraft> commit, Action? refresh = null, PriceHistory? initialHistory = null, bool opening = false)
    {
        var editor = new HoldingEditor(provider, account, existing, purchase, title, commit, refresh, initialHistory, opening);
        return owner.Navigation.PushModalAsync(new NavigationPage(editor.page));
    }

    private HoldingEditor(MarketPrices provider, Guid account, InvestmentHolding? existing, bool purchase, string title,
        Action<HoldingDraft> commit, Action? refresh, PriceHistory? initialHistory, bool opening)
    {
        this.provider = provider;
        this.purchase = purchase;
        originalListing = existing?.Symbol.Length > 0 && !opening ? existing : null;
        page = new FinanceFormPage(L.T(title));
        search.AutomationId = "instrument-search";
        units.AutomationId = "holding-units";
        paid.AutomationId = "holding-paid";
        statementValue.AutomationId = "holding-statement-value";
        total.AutomationId = "holding-market-value";
        units.Keyboard = statementValue.Keyboard = paid.Keyboard = Keyboard.Numeric;
        units.Text = existing?.Units.ToString("0.############################", L.NumberCulture);
        var types = Enum.GetValues<HoldingKind>();
        kind.ItemsSource = types.Select(InvestmentViews.KindName).ToArray();
        kind.SelectedIndex = (int)(existing?.Kind ?? HoldingKind.ETF);
        kindField = Field(L.T("Investment type"), kind);

        suggestions = new SuggestionField(search, _ => matches.Keys.Take(visibleMatches), name => {
            if (matches.TryGetValue(name, out var match)) Select(match);
        }, 24);
        manual = Button(L.T("Add a privately valued holding"), () => {
            if (!string.IsNullOrWhiteSpace(search.Text))
            {
                var defaultKind = (MarketCategory)category.SelectedIndex switch {
                    MarketCategory.PhysicalAssets => HoldingKind.PreciousMetal, MarketCategory.Crypto => HoldingKind.Crypto,
                    MarketCategory.Stocks => HoldingKind.Stock, MarketCategory.ETFs => HoldingKind.ETF, MarketCategory.Bonds => HoldingKind.Bond,
                    _ => (HoldingKind?)null };
                if (defaultKind.HasValue) kind.SelectedIndex = Array.IndexOf(types, defaultKind.Value);
                Select(new(search.Text.Trim(), "", "", ""));
            }
            return Task.CompletedTask;
        });
        more = Button(L.T("More matches"), () => {
            visibleMatches += 6;
            search.Focus(); suggestions.Refresh();
            more.IsVisible = matches.Count > visibleMatches;
            return Task.CompletedTask;
        });
        manual.IsVisible = more.IsVisible = message.IsVisible = false;
        var categories = Enum.GetValues<MarketCategory>();
        category.ItemsSource = categories.Select(c => L.T(c switch {
            MarketCategory.All => "All assets", MarketCategory.PhysicalAssets => "Physical assets", MarketCategory.ETFs => "ETFs",
            MarketCategory.Funds => "Mutual funds", _ => c.ToString() })).ToArray();
        category.SelectedIndex = 0;
        SemanticProperties.SetDescription(category, L.T("Filter by asset category"));
        var searchHeading = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        searchHeading.Add(Info(Text(L.T("Find an instrument"), 14, Ink, true),
            L.T("Match the ticker, exchange and trading currency shown by your broker. Acc means accumulating and Dist means distributing. An ISIN identifies the share class.")));
        searchHeading.Add(InputSurface.Wrap(category), 1);
        lookup = Stack(searchHeading, suggestions, message, more, manual);
        category.SelectedIndexChanged += (_, _) => {
            if (category.SelectedIndex < 0 || string.IsNullOrWhiteSpace(search.Text)) return;
            search.Focus();
            if (listings is not null) ShowMatches();
        };
        var change = Button(L.T("Change instrument"), async () => {
            CancelRequest();
            instrument = null; unitValue = null; history = null;
            selected!.IsVisible = valuation!.IsVisible = false;
            lookup.IsVisible = true;
            search.Focus();
            UpdateTotal();
            var query = originalListing?.Symbol ?? "";
            if (search.Text == query) await Search();
            else search.Text = query;
        });
        change.IsVisible = existing is null || opening || existing.QuoteId == null;
        change.HorizontalOptions = LayoutOptions.Start;
        selected = Stack(Card(caption, listingDetails, change));
        selected.IsVisible = false;
        retry = Button(L.T("Retry price lookup"), LoadPrice);
        statementFields = Stack(Field(L.F($"Total statement value ({currency})"), statementValue, L.T("Use the total value on your statement for a holding without a published price.")), Field(L.T("Valuation date"), date));
        weightUnit.ItemsSource = new[] { L.T("Grams"), L.T("Troy ounces") };
        weightUnit.SelectedIndex = existing is null ? 0 : 1;
        SemanticProperties.SetDescription(weightUnit, L.T("Weight unit"));
        var weightUnitField = InputSurface.Wrap(weightUnit);
        weightUnitField.Margin = new Thickness(8, 0, 0, 0);
        var quantityRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        quantityRow.Add(InputSurface.Wrap(units)); quantityRow.Add(weightUnitField, 1);
        valuation = Stack(kindField, Stack(unitsLabel, quantityRow), quote, retry, statementFields, total);
        valuation.IsVisible = retry.IsVisible = statementFields.IsVisible = false;
        page.Form.Add(lookup); page.Form.Add(selected); page.Form.Add(valuation);
        var costField = Field(L.F($"Purchase amount paid from account cash ({currency})"), paid);
        costField.IsVisible = purchase;
        if (purchase) paid.Text = existing?.Cost.ToString("0.00", L.NumberCulture);
        if (existing is null && !opening)
        {
            var funding = new Picker { AutomationId = "holding-funding", ItemsSource = new[] {
                L.T("Already owned"), L.T("Bought with account cash") }, SelectedIndex = purchase ? 1 : 0 };
            funding.SelectedIndexChanged += (_, _) => {
                this.purchase = funding.SelectedIndex == 1;
                costField.IsVisible = this.purchase;
                UpdateTotal();
            };
            valuation.Add(Field(L.T("How was this holding added?"), funding, L.T("Choose Already owned for an opening position. For a new purchase, enter the amount you paid and it will be deducted from this account’s cash.")));
        }
        var boughtOn = new DatePicker { Date = existing?.PurchasedOn?.ToDateTime(TimeOnly.MinValue) ?? (existing == null ? DateTime.Today : null),
            MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
        var purchasedDate = Field(L.T("Purchase date"), boughtOn);
        purchasedDate.SetBinding(VisualElement.IsVisibleProperty, new Binding(nameof(VisualElement.IsVisible), source: costField));
        valuation.Add(costField);
        valuation.Add(purchasedDate);
        var holdingId = existing?.Id ?? Guid.NewGuid();
        save = page.Finish(async () => {
            if (!Active) throw new InvalidOperationException(L.T("Reopen this holding to see the latest valuation."));
            if (instrument is null || !TryValue(out var amount, out var price, out _))
                throw new ArgumentException(L.T("Select a holding with a price and enter its quantity."));
            var holding = new InvestmentHolding(holdingId, account, types[kind.SelectedIndex], instrument.Name,
                instrument.Symbol, instrument.Exchange, amount, this.purchase ? ReadMoney(paid, "cost", false) : 0, price,
                statementFields.IsVisible ? DateOnly.FromDateTime(date.Date ?? DateTime.Today) : asOf) { QuoteId = instrument.QuoteId, NativePrice = statementFields.IsVisible ? null : nativeQuote,
                    PurchasedOn = this.purchase && boughtOn.Date is DateTime bought ? DateOnly.FromDateTime(bought) : null };
            commit(new(holding, history));
            await page.Navigation.PopModalAsync();
            refresh?.Invoke();
        });
        units.TextChanged += (_, _) => UpdateTotal();
        weightUnit.SelectedIndexChanged += (_, _) => {
            if (unitValue.HasValue) quote.Text = PriceCaption();
            UpdateTotal();
        };
        statementValue.TextChanged += (_, _) => UpdateTotal();
        paid.TextChanged += (_, _) => UpdateTotal();
        search.TextChanged += async (_, _) => await Search();
        page.Unloaded += (_, _) => CancelRequest();

        if (existing is not null)
        {
            instrument = new(existing.Name, existing.Symbol, existing.Exchange, "") { QuoteId = existing.QuoteId };
            Describe(instrument);
            selected.IsVisible = valuation.IsVisible = true; lookup.IsVisible = false;
            nativeQuote = existing.NativePrice; unitValue = existing.UnitValue; history = initialHistory; asOf = existing.AsOf;
            kindField.IsVisible = existing.QuoteId == null;
            statementFields.IsVisible = existing.QuoteId == null && existing.Symbol.Length == 0;
            unitsLabel.Text = QuantityLabel(existing.QuoteId);
            weightUnit.IsVisible = MarketPrices.IsSpotGold(existing.QuoteId);
            if (statementFields.IsVisible) statementValue.Text = L.Input(existing.Units * existing.UnitValue);
            date.Date = existing.AsOf.ToDateTime(TimeOnly.MinValue);
            quote.Text = statementFields.IsVisible ? "" : PriceCaption();
            quote.IsVisible = !statementFields.IsVisible;
        }
        UpdateTotal();
    }

    private void CancelRequest()
    {
        pending?.Cancel(); pending?.Dispose(); pending = null;
    }

    private CancellationToken BeginRequest()
    {
        CancelRequest();
        pending = new();
        return pending.Token;
    }

    private async Task Search()
    {
        var token = BeginRequest();
        var query = search.Text?.Trim() ?? "";
        listings = null;
        matches.Clear(); suggestions.Refresh(); visibleMatches = 6; more.IsVisible = false;
        manual.IsVisible = false;
        message.IsVisible = false;
        if (query.Length == 0) return;
        try
        {
            await Task.Delay(400, token);
            message.Text = L.T("Searching…"); message.IsVisible = true;
            var rows = await provider.FindListings(query, currency, token);
            if (token.IsCancellationRequested || !Active) return;
            listings = rows;
            ShowMatches();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (token.IsCancellationRequested || !Active) return;
            manual.IsVisible = originalListing is null;
            message.Text = L.T("Search is unavailable. Try again in a moment.");
            message.IsVisible = true;
        }
    }

    private void ShowMatches()
    {
        var filter = (MarketCategory)category.SelectedIndex;
        var eligible = listings!.Where(row => originalListing is null ||
            row.Symbol.Equals(originalListing.Symbol, StringComparison.OrdinalIgnoreCase) && row.Exchange.Equals(originalListing.Exchange, StringComparison.OrdinalIgnoreCase));
        matches.Clear();
        foreach (var row in MarketPrices.Suggestions(eligible, filter)) matches.TryAdd(row.ResultLabel, row);
        visibleMatches = 6;
        suggestions.Refresh();
        more.IsVisible = matches.Count > visibleMatches;
        manual.IsVisible = originalListing is null;
        message.Text = filter == MarketCategory.All ? L.T("No priced listing found. Try the ticker or ISIN.") : L.T("No matches in this category. Try All assets or a different search.");
        message.IsVisible = matches.Count == 0;
    }

    private void Select(MarketSymbol match)
    {
        CancelRequest();
        instrument = match;
        lookup.IsVisible = false; selected.IsVisible = valuation.IsVisible = true;
        Describe(match);
        var inferred = match.Kind;
        if (inferred.HasValue) kind.SelectedIndex = (int)inferred.Value;
        kindField.IsVisible = !inferred.HasValue;
        history = null; unitValue = null; statementValue.Text = "";
        date.Date = DateTime.Today; quote.IsVisible = true;
        var label = QuantityLabel(match.QuoteId);
        if (unitsLabel.Text != label) units.Text = "";
        unitsLabel.Text = label;
        weightUnit.IsVisible = MarketPrices.IsSpotGold(match.QuoteId);
        statementFields.IsVisible = match.Symbol.Length == 0;
        quote.IsVisible = !statementFields.IsVisible;
        retry.IsVisible = false;
        if (match.QuoteId is not null) _ = LoadPrice();
        units.Focus();
        UpdateTotal();
    }

    private void Describe(MarketSymbol listing)
    {
        caption.Text = listing.DisplayName;
        listingDetails.Text = listing.ListingDetails;
        listingDetails.IsVisible = listingDetails.Text.Length > 0;
    }

    private async Task LoadPrice()
    {
        if (instrument?.QuoteId is not { } id) return;
        var token = BeginRequest();
        statementFields.IsVisible = retry.IsVisible = false; unitValue = null;
        quote.Text = L.T("Looking up the market price…"); UpdateTotal();
        try
        {
            var prices = await provider.History(id, token, latest: true);
            if (instrument?.Currency is { Length: > 0 } expected && expected != prices.Currency)
                throw new InvalidDataException();
            var native = await provider.ConvertQuote(prices, currency, token);
            var converted = native.Price * native.LedgerRate;
            if (token.IsCancellationRequested || !Active) return;
            if (converted <= 0) throw new InvalidDataException();
            nativeQuote = native; history = prices; unitValue = converted; asOf = prices.Valuation.Date;
            if (!string.IsNullOrWhiteSpace(prices.Isin))
                Describe(instrument! with { Isin = prices.Isin });
            quote.Text = PriceCaption();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception) {
            if (token.IsCancellationRequested || !Active) return;
            quote.Text = L.T("Price unavailable. Retry or choose another listing.");
            retry.IsVisible = true;
        }
        UpdateTotal();
    }

    private static string QuantityLabel(string? id) => MarketPrices.IsSpotGold(id) ? L.T("Fine gold weight") : MarketPrices.IsSpotMetal(id) ? L.T("Troy ounces held") :
        MarketPrices.IsNominalBond(id) ? L.T("Face value held (CHF)") : L.T("Units held");

    private bool EnteredInGrams => weightUnit.IsVisible && weightUnit.SelectedIndex == 0;

    private string PriceCaption()
    {
        var price = unitValue!.Value;
        if (EnteredInGrams) return L.F($"Price per gram · {currency} {(price / GramsPerTroyOunce).ToString("0.00####", L.NumberCulture)} · {L.Date(asOf)}");
        if (weightUnit.IsVisible) return L.F($"Price per troy ounce · {currency} {price.ToString("0.00####", L.NumberCulture)} · {L.Date(asOf)}");
        return L.F($"Price per unit · {currency} {price.ToString("0.00########", L.NumberCulture)} · {L.Date(asOf)}");
    }

    private static bool Number(Entry field, out decimal value) => decimal.TryParse((field.Text ?? "").Trim().Replace(',', '.'),
        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private bool TryValue(out decimal amount, out decimal price, out decimal value)
    {
        value = 0; price = unitValue ?? 0;
        if (!Number(units, out amount) || amount <= 0) return false;
        try
        {
            if (EnteredInGrams)
            {
                amount /= GramsPerTroyOunce;
                if (amount == 0) return false;
            }
            if (statementFields.IsVisible)
            {
                if (!L.TryMoney(statementValue.Text, out value) || value < 0) return false;
                price = value / amount;
                return decimal.Round(price * amount, 2) == value;
            }
            if (!unitValue.HasValue) return false;
            value = decimal.Round(amount * price, 2); return true;
        }
        catch (OverflowException) { return false; }
    }

    private void UpdateTotal()
    {
        var valid = TryValue(out _, out _, out var value) && instrument != null;
        total.Text = valid ? L.F($"Holding value · {L.Money(value)}") : "";
        total.IsVisible = valid;
        save.IsEnabled = valid && (!purchase || (L.TryMoney(paid.Text, out var cost) && cost > 0));
    }
}
