using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal static class CapitalPriceRefresh
{
    public static bool IsLinked(InvestmentHolding holding) => holding.QuoteId != null || holding.Symbol.Length > 0;

    public static bool MarketError(Exception ex) => ex is HttpRequestException or IOException or InvalidDataException or
        OperationCanceledException or JsonException or FormatException or InvalidOperationException or KeyNotFoundException or OverflowException;

    public static async Task<(int Updated, int Linked, int Manual)> Run(HttpClient client, FinanceProfileStore store,
        Guid? account, string currency, string? legacyKey, Func<bool> isCurrent, Action<InvestmentHolding, PriceHistory> saveHistory)
    {
        var positions = store.Profile.Holdings.Where(h => account == null || h.AccountId == account).ToArray();
        var linked = positions.Where(IsLinked).ToArray();
        var metals = store.Profile.PhysicalAssets.Where(a => account == null && a.SpotPerGram > 0 && a.FineGrams > 0).ToArray();
        var prices = new MarketPrices(client, legacyKey ?? "");
        var holdings = new List<(InvestmentHolding Before, decimal Price, DateOnly Date)>();
        var native = new Dictionary<Guid, NativeQuote>();
        var assets = new List<(PhysicalAsset Before, PhysicalAsset After)>();
        var histories = new List<(InvestmentHolding Holding, PriceHistory History)>();

        // A quoted listing can appear in several accounts and as metal held at home.
        // For legacy listings without a quote ID, the symbol and venue identify the request.
        var holdingGroups = linked.ToLookup(h => (h.QuoteId, Symbol: h.QuoteId == null ? h.Symbol : "", Exchange: h.QuoteId == null ? h.Exchange : ""));
        var metalGroups = metals.ToLookup(a => (PhysicalAsset.SpotId(a.Kind), Symbol: "", Exchange: ""));
        foreach (var listing in holdingGroups.Select(g => g.Key).Union(metalGroups.Select(g => g.Key)))
        {
            if (!isCurrent()) return default;
            try
            {
                var history = listing.Item1 is { } id
                    ? await prices.History(id, latest: true)
                    : await prices.SavedListing(holdingGroups[listing].First(), legacyKey, true);
                var quote = await prices.ConvertQuote(history, currency);
                var price = quote.Price * quote.LedgerRate;
                foreach (var holding in holdingGroups[listing])
                {
                    native[holding.Id] = quote;
                    holdings.Add((holding, price, history.Valuation.Date));
                    histories.Add((holding, history));
                }
                foreach (var asset in metalGroups[listing])
                {
                    var perGram = price / PhysicalAsset.GramsPerTroyOunce;
                    if (perGram <= 0) continue;
                    assets.Add((asset, asset with { SpotPerGram = perGram, ValuedOn = history.Valuation.Date,
                        Value = PhysicalAsset.MetalValue(asset.FineGrams!.Value, perGram) }));
                }
            }
            catch (Exception ex) when (MarketError(ex)) { /* Keep saved values for this listing and try the next. */ }
        }

        if (!isCurrent()) return default;
        var listings = histories.Where(h => h.History.QuoteId != null).ToDictionary(h => h.Holding.Id, h => h.History.QuoteId!);
        foreach (var (holding, history) in histories)
            if (store.Profile.Holdings.Contains(holding) && history.Valuation.Date >= holding.AsOf) saveHistory(holding, history);
        int updated = store.ApplyMarketValues(holdings, listings, assets, native);
        return (updated, linked.Length + metals.Length, positions.Length - linked.Length);
    }
}
