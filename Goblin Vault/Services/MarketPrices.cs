using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal enum MarketCategory { All, PhysicalAssets, Crypto, Stocks, ETFs, Bonds, Funds }

internal sealed record MarketSymbol(string Name, string Symbol, string Exchange, string Type)
{
    public string? QuoteId { get; init; }
    public string Currency { get; init; } = "";
    public string Isin { get; init; } = "";
    public string VenueId { get; init; } = "";
    public string DisplayName => MarketPrices.IsSpotGold(QuoteId) ? L.T("Physical gold") : Name;
    public string ResultLabel => DisplayName + "\n" + ListingDetails;
    public string ListingDetails => MarketPrices.IsSpotGold(QuoteId)
        ? string.Join(" · ", new[] { L.T("Spot price per troy ounce"), Currency }.Where(s => s.Length > 0))
        : string.Join(" · ", new[] { MarketPrices.DisplaySymbol(QuoteId, Symbol),
        Exchange == "SIX" ? "SIX Swiss Exchange" : Exchange, Currency, Isin }.Where(s => s.Length > 0));
    public HoldingKind? Kind => Type.ToUpperInvariant() switch {
        "ETF" or "EXCHANGE TRADED FUND" => HoldingKind.ETF,
        "STOCK" or "COMMON STOCK" or "PREFERRED STOCK" or "EQUITY" => HoldingKind.Stock,
        "CRYPTO" or "DIGITAL CURRENCY" => HoldingKind.Crypto, "BOND" => HoldingKind.Bond,
        "SPOT METAL" => HoldingKind.PreciousMetal, _ => null };
    public MarketCategory? Category => Kind switch {
        HoldingKind.PreciousMetal => MarketCategory.PhysicalAssets, HoldingKind.Crypto => MarketCategory.Crypto,
        HoldingKind.Stock => MarketCategory.Stocks, HoldingKind.ETF => MarketCategory.ETFs, HoldingKind.Bond => MarketCategory.Bonds,
        _ when Type.Equals("Fund", StringComparison.OrdinalIgnoreCase) || Type.Equals("Mutual fund", StringComparison.OrdinalIgnoreCase) => MarketCategory.Funds,
        _ => null };
    public override string ToString() => string.Join(" · ", new[] { Name, Symbol, Exchange, Currency, Type }.Where(s => s.Length > 0));
}
internal sealed record ClosingPrice(DateOnly Date, decimal Price, decimal? Open = null, decimal? High = null, decimal? Low = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasCandle => Open is > 0 && Low is > 0 && High >= Math.Max(Open.Value, Price) && Low <= Math.Min(Open.Value, Price);
}
internal sealed record MarketQuote(DateOnly Date, TimeOnly Time, decimal Price, int DelayMinutes);
internal sealed record PriceHistory(string Symbol, string Exchange, string Currency, ClosingPrice[] Points)
{
    public string? QuoteId { get; init; }
    public string? Source { get; init; }
    public string Isin { get; init; } = "";
    public MarketQuote? Intraday { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ClosingPrice Valuation => Intraday is { } quote && quote.Date > Points[^1].Date ? new(quote.Date, quote.Price) : Points[^1];
}

internal sealed class MarketPrices(HttpClient http, string apiKey = "")
{
    private static string Get(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private async Task<JsonDocument> Request(string path)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException(L.T("No closing prices available."));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twelvedata.com/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("apikey", apiKey);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new IOException(L.F($"Market data is unavailable (HTTP {(int)response.StatusCode})."));
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (Get(doc.RootElement, "status") == "error")
        {
            doc.Dispose();
            throw new InvalidOperationException(L.T("The provider could not return this data. Check your key, market coverage or request limit."));
        }
        return doc;
    }

    private const string PublicApi = "https://api.okama.io/api/";
    private static readonly MarketSymbol GoldSpot = new("Physical gold", "XAUUSD", "FX", "Spot metal") { QuoteId = "XAUUSD.FX", Currency = "USD" };

