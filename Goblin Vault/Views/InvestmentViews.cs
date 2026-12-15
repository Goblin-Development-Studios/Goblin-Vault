using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.CapitalPriceRefresh;

namespace Goblin_Vault.Views;

internal sealed class InvestmentViews
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    internal static readonly MarketPrices Provider = new(Client);
    internal static string KindName(HoldingKind kind) => L.T(kind switch {
        HoldingKind.Stock => "Stocks", HoldingKind.ETF => "ETFs", HoldingKind.Crypto => "Crypto",
        HoldingKind.Bond => "Bonds", HoldingKind.PreciousMetal => "Precious metals", _ => "Pillar 3a" });

    private bool refreshing;
    private string refreshStatus = "";

    internal View TotalCapitalHeader(View caption, Action render)
    {
        var button = RefreshButton("capital-refresh", () => RefreshPortfolio(null, render), true);
        button.IsEnabled = !refreshing;
        SemanticProperties.SetDescription(button, L.T("Refresh total capital"));
        var header = Stack(Heading(caption, button));
        if (refreshing || refreshStatus.Length > 0)
            header.Add(Text(refreshing ? L.T("Refreshing prices…") : refreshStatus, 13, Colors.White));
        return header;
    }

    public void ForAccount(ContentPage owner, VerticalStackLayout body, FundAccount fund, Action render)
    {
        var profile = PersonalFinances.Instance.Profile;
        var positions = profile.Holdings.Where(h => h.AccountId == fund.Id).ToArray();
        var (cash, invested) = FundBalances.Breakdown(profile, fund, DateOnly.FromDateTime(DateTime.Today),
            FinanceWorkspaceService.Instance.Transactions, PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements);
        cash += Community.Current.Owned(fund.Id)?.Adjustment ?? 0;
        var caption = Text(L.T("Account value"), 15, Brass, true);
        var refresh = RefreshButton("portfolio-refresh", () => RefreshPortfolio(fund.Id, render), true);
        refresh.IsEnabled = !refreshing && positions.Any(IsLinked);
        var total = Text(L.Money(cash + invested), 36, Colors.White, true);
        total.AutomationId = "capital-current-balance";
        var balance = Stack(Heading(AccountPresentation.WithGroup(caption,Colors.White,AccountPresentation.Shared(fund.Id)), refresh), total, new BoxView { HeightRequest = 1, Color = Brass.WithAlpha(.32f) },
            Columns(125, Stack(Text(L.T("Cash balance"), 13, Brass), Text(L.Money(cash), 18, Colors.White, true)),
                         Stack(Text(L.T("Investments"), 13, Brass), Text(L.Money(invested), 18, Colors.White, true))));
        var status = positions.Length > 0 && !positions.Any(IsLinked) ? L.T("These holdings use manual prices.") : refreshStatus;
        if (status.Length > 0 || refreshing) balance.Add(Text(refreshing ? L.T("Refreshing prices…") : status, 13, Colors.White));
        var openStatement = new TapGestureRecognizer();
        openStatement.Tapped += async (_, _) => await AccountStatementView.Open(owner, fund.Id);
        total.GestureRecognizers.Add(openStatement);
        body.Add(AccountPresentation.Balance(AccountPresentation.Look(profile,fund.Id),balance));
        body.Add(Button(L.T("Cash activity"), () => AccountStatementView.Open(owner, fund.Id)));
        GettingStartedPage.OfferTopic(body, "guide-investment-account");
        var add = Button(L.T("Add holding"), () => Edit(owner, fund.Id, null, render)); add.AutomationId = "add-holding";
        add.ImageSource = AppIcons.Source(AppIcons.Add, Green, 16);
        body.Add(Heading(Text(L.T("Holdings"), 22, Ink, true), add));
        foreach (var sale in profile.HoldingSales.Where(s => s.AccountId == fund.Id).OrderByDescending(s => s.Date).Take(10))
            body.Add(Text(L.F($"Sold {sale.Units:G29} · {sale.Name} · {L.Date(sale.Date)} · {L.Money(sale.Gross - sale.Fees)}"), 14, Muted));
        if (positions.Length == 0) body.Add(Text(L.T("No holdings yet."), 15, Muted));
        foreach (var group in positions.GroupBy(h => h.Kind).OrderBy(g => KindName(g.Key)))
        {
            var list = Stack(Text(KindName(group.Key), 13, Muted, true));
            foreach (var h in group.OrderBy(h => h.Name))
            {
                var amount = L.Money(h.Units * h.UnitValue);
                var detail = string.Join(" · ", new[] { h.Symbol, Quantity(h) }.Where(s => s.Length > 0));
                var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(16) }, ColumnSpacing = 8,
                    MinimumHeightRequest = 64, Padding = new Thickness(0, 4) };
                row.Add(Stack(Text(MarketPrices.IsSpotGold(h.QuoteId) ? L.T("Physical gold") : h.Name, 16, Ink, true), Text(detail, 13, Muted)));
                var value = Text(amount, 17, Ink, true); value.VerticalOptions = LayoutOptions.Center; row.Add(value, 1);
                row.Add(new Image { Source = AppIcons.Source(AppIcons.Next, Muted, 16) }, 2);
                var open = Button("", () => Open(owner, h.Id));
                open.AutomationId = $"open-holding-{h.Id:N}"; open.BorderWidth = 0; open.BackgroundColor = Colors.Transparent;
                SemanticProperties.SetDescription(open, $"{h.Name} · {detail} · {amount}");
                row.Add(open); Grid.SetColumnSpan(open, 3);
                list.Add(new BoxView { HeightRequest = 1, Color = Line }); list.Add(row);
            }
            body.Add(Card(list));
        }
    }

    private static Grid Heading(View label, Button action)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
        label.VerticalOptions = LayoutOptions.Center; row.Add(label); row.Add(action, 1);
        return row;
    }

    private static Button RefreshButton(string id, Func<Task> action, bool dark = false)
    {
        var button = Button(L.T("Refresh"), action); button.AutomationId = id;
        button.TextColor = dark ? Colors.White : Green; button.BackgroundColor = dark ? Pine : Canvas;
        button.BorderColor = dark ? Brass.WithAlpha(.55f) : Line;
        button.ImageSource = AppIcons.Source(AppIcons.Refresh, button.TextColor, 16);
        button.Padding = new Thickness(12, 4); button.MinimumHeightRequest = 44; button.CornerRadius = 18;
        SemanticProperties.SetDescription(button, L.T("Refresh market prices"));
        return button;
    }

    private static string Quantity(InvestmentHolding h)
    {
        var n = h.Units.ToString(MarketPrices.IsSpotGold(h.QuoteId) ? "0.##########" : "G29", L.NumberCulture);
        return MarketPrices.IsNominalBond(h.QuoteId) ? L.F($"CHF {n} face value") :
            MarketPrices.IsSpotMetal(h.QuoteId) ? L.F($"{n} troy oz") : L.F($"{n} units");
    }

    private static async Task<string?> LegacyKey(string user)
    {
        try { return await SecureStorage.Default.GetAsync("market.twelvedata." + user); }
        catch (Exception ex) when (ex is FeatureNotSupportedException or IOException or System.Security.Cryptography.CryptographicException) { return null; }
    }

    private async Task RefreshPortfolio(Guid? id, Action render)
    {
        if (refreshing) return;
        var user = AccountData.UserId; var store = PersonalFinances.Instance; var currency = L.Currency;
        bool CurrentVault() => user == AccountData.UserId && ReferenceEquals(store, PersonalFinances.Instance) && currency == L.Currency;
        refreshing = true; render();
        try
        {
            var needsKey = store.Profile.Holdings.Any(h => (id == null || h.AccountId == id) && h.QuoteId == null && h.Symbol.Length > 0);
            var key = needsKey ? await LegacyKey(user) : null;
            var (updated, linked, manual) = await CapitalPriceRefresh.Run(Client, store, id, currency, key, CurrentVault,
                (holding, history) => SaveHistory(new(holding, history)));
            if (!CurrentVault()) return;
            var time = DateTime.Now.ToString("t", L.NumberCulture);
            if (linked == 0) refreshStatus = L.T("Recalculated from saved balances.");
            else if (updated == linked) refreshStatus = L.F($"Checked at {time}");
            else refreshStatus = L.F($"{updated} of {linked} market values checked · {time}") + " · " + L.T("Previous prices kept where unavailable.");
            if (manual > 0 && linked > 0) refreshStatus += " · " + L.F($"{manual} manually valued");
        }
        finally { refreshing = false; if (user == AccountData.UserId) render(); }
    }

    private static Task Edit(ContentPage owner, Guid account, InvestmentHolding? existing, Action refresh)
    {
        var store = PersonalFinances.Instance;
        return HoldingEditor.Open(owner, Provider, account, existing, existing?.Cost > 0,
            existing != null ? "Edit holding" : "Add holding", draft => {
                if (existing != null && store.Profile.Holdings.SingleOrDefault(h => h.Id == existing.Id) != existing)
                    throw new InvalidOperationException(L.T("Reopen this holding to see the latest valuation."));
                store.SaveHolding(draft.Holding);
                SaveHistory(draft);
            }, refresh);
    }

    internal static Task OpeningHolding(ContentPage owner, Guid account, HoldingDraft? existing, Action<HoldingDraft> stage) =>
        HoldingEditor.Open(owner, Provider, account, existing?.Holding, false, "Opening holding", stage,
            initialHistory: existing?.History, opening: true);

    internal static void SaveHistory(HoldingDraft draft)
    {
        if (draft.History is not null) Cache(draft.Holding.Id, Merge(ReadCache(draft.Holding), draft.History));
    }

    private static string CacheFile(Guid id) => Path.Combine(AccountData.DirectoryPath, $"market-{id:N}.json");
    private static PriceHistory? ReadCache(InvestmentHolding h)
    {
        try
        {
            var file = CacheFile(h.Id);
            if (!File.Exists(file)) return null;
            var cached = JsonSerializer.Deserialize<PriceHistory>(File.ReadAllText(file));
            return cached is { Points.Length: > 0 } && cached.QuoteId == h.QuoteId &&
                string.Equals(cached.Symbol, h.Symbol, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(cached.Exchange, h.Exchange, StringComparison.OrdinalIgnoreCase) ? cached : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static PriceHistory Merge(PriceHistory? stored, PriceHistory fresh)
    {
        if (stored is null || stored.Currency != fresh.Currency || stored.QuoteId != fresh.QuoteId || stored.Source != fresh.Source) return fresh;
        var points = stored.Points.ToDictionary(p => p.Date);
        foreach (var p in fresh.Points)
        {
            if (!p.HasCandle && points.TryGetValue(p.Date, out var old) && old.HasCandle && old.Price == p.Price) continue;
            points[p.Date] = p;
        }
        var quote = fresh.Intraday;
        if (stored.Intraday is { } previous && previous.Date > fresh.Points[^1].Date &&
            (quote is null || previous.Date > quote.Date || previous.Date == quote.Date && previous.Time > quote.Time)) quote = previous;
        return fresh with { Points = points.Values.OrderBy(p => p.Date).TakeLast(370).ToArray(), Intraday = quote };
    }

    private static void Cache(Guid id, PriceHistory history)
    {
        var file = CacheFile(id);
        try
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(history));
            File.Move(file + ".tmp", file, true);
        }
        catch (IOException) { /* Account values are persisted separately. */ }
        catch (UnauthorizedAccessException) { }
    }

    private static async Task Open(ContentPage owner, Guid id)
    {
        var store = PersonalFinances.Instance; var user = AccountData.UserId;
        var saved = store.Profile.Holdings.SingleOrDefault(h => h.Id == id);
        if (saved is null) return;
        var legacyKey = saved is { QuoteId: null, Symbol.Length: > 0 } ? await LegacyKey(user) : null;
        if (user != AccountData.UserId) return;
        var page = new VaultPage(); var chart = new MarketChart();
        var navigation = new NavigationPage(page);
        var history = ReadCache(saved);
        bool busy = false;
        string status = "";


        async Task Fetch(bool updateValue)
        {
            if (busy || user != AccountData.UserId || store.Profile.Holdings.SingleOrDefault(h => h.Id == id) is not { } h || !IsLinked(h)) return;
            var currency = L.Currency;
            busy = true; status = ""; Render();
            try
            {
                var fetched = await Provider.SavedListing(h, legacyKey, updateValue || history is null || h.AsOf > history.Valuation.Date);
                var quote = updateValue ? await (fetched.QuoteId is null ? new MarketPrices(Client, legacyKey!) : Provider).ConvertQuote(fetched, currency) : null;
                if (user != AccountData.UserId || !store.Profile.Holdings.Contains(h) || currency != L.Currency) return;
                history = Merge(history, fetched); Cache(id, history);
                if (quote != null)
                {
                    var count = store.ApplyMarketValues([(h, quote.Price * quote.LedgerRate, fetched.Valuation.Date)],
                        fetched.QuoteId is { } listing ? new Dictionary<Guid, string> { [id] = listing } : null, quotes: new Dictionary<Guid, NativeQuote> { [id] = quote });
                    status = count > 0 ? L.F($"Checked at {DateTime.Now.ToString("t", L.NumberCulture)}") : L.T("A newer valuation is already saved.");
                }
                if (history.Points.Length < 2) status = L.T("Only the latest price is available. Refresh to try again.");
            }
            catch (Exception ex) when (MarketError(ex)) { status = L.T("Prices unavailable. Your saved valuation is shown."); }
            finally { busy = false; if (user == AccountData.UserId && owner.Navigation.ModalStack.Contains(navigation)) Render(); }
        }

        void Render()
        {
            var body = Body();
            if (user != AccountData.UserId || store.Profile.Holdings.SingleOrDefault(h => h.Id == id) is not { } h)
            { page.SetSurface(Scroll(body)); return; }
            var symbol = MarketPrices.DisplaySymbol(h.QuoteId, h.Symbol);
            Prepare(page, symbol.Length > 0 ? symbol : h.Name);
            var quoteId = h.QuoteId;
            if (history != null && (quoteId != null && history.QuoteId != quoteId || !string.Equals(history.Symbol, h.Symbol, StringComparison.OrdinalIgnoreCase)))
                history = ReadCache(h);
            var venue = string.Join(" · ", new[] { symbol, h.Exchange, KindName(h.Kind) }.Where(s => s.Length > 0));
            var heading = Text(venue, 14, Green, true);
            var refresh = RefreshButton("holding-refresh", () => Fetch(true));
            refresh.IsEnabled = !busy; refresh.IsVisible = IsLinked(h);
            body.Add(Heading(heading, refresh));
            body.Add(Text(MarketPrices.IsSpotGold(quoteId) ? L.T("Physical gold") : h.Name, 20, Ink, true));
            // The chart uses the listing currency. The position below uses the ledger currency.
            var last = history?.Valuation;
            var chartCurrency = history?.Currency ?? L.Currency;
            if (last?.Date < h.AsOf) last = null;
            var shownCurrency = last is null ? L.Currency : chartCurrency;
            var perUnit = last?.Price ?? h.UnitValue;
            body.Add(Text(shownCurrency + " " + perUnit.ToString("#,0.00########", L.NumberCulture), 36, Ink, true));
            var source = history is null ? "" : history.Source ?? ((MarketPrices.IsNominalBond(history.QuoteId) || history.QuoteId?.StartsWith("SIX:", StringComparison.Ordinal) == true)
                ? "SIX Swiss Exchange" : history.QuoteId is null ? "Twelve Data" : "okama");
            var quoteCaption = history?.Intraday is { } tick && tick.Date == last?.Date
                ? L.F($"{L.Date(tick.Date)} {tick.Time.ToString("HH:mm", L.NumberCulture)} Zürich · {tick.DelayMinutes} min delay") : L.Date(last?.Date ?? h.AsOf);
            var priceLabel = MarketPrices.IsSpotMetal(quoteId) ? L.T("Spot price per troy ounce") : L.T("Price per unit");
            body.Add(Text(string.Join(" · ", new[] { priceLabel, quoteCaption, source }.Where(s => s.Length > 0)), 13, Muted));
            if (busy || status.Length > 0) body.Add(Text(busy ? L.T("Refreshing prices…") : status, 13, Muted));
            if (chart.Parent is Layout prior) prior.Remove(chart);
            var points = history?.Points ?? store.Profile.HoldingMarks.Where(m => m.HoldingId == id && m.Currency == L.Currency)
                .OrderBy(m => m.Date).Select(m => new ClosingPrice(m.Date, m.UnitValue)).ToArray();
            chart.Update(points, chartCurrency, busy); body.Add(chart);
            var position = Card(Text(L.T("Your position"), 15, Muted, true), Text(L.Money(h.Units * h.UnitValue), 26, Green, true),
                Text(Quantity(h) + " · " + L.Date(h.AsOf), 14, Muted));
            body.Add(position);
            if (h.NativePrice is {} native && native.Currency != L.Currency)
                body.Add(Text(L.F($"{native.Currency} {native.Price:G8} per unit · FX {native.LedgerRate:G8} on {L.Date(native.RateDate)}"), 14, Muted));
            body.Add(Button(L.T("Record sale"), async () => {
                var form = new FinanceFormPage(L.T("Record sale"));
                var units = Entry("", money: true); var gross = Entry("0.00", money: true); var fees = Entry("0.00", "0", true);
                var day = new DatePicker { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
                form.Form.Add(Text(h.Name, 18, bold: true));
                form.Form.Add(Field(L.T("Units sold"), units));
                form.Form.Add(Field(L.F($"Total proceeds before fees ({L.Currency})"), gross));
                form.Form.Add(Field(L.F($"Fees ({L.Currency})"), fees)); form.Form.Add(Field(L.T("Date"), day));
                form.Finish(async () => {
                    if (user != AccountData.UserId || !decimal.TryParse(units.Text?.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var quantity)) throw new ArgumentException(L.T("Check the units sold."));
                    store.SellHolding(h, quantity, ReadMoney(gross, "proceeds", false), ReadMoney(fees, "fees", true), DateOnly.FromDateTime(day.Date ?? DateTime.Today));
                    await form.Navigation.PopModalAsync();
                    if (quantity == h.Units) await page.Navigation.PopModalAsync(); else Render();
                });
                await page.Navigation.PushModalAsync(new NavigationPage(form));
            }));
            body.Add(Actions(Button(L.T("Edit holding"), () => Edit(page, h.AccountId, h, Render)), Button(L.T("Remove holding"), async () => {
                if (!await page.DisplayAlertAsync(L.T("Remove holding"), h.Name, L.T("Remove"), L.T("Cancel")) || user != AccountData.UserId) return;
                store.RemoveHolding(id); File.Delete(CacheFile(id)); await page.Navigation.PopModalAsync();
            })));
            page.SetSurface(Scroll(body));
        }

        page.Appearing += (_, _) => Render(); RefreshWithAccount(page, Render);
        Render(); await owner.Navigation.PushModalAsync(navigation);
        if (IsLinked(saved) && (history is null || history.Points.Length < 2 || history.Valuation.Date < saved.AsOf ||
            saved.QuoteId?.StartsWith("SIX:", StringComparison.Ordinal) == true && !history.Points.Any(p => p.HasCandle)))
            await Fetch(false);
    }
}
