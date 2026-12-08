using System.Net;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class PeriodPlanningChecks
{
    public static async Task Run(string root, Action<bool,string> check)
    {
        var monday = new DateOnly(2026,11,30);
        var days = new RepeatPattern(ExpenseFrequency.Weekly,2,0b00010111); // Mon, Tue, Wed, Fri
        var anchor = monday.AddDays(2);
        var actual = days.Dates(anchor,anchor,monday.AddDays(18)).ToArray();
        check(actual.SequenceEqual(new[]{2,4,14,15,16,18}.Select(n => monday.AddDays(n))),"four lunch days, alternate weeks, partial first week across month boundary");
        var plan = new PaymentPlan { FirstDueDate = anchor, Pattern = days, Name = "Lunch delivery", AmountChf = 5 };
        var file = Path.Combine(root,"custom-payments.json");
        var payments = new PaymentPlanService(file);
        payments.Save(plan);
        var paid = payments.Pay(plan.Id,anchor,anchor);
        check(payments.Book.Plans.Single().NextDueDate == monday.AddDays(4) &&
            PersonalFinanceMath.BillBudget(payments.Book,anchor,monday.AddDays(18),[]) == 30,"custom payment advances once and calendar counts paid and due once");
        new PaymentPlanService(file).UndoPayment(paid.Id);
        check(new PaymentPlanService(file).Book.Plans.Single().NextDueDate == anchor,"custom payment undo survives restart");
        check(new RepeatPattern(ExpenseFrequency.Yearly).At(new(2024,2,29),4)==new DateOnly(2028,2,29) &&
            new RepeatPattern(ExpenseFrequency.Monthly,2).At(new(2026,12,31),2)==new DateOnly(2027,4,30),"yearly leap day and multi-month anchors");
        var transfer = new FundTransfer(Guid.NewGuid(),null,Guid.NewGuid(),5,anchor,true,monday.AddDays(16)){ Pattern=days };
        check(transfer.CountThrough(monday.AddDays(100))==5 && transfer.InMonth(anchor)==25,"custom transfers obey weekdays and inclusive end");
        var start = new DateOnly(2026,12,1); var today = start.AddDays(3);
        var food = new FundAccount(Guid.NewGuid(),"Food",0,false){ Spending=true };
        var savings = new FundAccount(Guid.NewGuid(),"Savings",200,false);
        var broker = new FundAccount(Guid.NewGuid(),"Broker",1000,true);
        var groceries = new Category { Name="Groceries" }; var snacks = new Category { Name="Snacks" };
        var path = Path.Combine(root,"budgets-holdings.json");
        var store = new FinanceProfileStore(path,new() { Categories=[groceries,snacks],MainAccount=new("Bank",2000,start),
            FundAccounts=[food,savings,broker],IncomeReceipts=[new(Guid.NewGuid(),start,"Salary",100,start)],
            FundTransfers=[new(Guid.NewGuid(),null,food.Id,50,start,false,null)] });
        var purchase = new Transaction { AccountId=food.Id,Date=today,AmountChf=9.98m,ReviewStatus=ReviewStatus.Approved,Category=groceries,
            Items=[new(){ProductName="Lunch",AmountChf=6,CategoryId=groceries.Id,CategoryName=groceries.Name},
                   new(){ProductName="Snack",AmountChf=4,CategoryId=snacks.Id,CategoryName=snacks.Name}],RoundingChf=-.02m };
        Transaction[] expenses = [purchase];
        var upcoming = new RecurringExpense { Id=Guid.NewGuid(),OriginalDate=today,First=today.AddDays(1),Frequency=ExpenseFrequency.Monthly,
            Merchant="Food shop",AccountId=food.Id,AmountChf=2,CategoryId=snacks.Id };
        PeriodBudgets Ledger(MonthlySpendingMoney money) => new(SpendingPeriod.For(store.Profile,today),money,store.Profile,expenses,[upcoming],today);
        var money = MonthlySpendingMoney.Build(store.Profile,expenses,new(),[],today,[upcoming]);
        check(money.Left==88.02m && money.Transfers==0 && FundBalances.Balance(store.Profile,food,today,expenses)==40.02m &&
            MainAccountStatement.Build(store.Profile,expenses,new(),[],today)!.Balance==2050,"food-account transfer and receipt affect Home once and debit only the selected bank account");
        check(upcoming.Draft(today,[snacks]).AccountId==food.Id,"logging a scheduled purchase retains its paying account");
        var ledger=Ledger(money);
        var snackBudget=new PeriodBudget(Guid.NewGuid(),food.Id,start,"Snacks",50,[snacks.Id]);
        var groceriesBudget=new PeriodBudget(Guid.NewGuid(),food.Id,start,"Groceries",30,[groceries.Id]);
        var mainBudget=new PeriodBudget(Guid.NewGuid(),null,start,"Other food",20,[snacks.Id]);
        foreach (var b in new[]{snackBudget,groceriesBudget,mainBudget}) store.SaveBudget(b,ledger);
        var rows=ledger.Usage(store.Profile.Budgets);
        check(rows.Single(b=>b.Budget==snackBudget).Remaining==44.01m && rows.Single(b=>b.Budget==mainBudget).Spent==0 &&
            rows.Sum(b=>b.Spent)==9.98m && rows.Sum(b=>b.Upcoming)==2,"receipt rounding, account, categories and scheduled purchase reconcile to the cent");
        bool Rejected(PeriodBudget b)
        {
            try { store.SaveBudget(b,ledger); return false; } catch(ArgumentException) { return true; }
        }
        check(Rejected(mainBudget with {Limit=20.01m}),"combined budgets across everyday accounts cannot exceed confirmed period funds by one cent");
        check(Rejected(mainBudget with {AccountId=savings.Id}) && Rejected(mainBudget with {AccountId=broker.Id}),"savings and investment accounts cannot fund budgets");
        check(Rejected(groceriesBudget with {Categories=[snacks.Id]}),"two budgets on one account cannot claim the same item");
        var cut=Ledger(money with {Received=60}).Usage(store.Profile.Budgets);
        check(cut.Sum(x=>x.Funded)==60 && cut.Sum(x=>x.Remaining)==48.02m,"revised salary caps effective allocations and rounding preserves the total");
        check(new PeriodBudgets(SpendingPeriod.For(store.Profile,today.AddMonths(1)),money,store.Profile,expenses,[],today.AddMonths(1))
            .Usage(store.Profile.Budgets).Count==0,"next period starts without budgets until explicitly allocated");
        var holding = new InvestmentHolding(Guid.NewGuid(),broker.Id,HoldingKind.ETF,"Fund","ETF","X",2,400,250,today);
        store.SaveHolding(holding);
        store.SaveHolding(new(Guid.NewGuid(),broker.Id,HoldingKind.Crypto,"BTC","","",.05m,200,5000,today));
        var reloaded=new FinanceProfileStore(path,new());
        check(reloaded.Profile.Holdings.Count==2 && reloaded.Profile.HoldingMarks.Count==2 && reloaded.Profile.Budgets.Count==3 &&
            FundBalances.Value(reloaded.Profile,broker,today,expenses)==1150,"mixed holdings plus residual cash survive restart without double-counting purchase cost");
        store.SaveHolding(holding with { UnitValue=260 });
        check(store.Profile.HoldingMarks.Count==2 && FundBalances.Value(store.Profile,broker,today,expenses)==1170,"manual valuation replaces same-day mark and changes total capital by the gain only");
        var rootNode = new System.Text.Json.Nodes.JsonObject { ["v1"] = new System.Text.Json.Nodes.JsonObject {
            ["financeProfile"] = JsonSerializer.SerializeToNode(store.Profile),["paymentBook"] = JsonSerializer.SerializeToNode(payments.Book) } };
        var vault = new TreeVault(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),"fixture");
        var wire = vault.Create(rootNode);
        check(System.Text.Json.Nodes.JsonNode.DeepEquals(rootNode,vault.ReadFull(wire)) &&
            wire["financeProfile"]!["Budgets"]!["0"]!["Name"]!.GetValue<string>() != snackBudget.Name &&
            wire["financeProfile"]!["Holdings"]!["0"]!["Symbol"]!.GetValue<string>() != holding.Symbol,
            "period budgets, investment details and custom payment schedules round-trip through encrypted sync");
        var saxo = new FundAccount(Guid.NewGuid(), "Saxo", 10.29m, true);
        var etf = new InvestmentHolding(Guid.NewGuid(), saxo.Id, HoldingKind.ETF, "ETF", "VWCE", "XETR", 2, 0, 312.255m, today) { QuoteId = "VWCE.XETR" };
        try { store.SaveFund(saxo, null, [etf, etf with { Id = Guid.NewGuid(), Cost = 1 }]); check(false, "invalid opening purchase accepted"); }
        catch (ArgumentException) { check(!store.Profile.FundAccounts.Any(f => f.Id == saxo.Id) && !store.Profile.Holdings.Any(h => h.AccountId == saxo.Id), "invalid second opening holding leaves the entire account draft unsaved"); }
        store.SaveFund(saxo, null, [etf]);
        check(FundBalances.Breakdown(store.Profile, saxo, today, []) == (10.29m, 624.51m)
            && FundBalances.Value(store.Profile, saxo, today, []) == 634.80m, "existing Saxo positions plus broker cash match the statement");
        store.SaveHolding(etf with { UnitValue = 320 });
        check(FundBalances.Breakdown(store.Profile, saxo, today, []) == (10.29m, 640m), "a price update changes investments only");
        store.SaveTransfer(new(Guid.NewGuid(), null, saxo.Id, 20, today, false, null));
        store.SaveHolding(new(Guid.NewGuid(), saxo.Id, HoldingKind.Stock, "Stock", "", "", 1, 25, 25, today));
        var savedProfile = new FinanceProfileStore(path, new()).Profile;
        check(FundBalances.Breakdown(savedProfile, saxo, today, []) == (5.29m, 665m) &&
            savedProfile.Holdings.Single(h => h.Id == etf.Id).QuoteId == "VWCE.XETR", "funding and a new purchase affect cash once and retain the listing on reload");
        var publicApi = new MarketPrices(new HttpClient(new PublicQuotes()));
        var goldMatches = await publicApi.Search("Gold", "CHF");
        var crowded = Enumerable.Repeat(goldMatches.First(m => m.Kind == HoldingKind.Stock), 30).Concat(goldMatches)
            .Append(new MarketSymbol("Gold mutual fund", "FUND", "X", "Mutual Fund")).ToArray();
        var goldEtfs = MarketPrices.Suggestions(crowded, MarketCategory.ETFs);
        check(MarketPrices.Suggestions(crowded, MarketCategory.PhysicalAssets).Single().QuoteId == "XAUUSD.FX" &&
            goldEtfs.Any(m => m.QuoteId == "GOLD.MOEX") && goldEtfs.All(m => m.Kind == HoldingKind.ETF) &&
            MarketPrices.Suggestions(crowded, MarketCategory.Stocks).Length == 24 &&
            MarketPrices.Suggestions(crowded, MarketCategory.Crypto).Length == 0 &&
            MarketPrices.Suggestions(crowded, MarketCategory.Funds).Single().Type == "Mutual Fund",
            "asset categories filter the complete search before the result limit and distinguish funds from ETFs");
        check(goldMatches[0] is { QuoteId: "XAUUSD.FX", Kind: HoldingKind.PreciousMetal, DisplayName: "Physical gold" }
            && goldMatches.Count(m => m.QuoteId == "XAUUSD.FX") == 1 && goldMatches.Any(m => m.Symbol == "GOLD" && m.Kind == HoldingKind.Stock),
            "a gold search shows bullion first, including when an equity has the exact ticker GOLD");
        check((await publicApi.Search("Gold ETF"))[0].Kind == HoldingKind.ETF &&
            (await publicApi.Search("Oro fisico"))[0].QuoteId == "XAUUSD.FX" &&
            (await publicApi.Search("XAU"))[0].QuoteId == "XAUUSD.FX", "specific fund searches keep precedence and bullion is available by name or metal code");
        var bonk = (await publicApi.Search("Bonk", "CHF")).Single(s => s.QuoteId == "BONK-USD.CC");
        var trueFi = (await publicApi.Search("TRU", "CHF")).First();
        check(trueFi.QuoteId == "TRU7725-USD.CC" && trueFi.ListingDetails.StartsWith("TRU/USD") &&
            (await publicApi.Search("TrueFi")).First().QuoteId == trueFi.QuoteId &&
            MarketPrices.DisplaySymbol("TRU-USD.CC", "TRU-USD") == "TRU-USD", "TrueFi is searchable by name or ticker and keeps a separate identity from Truebit");
        foreach (var listing in new[] { bonk, trueFi })
        {
            var crypto = await publicApi.History(listing.QuoteId!, latest: true);
            var expected = listing == bonk ? .000002057m : .000010m;
            check(crypto.Source == "Kraken" && crypto.Points.Length == 1 && crypto.Valuation.HasCandle &&
                crypto.Valuation.Date == DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) && crypto.Valuation.Price == expected,
                listing.Name + " uses the exact pair's completed daily candle at full precision");
            var unitPrice = await publicApi.InLedgerCurrency(crypto, "CHF");
            var opening = new InvestmentHolding(Guid.NewGuid(), broker.Id, HoldingKind.Crypto, listing.Name, listing.Symbol,
                listing.Exchange, 13485.1794m, 0, unitPrice, crypto.Valuation.Date) { QuoteId = listing.QuoteId };
            store.SaveHolding(opening);
            var saved = new FinanceProfileStore(path, new()).Profile.Holdings.Single(h => h.Id == opening.Id);
            check(saved == opening && saved.UnitValue == expected * .8524m &&
                decimal.Round(saved.Units * saved.UnitValue, 2) == (listing == bonk ? .02m : .11m) &&
                (await publicApi.SavedListing(saved, null, true)).Valuation == crypto.Valuation,
                listing.Name + " fractional opening holding saves, reloads and refreshes without rounding the unit price");
        }
        try { await new MarketPrices(new HttpClient(new PublicQuotes(wrongChart: true))).History(trueFi.QuoteId!); check(false, "accepted the wrong crypto pair"); }
        catch (InvalidDataException) { check(true, "a candle for another crypto cannot overwrite TrueFi's valuation"); }
        var found = await publicApi.Search("Vanguard FTSE All-World", "CHF");
        var swiss = found.Single(s => s.Exchange == "SIX");
        check(found.Length == 2 && found[0] == swiss && swiss.Currency == "CHF" && swiss.QuoteId == "SIX:VWRA:CHF" &&
            found.Single(s => s.Exchange == "XETR").QuoteId == "VWCE.XETR", "keyless search distinguishes SIX CHF prices from Xetra history and merges identical listings");
        var acc = (await publicApi.Search("Vanguard FTSE All-World UCITS Acc ETF", "CHF")).First();
        var byIsin = (await publicApi.Search("IE00BK5BQT80", "CHF")).Single(s => s.Exchange == "SIX");
        var close = await publicApi.History(acc.QuoteId!);
        check(acc.Symbol == "VWRA" && byIsin.QuoteId == acc.QuoteId && close.Isin == "IE00BK5BQT80" &&
            4 * await publicApi.InLedgerCurrency(close, "CHF") + 10.29m == 636.05m, "Saxo name and ISIN resolve the CHF listing and value four opening units plus cash");
        check(close.Points.Length == 2 && close.Points.All(p => p.HasCandle) && close.Points[^1].Open == 155,
            "SIX history uses dated OHLC bars and the official latest close");
        var market = await publicApi.History("SIX:VWRA:CHF", latest: true);
        check(market.Valuation.Price == 157.18m && market.Intraday?.Time == new TimeOnly(10, 3, 46) && market.Intraday.DelayMinutes == 15 &&
            market.Points[^1].Price == 156.44m && await publicApi.InLedgerCurrency(market, "CHF") == 157.18m,
            "manual refresh uses the newer delayed trade and keeps completed daily candles intact");
        var fallback = await new MarketPrices(new HttpClient(new PublicQuotes(wrongChart: true))).History("SIX:VWRA:CHF");
        check(fallback.Points.Length == 1 && !fallback.Points[0].HasCandle && fallback.Points[0].Price == 156.44m,
            "history for the wrong listing cannot become candles or overwrite the verified close");
        var existingHolding = store.Profile.Holdings.Single(h => h.Id == etf.Id);
        check(store.ApplyMarketValues([(existingHolding, 1, existingHolding.AsOf.AddDays(-1)), (etf, 1, today)]) == 0 &&
            store.ApplyMarketValues([(existingHolding, 330, today)]) == 1 && FundBalances.Breakdown(store.Profile, saxo, today, []).Cash == 5.29m,
            "refresh skips older or concurrently changed positions and revalues without spending cash");
        try { await publicApi.History("SIX:VWRA:USD"); check(false, "wrong trading currency accepted"); }
        catch (InvalidDataException) { check(true, "SIX quotes must match the trading currency"); }
        var publicHistory = await publicApi.History("VWCE.XETR");
        check(publicHistory.Points.Length == 2 && publicHistory.Points[0].Price == 100 &&
            await publicApi.InLedgerCurrency(publicHistory, "CHF") == 100.8m, "verified daily prices convert to CHF at the rate on the last close");
        var swissBond = (await publicApi.Search("CH0008680370", "CHF")).Single(s => s.Type == "Bond");
        var nominal = await publicApi.History(swissBond.QuoteId!);
        check(nominal.Valuation.Price == 1.0486m && 1000 * await publicApi.InLedgerCurrency(nominal, "CHF") == 1048.60m,
            "1000 CHF face value at a 104.86 percent market quote gives CHF 1048.60");
        var stocks = await publicApi.Search("NESN", "CHF");
        check(stocks.Any(s => s.Kind == HoldingKind.Stock && s.QuoteId == "SIX:NESN:CHF") && stocks.All(s => s.QuoteId != null),
            "Swiss shares are linked and directory-only results cannot lead to a price input");
        var legacy = etf with { QuoteId = null };
        var relinked = await publicApi.SavedListing(legacy, null, latest: true);
        check(relinked.QuoteId == "VWCE.XETR", "a previously saved stock-exchange listing gets a quote without a personal key");
        try { await publicApi.SavedListing(legacy with { Exchange = "WRONG" }, null, true); check(false, "wrong market used for a legacy holding"); }
        catch (InvalidDataException) { check(true, "a legacy holding cannot silently switch exchange"); }
        var limited = new MarketPrices(new HttpClient(new PublicQuotes(directoryUnavailable: true)));
        check((await limited.Search("VWRA")).Any(s => s.Symbol == "VWRA"), "a second directory can return a listing when one provider is down");
        try { await publicApi.History("WRONG.XETR"); check(false, "bad identity accepted"); }
        catch (InvalidDataException) { check(true, "reject a price series for a different listing"); }
        var handler = new Quotes();
        var api = new MarketPrices(new HttpClient(handler),"personal-key");
        var history=await api.History("FUND", "X");
        check(history.Points[0].Date==start && await api.InLedgerCurrency(history,"CHF")==20m && handler.Count==2,
            "previously connected feed retains chronological daily prices and dated USD-to-CHF conversion");
        await api.InLedgerCurrency(history,"USD");
        check(await api.InLedgerCurrency(history with {Currency="GBp"},"GBP")==.25m,"minor-unit equity quotes convert pence into pounds");
        check(handler.Count==2,"displaying a same-currency saved price requires no additional request");
        await CheckCapitalRefresh(root, check);
    }

    private static async Task CheckCapitalRefresh(string root, Action<bool,string> check)
    {
        var day = new DateOnly(2025, 1, 6);
        var first = new FundAccount(Guid.NewGuid(), "First broker", 10, true);
        var second = new FundAccount(Guid.NewGuid(), "Second broker", 20, true);
        var holding = new InvestmentHolding(Guid.NewGuid(), first.Id, HoldingKind.PreciousMetal, "Gold", "XAUUSD", "FX", 2, 0, 100, day) { QuoteId = "XAUUSD.FX" };
        var secondHolding = holding with { Id = Guid.NewGuid(), AccountId = second.Id, Units = 1 };
        var unavailable = holding with { Id = Guid.NewGuid(), QuoteId = "WRONG.XETR", UnitValue = 42 };
        var bar = new PhysicalAsset(Guid.NewGuid(), "Gold bar", PhysicalAssetKind.Gold, 10, day, 10, 1);
        var estimate = bar with { Id = Guid.NewGuid(), Name = "Gold jewellery", Value = 200, SpotPerGram = null };
        var cash = new PhysicalAsset(Guid.NewGuid(), "Cash", PhysicalAssetKind.Cash, 25, day);
        var store = new FinanceProfileStore(Path.Combine(root, "capital-quotes.json"), new() {
            Categories = [new Category { Name = "Groceries" }],
            FundAccounts = [first, second], Holdings = [holding, secondHolding, unavailable], PhysicalAssets = [bar, estimate, cash]
        });
        var quotes = new PublicQuotes();
        using var client = new HttpClient(quotes);
        int writes = 0;
        store.Changed += (_, _) => writes++;
        var account = await CapitalPriceRefresh.Run(client, store, first.Id, "CHF", null, () => true, (_, _) => { });
        check(account == (1, 2, 0) && store.Profile.Holdings.Contains(secondHolding) && store.Profile.PhysicalAssets.Contains(bar),
            "account refresh isolates the selected broker and retains a holding when its quote fails");
        writes = 0;
        quotes.GoldQuotes = 0;
        var total = await CapitalPriceRefresh.Run(client, store, null, "CHF", null, () => true, (_, _) => { });
        check(total == (3, 4, 0) && writes == 1 && quotes.GoldQuotes == 1 && store.Profile.Holdings.Contains(unavailable) &&
            store.Profile.Holdings.Single(h => h.Id == secondHolding.Id).UnitValue == 3110.4m &&
            store.Profile.PhysicalAssets.Single(a => a.Id == bar.Id).Value == 1000.02m &&
            store.Profile.PhysicalAssets.Contains(estimate) && store.Profile.PhysicalAssets.Contains(cash),
            "total refresh shares one quote across two brokers and one physical asset, keeps manual and unavailable values, and writes once");
        await CapitalPriceRefresh.Run(client, store, null, "CHF", null, () => true, (_, _) => { });
        check(writes == 1, "rechecking the same prices does not write the vault again");
    }

    private sealed class PublicQuotes(bool directoryUnavailable = false, bool wrongChart = false) : HttpMessageHandler
    {
        public int GoldQuotes { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization != null || request.RequestUri!.Query.Contains("apikey"))
                throw new Exception("Unexpected credentials in public request");
            var path = Uri.UnescapeDataString(request.RequestUri.AbsolutePath);
            if (path.StartsWith("/api/search/") && directoryUnavailable)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            string payload;
            if (path == "/0/public/OHLC")
            {
                var pair = request.RequestUri.Query.Contains("pair=BONKUSD&") ? "BONKUSD" : "TRUUSD";
                if (request.RequestUri.Host != "api.kraken.com" || !request.RequestUri.Query.Contains("interval=1440&") ||
                    !request.RequestUri.Query.Contains("pair=" + pair + "&")) throw new Exception("Unexpected Kraken market");
                var close = pair == "BONKUSD" ? "0.000002057" : "0.000010";
                var utcDay = new DateTimeOffset(DateTime.UtcNow.Date);
                object[][] rows = [
                    [utcDay.AddDays(-1).ToUnixTimeSeconds(), close, close, close, close],
                    [utcDay.ToUnixTimeSeconds(), "1", "1", "1", "1"]
                ];
                payload = JsonSerializer.Serialize(new { error = Array.Empty<string>(), result = new Dictionary<string,object[][]> {
                    [wrongChart ? "OTHERUSD" : pair] = rows } });
            }
            else if (path == "/api/symbol/XAUUSD.FX")
            {
                GoldQuotes++;
                payload = JsonSerializer.Serialize(new { code_id = "XAUUSD.FX", code = "XAUUSD", exchange = "FX", currency = "USD" });
            }
            else if (path == "/api/ts/close/XAUUSD.FX")
                payload = FormattableString.Invariant($"date,XAUUSD.FX\n{DateTime.UtcNow:yyyy-MM-dd},3456\n");
            else if (path is "/api/search/Gold" or "/api/search/Gold ETF")
                payload = JsonSerializer.Serialize(new[] { new[] { "name","symbol","ticker","exchange","currency","type" },
                    new[] { "Gold.com, Inc.", "GOLD.US", "GOLD","NASDAQ","USD","Common Stock" },
                    new[] { "Gold ETF Gold Fund", "GOLD.MOEX","GOLD","MOEX","RUB","ETF" },
                    new[] { "Gold Spot US Dollar", "XAUUSD.FX","XAUUSD","FX","USD","Currency" } });
            else if (path.StartsWith("/api/search/"))
                payload = JsonSerializer.Serialize(new[] { new[] { "name","symbol","ticker","exchange","currency","type" },
                    new[] { "Vanguard FTSE All-World","VWCE.XETR","VWCE","XETR","EUR","ETF" } });
            else if (path == "/fqs/closing.json" && (request.RequestUri.Query.Contains("CH0008680370") || request.RequestUri.Query.Contains("NESN")))
            {
                object[] sample = request.RequestUri.Query.Contains("NESN")
                    ? ["NESTLE N","CH0038863350","NESN","CHF",87.27m,20250107,"BC",""]
                    : ["4 EIDG","CH0008680370","E98A","CHF",104.86m,20250107,"DB",""];
                payload = JsonSerializer.Serialize(new { colNames = new[] { "ShortName","ISIN","ValorSymbol","TradingBaseCurrency","ClosingPrice","MarketDate","ProductLine","ValorId" }, rowData = new[] { sample } });
            }
            else if (path == "/fqs/closing.json")
                payload = JsonSerializer.Serialize(new { colNames = new[] { "ShortName","ISIN","ValorSymbol","TradingBaseCurrency","ClosingPrice","MarketDate","ProductLine","ValorId" },
                    rowData = new[] { new object[] { "VGFTSEAWUCITSETFUSDAcc","IE00BK5BQT80","VWRA","CHF",156.44m,20250107,"ET","IE00BK5BQT80CHF4" } } });
            else if (path == "/fqs/charts.json" && request.RequestUri.Query.Contains("netting=5"))
                payload = JsonSerializer.Serialize(new { delayMinutes = 15, valors = new[] { new { ValorId = "IE00BK5BQT80CHF4", ValorSymbol = "VWRA",
                    data = new { Date = new[] { DateTime.UtcNow.ToString("yyyyMMdd") }, Time = new[] { 100346.705m }, Close = new[] { 157.18m } } } } });
            else if (path == "/fqs/charts.json")
                payload = JsonSerializer.Serialize(new { valors = new[] { new { ValorId = wrongChart ? "another listing" : "IE00BK5BQT80CHF4", ValorSymbol = "VWRA",
                    data = new { Date = new[] { 20250106, 20250107 }, Close = new[] { 154, 156 }, Open = new[] { 152, 155 },
                        High = new[] { 155, 157 }, Low = new[] { 151, 154 } } } } });
            else if (path == "/symbol_search")
                payload = JsonSerializer.Serialize(new { data = new[] {
                    new { instrument_name="Directory only security", symbol="NONE", exchange="XYZ",currency="CHF",instrument_type="ETF" },
                    new { instrument_name="Vanguard FTSE All-World", symbol="VWCE", exchange="XETR",currency="EUR",instrument_type="ETF" },
                    new { instrument_name="Vanguard FTSE All-World UCITS ETF (USD) Accumulating", symbol="VWRA", exchange="SIX",currency="CHF",instrument_type="ETF" } } });
            else
            {
                var id = path.Split('/')[^1];
                var fx = id is "EURCHF.FX" or "USDCHF.FX";
                if (path.StartsWith("/api/symbol/"))
                    payload = JsonSerializer.Serialize(new { code_id=id, code=fx?id[..6]:"VWCE", exchange=fx?"FX":"XETR", currency=fx?"CHF":"EUR" });
                else if (path.StartsWith("/api/ts/close/"))
                    payload = id == "USDCHF.FX" ? FormattableString.Invariant($"date,USDCHF.FX\n{DateTime.UtcNow.AddDays(-1):yyyy-MM-dd},0.8524\n{DateTime.UtcNow:yyyy-MM-dd},0.9\n")
                        : fx ? "date,EURCHF.FX\n2025-01-06,0.9\n2025-01-07,0.96\n2025-01-08,1.05\n"
                        : "date,VWCE.XETR\n2025-01-07,105\n2025-01-06,100\n";
                else throw new Exception("Unexpected URL " + path);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }

    private sealed class Quotes : HttpMessageHandler
    {
        public int Count {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Count++;
            if(request.Headers.Authorization?.Parameter!="personal-key" || request.RequestUri!.Query.Contains("personal-key"))
                throw new Exception("Market credential was not sent in its header");
            object result;
            if(request.RequestUri.AbsolutePath=="/symbol_search")
                result=new{data=new[]{new{instrument_name="Fund",symbol="FUND",exchange="X",instrument_type="ETF"}}};
            else
            {
                var fx=Uri.UnescapeDataString(request.RequestUri.Query).Contains("USD/CHF");
                result=new{meta=new{symbol=fx?"USD/CHF":"FUND",currency=fx?"":"USD",currency_quote=fx?"Swiss Franc":""},values=new[]{
                    new{datetime="2026-12-02",close=fx?"0.80":"25"},new{datetime="2026-12-01",close=fx?"0.90":"24"}}};
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(result),Encoding.UTF8,"application/json")});
        }
    }
}