    private static bool WantsPhysicalGold(string query) => query.ToLowerInvariant() is
        "gold" or "physical gold" or "gold bullion" or "gold bar" or "gold bars" or "spot gold" or "gold spot" or
        "xau" or "xauusd" or "xau/usd" or "xauusd.fx" or "feingold" or "goldbarren" or "physisches gold" or
        "oro" or "oro fisico" or "oro puro";

    // Directory IDs stay stable across refreshes. In particular, TRU-USD.CC is Truebit, not TrueFi.
    private sealed record KrakenMarket(string Name, string Ticker, string DirectorySymbol)
    {
        public string Pair => Ticker + "USD";
        public string Id => DirectorySymbol + ".CC";
        public MarketSymbol Listing => new(Name, DirectorySymbol, "CC", "Crypto") { Currency = "USD", QuoteId = Id };
    }

    private static readonly KrakenMarket[] PreciseCryptoMarkets = [
        new("Bonk", "BONK", "BONK-USD"), new("TrueFi", "TRU", "TRU7725-USD")
    ];

    private static KrakenMarket? KrakenListing(string? id) => PreciseCryptoMarkets.FirstOrDefault(
        market => market.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static string DisplaySymbol(string? id, string symbol) =>
        KrakenListing(id) is { } market ? market.Ticker + "/USD" : symbol;

    public async Task<MarketSymbol[]> Search(string input, string currency = "", CancellationToken cancellationToken = default, string? exactExchange = null)
        => Suggestions(await FindListings(input, currency, cancellationToken, exactExchange), MarketCategory.All);

    internal static MarketSymbol[] Suggestions(IEnumerable<MarketSymbol> listings, MarketCategory category) =>
        listings.Where(row => category == MarketCategory.All || row.Category == category).Take(24).ToArray();

    internal async Task<MarketSymbol[]> FindListings(string input, string currency, CancellationToken cancellationToken, string? exactExchange = null)
    {
        var query = input.Trim();
        if (query.Length == 0) return [];
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var policy = terms.Select(ShareClass).FirstOrDefault(s => s.Length > 0) ?? "";
        var baseName = policy.Length == 0 ? query : string.Join(" ", terms.Where(t => ShareClass(t) == "" && !t.Equals("ETF", StringComparison.OrdinalIgnoreCase)));
        var escaped = Uri.EscapeDataString(baseName.Length > 0 ? baseName : query);
        var priced = ReadDirectory(PublicApi + "search/" + escaped, ReadPublicSymbols, cancellationToken);
        bool isin = Regex.IsMatch(query, "^[A-Za-z]{2}[A-Za-z0-9]{9}[0-9]$");
        var directory = isin ? Task.FromResult<MarketSymbol[]?>(null)
            : ReadDirectory("https://api.twelvedata.com/symbol_search?outputsize=100&symbol=" + escaped, ReadListings, cancellationToken);
        var swiss = isin || Regex.IsMatch(query, "^[A-Za-z0-9._-]{1,12}$")
            ? ReadDirectory(SwissUrl(isin ? "ISIN" : "ValorSymbol", query.ToUpperInvariant()), ReadSwissSymbols, cancellationToken)
            : Task.FromResult<MarketSymbol[]?>(null);
        await Task.WhenAll(priced, directory, swiss);
        var cryptoMatches = PreciseCryptoMarkets.Where(m => m.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ||
            m.Ticker.Equals(query, StringComparison.OrdinalIgnoreCase) || m.DirectorySymbol.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            (m.Ticker + "/USD").Equals(query, StringComparison.OrdinalIgnoreCase)).Select(m => m.Listing).ToArray();
        var wantsGold = WantsPhysicalGold(query);
        if (priced.Result is null && directory.Result is null && swiss.Result is null && cryptoMatches.Length == 0 && !wantsGold)
            throw new IOException(L.T("Instrument search is unavailable. Try again or enter the holding manually."));

        var listings = cryptoMatches.Concat(priced.Result ?? []).Concat(directory.Result ?? []).Concat(swiss.Result ?? []);
        return (wantsGold ? listings.Prepend(GoldSpot) : listings)
            .Where(row => row.QuoteId is not null && (exactExchange == null ||
                row.Symbol.Equals(query, StringComparison.OrdinalIgnoreCase) && row.Exchange.Equals(exactExchange, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(row => (row.Symbol.ToUpperInvariant(), row.Exchange.ToUpperInvariant(), row.Currency))
            .OrderByDescending(row => wantsGold && row.QuoteId == GoldSpot.QuoteId)
            .ThenByDescending(row => row.Symbol.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                KrakenListing(row.QuoteId)?.Ticker.Equals(query, StringComparison.OrdinalIgnoreCase) == true)
            .ThenByDescending(row => row.Kind is (HoldingKind.Stock or HoldingKind.Crypto or HoldingKind.PreciousMetal) && row.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                row.Kind == HoldingKind.Crypto && row.Symbol.Split('-')[0].Equals(query, StringComparison.OrdinalIgnoreCase) ||
                row.Kind == HoldingKind.PreciousMetal && row.Name.StartsWith(query + " Spot ", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(row => policy.Length > 0 && row.Name.Split(' ').Any(t => ShareClass(t) == policy))
            .ThenByDescending(row => row.Name.StartsWith(baseName, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(row => row.Currency == currency)
            .ThenBy(row => row.Name.Length)
            .ToArray();
    }

    public async Task<PriceHistory> SavedListing(InvestmentHolding holding, string? legacyKey, bool latest)
    {
        if (holding.QuoteId is { } id) return await History(id, latest: latest);
        if (!string.IsNullOrWhiteSpace(legacyKey))
            return await new MarketPrices(http, legacyKey).History(holding.Symbol, holding.Exchange);
        if (holding.Symbol.Length == 0 || holding.Exchange.Length == 0)
            throw new InvalidDataException(L.T("No closing prices available."));

        var matches = (await Search(holding.Symbol, exactExchange: holding.Exchange)).Where(row =>
            row.Kind == holding.Kind && !IsNominalBond(row.QuoteId) && !IsSpotMetal(row.QuoteId)).ToArray();
        if (matches.Length != 1) throw new InvalidDataException(L.T("No closing prices available."));
        return await History(matches[0].QuoteId!, latest: latest);
    }

    private static string ShareClass(string word) => word.Trim('.', '(', ')').ToLowerInvariant() switch {
        "acc" or "accumulation" or "accumulating" => "acc", "dist" or "distributing" or "distribution" => "dist", _ => "" };

    private async Task<MarketSymbol[]?> ReadDirectory(string url, Func<JsonElement, MarketSymbol[]> parse, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return parse(json.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null; // The other directory can still answer.
        }
    }

    private static MarketSymbol[] ReadPublicSymbols(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        if (root.GetArrayLength() == 0) return [];
        if (root[0].ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        var fields = new Dictionary<string, int>();
        var index = 0;
        foreach (var cell in root[0].EnumerateArray())
        {
            if (cell.ValueKind != JsonValueKind.String || !fields.TryAdd(cell.GetString()!, index++))
                throw new InvalidDataException();
        }
        if (!fields.ContainsKey("symbol") || !fields.ContainsKey("ticker")) throw new InvalidDataException();
        string Field(JsonElement row, string name) =>
            fields.TryGetValue(name, out var index) && index < row.GetArrayLength() && row[index].ValueKind == JsonValueKind.String
                ? row[index].GetString()! : "";
        return root.EnumerateArray().Skip(1).Where(r => r.ValueKind == JsonValueKind.Array &&
            (!fields.ContainsKey("first_date") || Field(r, "first_date").Length > 0)).Select(row => {
            var venue = Field(row, "exchange");
            var ticker = Field(row, "ticker");
            var type = venue == "CC" ? "Crypto" : venue == "FX" && IsSpotMetal(Field(row, "symbol")) ? "Spot metal" : Field(row, "type");
            return new MarketSymbol(Field(row, "name"), ticker, venue, type)
                { Currency = Field(row, "currency"), QuoteId = Field(row, "symbol"), Isin = Field(row, "isin") };
        }).Where(r => r.Symbol.Length > 0 && r.QuoteId?.Length > 0 && r.Currency.Length == 3 &&
            (r.Kind.HasValue || r.Type.Equals("Fund", StringComparison.OrdinalIgnoreCase) ||
             r.Type.Equals("Mutual Fund", StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    private static MarketSymbol[] ReadListings(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException();
        return rows.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object).Select(row => WithSwissQuote(new MarketSymbol(Get(row, "instrument_name"), Get(row, "symbol"),
            Get(row, "exchange"), Get(row, "instrument_type")) { Currency = Get(row, "currency") }))
            .Where(row => row.Symbol.Length > 0).ToArray();
    }

    internal static bool IsSpotMetal(string? id) => id is { Length: 9 } && id.EndsWith(".FX", StringComparison.Ordinal) &&
        id[..3] is "XAU" or "XAG" or "XPT" or "XPD";

    internal static bool IsSpotGold(string? id) => IsSpotMetal(id) && id!.StartsWith("XAU", StringComparison.Ordinal);

    // Domestic bonds are quoted in percent of nominal. Store prices per CHF 1 face value.
    internal static bool IsNominalBond(string? id) => id?.StartsWith("SIX-BOND:", StringComparison.Ordinal) == true;
    private const string SwissPrefix = "SIX:";
    private static string SwissUrl(string field, string value) => "https://www.six-group.com/fqs/closing.json" +
        "?select=ShortName,ISIN,ValorSymbol,TradingBaseCurrency,ClosingPrice,MarketDate,ProductLine,ValorId&pagesize=50&where=" +
        Uri.EscapeDataString(field + "=" + value);

    private static MarketSymbol WithSwissQuote(MarketSymbol row) =>
        row.Exchange == "SIX" && row.Kind is (HoldingKind.ETF or HoldingKind.Stock) && Regex.IsMatch(row.Symbol, "^[A-Za-z0-9._-]{1,32}$") &&
        Regex.IsMatch(row.Currency, "^[A-Z]{3}$") ? row with { QuoteId = SwissPrefix + row.Symbol + ":" + row.Currency } : row;

    private static IEnumerable<(MarketSymbol Listing, JsonElement Price, JsonElement Date)> SwissRows(JsonElement root)
    {
        if (!root.TryGetProperty("colNames", out var cols) || !root.TryGetProperty("rowData", out var rows))
            throw new InvalidDataException(L.T("No closing prices available."));
        var fields = cols.EnumerateArray().Select(c => c.GetString()).ToList();
        int Index(string name) => fields.IndexOf(name) is var i && i >= 0 ? i : throw new InvalidDataException();
        var sym = Index("ValorSymbol"); var ccy = Index("TradingBaseCurrency"); var name = Index("ShortName");
        var isin = Index("ISIN"); var date = Index("MarketDate"); var price = Index("ClosingPrice"); var kind = Index("ProductLine");
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != fields.Count) continue;
            var type = row[kind].GetString() switch { "ET" => "ETF", "BC" or "DS" => "Stock",
                "DB" when row[ccy].GetString() == "CHF" => "Bond", _ => null };
            if (type is null) continue;
            var listing = new MarketSymbol(row[name].GetString() ?? "", row[sym].GetString() ?? "", "SIX", type) {
                Currency = row[ccy].GetString() ?? "", Isin = row[isin].GetString() ?? "",
                VenueId = fields.IndexOf("ValorId") is var venue && venue >= 0 ? row[venue].GetString() ?? "" : "" };
            if (type == "Bond" && Regex.IsMatch(listing.Isin, "^[A-Z]{2}[A-Z0-9]{9}[0-9]$"))
                listing = listing with { QuoteId = "SIX-BOND:" + listing.Isin + ":CHF" };
            else listing = WithSwissQuote(listing);
            yield return (listing, row[price], row[date]);
        }
    }
    private static MarketSymbol[] ReadSwissSymbols(JsonElement root) => SwissRows(root).Select(r => r.Listing).ToArray();

    private async Task<PriceHistory> SwissClose(string id, CancellationToken token, bool latest)
    {
        var parts = id.Split(':');
        if (parts.Length != 3 || !Regex.IsMatch(parts[1], "^[A-Za-z0-9._-]{1,32}$") || !Regex.IsMatch(parts[2], "^[A-Z]{3}$"))
            throw new InvalidDataException(L.T("No closing prices available."));
        using var document = JsonDocument.Parse(await http.GetStringAsync(SwissUrl(IsNominalBond(id) ? "ISIN" : "ValorSymbol", parts[1]), token));
        var matches = SwissRows(document.RootElement).Where(r => r.Listing.QuoteId == id).ToList();
        if (matches.Count != 1) throw new InvalidDataException(L.T("No closing prices available."));
        var (listing, last, day) = matches[0];
        if (last.ValueKind != JsonValueKind.Number || !last.TryGetDecimal(out var close) || close <= 0 ||
            !DateOnly.TryParseExact(day.ToString(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf) ||
            asOf > DateOnly.FromDateTime(DateTime.UtcNow)) throw new InvalidDataException(L.T("No closing prices available."));
        var officialClose = new ClosingPrice(asOf, close);
        var snapshot = new PriceHistory(listing.Symbol, listing.Exchange, listing.Currency, [officialClose]) { QuoteId = id, Isin = listing.Isin };
        if (listing.VenueId.Length == 0) return snapshot;
        if (latest) snapshot = snapshot with { Intraday = await SwissQuote(listing, asOf, token) };
        try
        {
            var url = "https://www.six-group.com/fqs/charts.json?select=ValorId,ValorSymbol&where=ValorId=" + Uri.EscapeDataString(listing.VenueId)
                + "&columns=Date,Time,Close,Open,High,Low,TotalVolume&netting=1440"
                + FormattableString.Invariant($"&fromdate={asOf.AddYears(-1):yyyyMMdd}&todate={asOf:yyyyMMdd}");
            using var chart = JsonDocument.Parse(await http.GetStringAsync(url, token));
            var rows = chart.RootElement.GetProperty("valors");
            if (rows.GetArrayLength() != 1 || Get(rows[0], "ValorId") != listing.VenueId || Get(rows[0], "ValorSymbol") != listing.Symbol) return snapshot;
            var data = rows[0].GetProperty("data");
            var dates = data.GetProperty("Date");
            decimal? NumberAt(string field, int index) => data.TryGetProperty(field, out var a) && a.ValueKind == JsonValueKind.Array &&
                index < a.GetArrayLength() && a[index].ValueKind == JsonValueKind.Number && a[index].TryGetDecimal(out var v) && v > 0 ? v : null;
            var points = new SortedDictionary<DateOnly, ClosingPrice>();
            for (int i = 0; i < dates.GetArrayLength(); i++)
            {
                if (!DateOnly.TryParseExact(dates[i].ToString(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    || date > asOf || date < asOf.AddYears(-1) || NumberAt("Close", i) is not decimal value) continue;
                points[date] = new(date, date == asOf ? close : value, NumberAt("Open", i), NumberAt("High", i), NumberAt("Low", i));
            }
            points.TryAdd(asOf, officialClose);
            return snapshot with { Points = points.Values.ToArray() };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            return snapshot;
        }
    }

    private async Task<MarketQuote?> SwissQuote(MarketSymbol listing, DateOnly closeDate, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (closeDate >= today) return null;
        var start = closeDate > today.AddDays(-7) ? closeDate.AddDays(1) : today.AddDays(-7);
        var url = "https://www.six-group.com/fqs/charts.json?select=ValorId,ValorSymbol&where=ValorId=" + Uri.EscapeDataString(listing.VenueId)
            + "&columns=Date,Time,Close&netting=5" + FormattableString.Invariant($"&fromdate={start:yyyyMMdd}&todate={today:yyyyMMdd}");
        try
        {
            using var json = JsonDocument.Parse(await http.GetStringAsync(url, token));
            var root = json.RootElement;
            var rows = root.GetProperty("valors");
            if (rows.GetArrayLength() != 1 || Get(rows[0], "ValorId") != listing.VenueId || Get(rows[0], "ValorSymbol") != listing.Symbol ||
                !root.GetProperty("delayMinutes").TryGetInt32(out var delay) || delay < 0) return null;
            var data = rows[0].GetProperty("data");
            var dates = data.GetProperty("Date"); var times = data.GetProperty("Time"); var closes = data.GetProperty("Close");
            var size = dates.GetArrayLength();
            if (size != times.GetArrayLength() || size != closes.GetArrayLength()) return null;
            for (var i = size - 1; i >= 0; i--)
            {
                if (!DateOnly.TryParseExact(dates[i].ToString(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    date < start || date > today || closes[i].ValueKind != JsonValueKind.Number || !closes[i].TryGetDecimal(out var price) || price <= 0 ||
                    times[i].ValueKind != JsonValueKind.Number || !times[i].TryGetDecimal(out var clock) || clock is < 0 or >= 240000 ||
                    !TimeOnly.TryParseExact(decimal.Truncate(clock).ToString("000000", CultureInfo.InvariantCulture), "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
                return new(date, time, price, delay);
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            token.ThrowIfCancellationRequested(); return null;
        }
    }

    private async Task<PriceHistory> KrakenHistory(KrakenMarket market, CancellationToken token)
    {
        var today = new DateTimeOffset(DateTime.UtcNow.Date);
        var first = today.AddYears(-1);
        var url = FormattableString.Invariant($"https://api.kraken.com/0/public/OHLC?pair={market.Pair}&interval=1440&since={first.ToUnixTimeSeconds()}");
        using var document = JsonDocument.Parse(await http.GetStringAsync(url, token));
        var root = document.RootElement;
        if (root.GetProperty("error").GetArrayLength() != 0 || !root.GetProperty("result").TryGetProperty(market.Pair, out var rows)
            || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() < 2)
            throw new InvalidDataException(L.T("No closing prices available."));

        static decimal Price(JsonElement value) =>
            decimal.TryParse(value.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n > 0
                ? n : throw new InvalidDataException(L.T("No closing prices available."));

        var points = new SortedDictionary<DateOnly, ClosingPrice>();
        // Kraken always includes the current, uncommitted candle as the final row.
        for (int i = 0; i < rows.GetArrayLength() - 1; i++)
        {
            var row = rows[i];
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 5 || !row[0].TryGetInt64(out var timestamp))
                throw new InvalidDataException(L.T("No closing prices available."));
            if (timestamp < first.ToUnixTimeSeconds() || timestamp >= today.ToUnixTimeSeconds()) continue;
            var date = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime);
            var point = new ClosingPrice(date, Price(row[4]), Price(row[1]), Price(row[2]), Price(row[3]));
            if (!point.HasCandle) throw new InvalidDataException(L.T("No closing prices available."));
            points[date] = point;
        }
        if (points.Count == 0) throw new InvalidDataException(L.T("No closing prices available."));
        return new(market.DirectorySymbol, "CC", "USD", points.Values.ToArray()) { QuoteId = market.Id, Source = "Kraken" };
    }

    public async Task<PriceHistory> History(string quoteId, CancellationToken cancellationToken = default, bool latest = false)
    {
        if (KrakenListing(quoteId) is { } market) return await KrakenHistory(market, cancellationToken);
        if (quoteId.StartsWith(SwissPrefix, StringComparison.Ordinal) || IsNominalBond(quoteId))
        {
            var history = await SwissClose(quoteId, cancellationToken, latest);
            if (!IsNominalBond(quoteId)) return history;
            return history with {
                Points = history.Points.Select(p => new ClosingPrice(p.Date, p.Price / 100, p.Open / 100, p.High / 100, p.Low / 100)).ToArray(),
                Intraday = history.Intraday is { } tick ? tick with { Price = tick.Price / 100 } : null };
        }
        var code = Uri.EscapeDataString(quoteId);
        using var metadata = JsonDocument.Parse(await http.GetStringAsync(PublicApi + "symbol/" + code, cancellationToken));
        var root = metadata.RootElement;
        var currency = Get(root, "currency");
        if (!Get(root, "code_id").Equals(quoteId, StringComparison.OrdinalIgnoreCase) || currency.Length == 0)
            throw new InvalidDataException(L.T("The provider did not identify the instrument and quote currency."));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var url = PublicApi + "ts/close/" + code + FormattableString.Invariant($"?period=D&first_date={today.AddYears(-1):yyyy-MM-dd}&last_date={today:yyyy-MM-dd}");
        using var csv = new StringReader(await http.GetStringAsync(url, cancellationToken));
        if (!string.Equals(csv.ReadLine()?.TrimStart('\uFEFF'), "date," + quoteId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("The provider did not identify the instrument and quote currency."));
        var prices = new SortedDictionary<DateOnly, ClosingPrice>();
        while (csv.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',');
            if (parts.Length != 2 || !DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || !decimal.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var price) || price < 0 || date > today)
                throw new InvalidDataException(L.T("No closing prices available."));
            prices[date] = new(date, price);
        }
        if (prices.Count == 0 || (quoteId.EndsWith(".CC", StringComparison.OrdinalIgnoreCase) && prices.Values.Last().Price == 0))
            throw new InvalidDataException(L.T("No closing prices available."));
        return new(Get(root, "code"), Get(root, "exchange"), currency, prices.Values.ToArray()) { QuoteId = quoteId };
    }

    // Older holdings may still have a connected Twelve Data quote feed.
    public async Task<PriceHistory> History(string symbol, string exchange)
    {
        var path = "time_series?interval=1day&outputsize=275&symbol=" + Uri.EscapeDataString(symbol)
            + (exchange.Length > 0 ? "&exchange=" + Uri.EscapeDataString(exchange) : "");
        using var response = await Request(path);
        var meta = response.RootElement.GetProperty("meta");
        var currency = Get(meta,"currency");
        // Currency pairs have a display name such as "US Dollar" in currency_quote.
        // Their canonical symbol supplies the actual quote code (BTC/USD, USD/CHF).
        var pair = Get(meta,"symbol").Split('/');
        if (currency.Length == 0 && pair.Length == 2 && pair[1].All(char.IsAsciiLetterOrDigit))
            currency = pair[1];
        if (currency.Length == 0 || !Get(meta,"symbol").Equals(symbol, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("The provider did not identify the instrument and quote currency."));
        static decimal? Ohlc(JsonElement row, string field) => decimal.TryParse(Get(row, field), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
        var points = response.RootElement.GetProperty("values").EnumerateArray()
            .Select(e => new ClosingPrice(DateOnly.ParseExact(Get(e,"datetime"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                decimal.Parse(Get(e,"close"), NumberStyles.Float, CultureInfo.InvariantCulture), Ohlc(e, "open"), Ohlc(e, "high"), Ohlc(e, "low")))
            .OrderBy(p => p.Date).ToArray();
        if (points.Length == 0 || points.Any(p => p.Price < 0)) throw new InvalidDataException(L.T("No closing prices available."));
        return new(symbol,exchange,currency,points);
    }

    public async Task<decimal> InLedgerCurrency(PriceHistory history, string currency, CancellationToken cancellationToken = default)
    {
        var quote = await ConvertQuote(history, currency, cancellationToken);
        return quote.Price * quote.LedgerRate;
    }

    internal async Task<NativeQuote> ConvertQuote(PriceHistory history, string currency, CancellationToken cancellationToken = default)
    {
        var last = history.Valuation;
        var (major, scale) = history.Currency switch {
            "GBp" or "GBX" => ("GBP", .01m), "ZAc" => ("ZAR", .01m), "ILA" => ("ILS", .01m), _ => (history.Currency, 1m) };
        var price = last.Price * scale;
        if (major.Equals(currency,StringComparison.OrdinalIgnoreCase)) return new(major, price, last.Date, 1, last.Date);
        var rates = history.QuoteId is null ? await History(major + "/" + currency, "") : await History(major + currency + ".FX", cancellationToken);
        var rate = rates.Points.LastOrDefault(p => p.Date <= last.Date && last.Date.DayNumber - p.Date.DayNumber <= 7);
        if (!rates.Currency.Equals(currency,StringComparison.OrdinalIgnoreCase) || rate is null || rate.Price <= 0)
            throw new InvalidDataException(L.T("No matching exchange rate. Your saved valuation was kept."));
        return new(major, price, last.Date, rate.Price, rate.Date);
    }
}
