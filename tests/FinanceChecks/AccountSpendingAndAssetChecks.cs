using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class AccountSpendingAndAssetChecks
{
    public static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var start = new DateOnly(2026, 12, 1);
        var today = start.AddDays(2);
        var revolut = new FundAccount(Guid.NewGuid(), "Revolut", 0, true);
        var profile = new FinanceProfile { Categories = [new Category { Name = "Other" }], MainAccount = new("Main", 0, start), FundAccounts = [revolut],
            FundTransfers = [new(Guid.NewGuid(), null, revolut.Id, 150, start, true, null)] };
        var path = Path.Combine(root, "account-spending.json");
        var store = new FinanceProfileStore(path, profile);
        store.SaveItem(null, RecurringItemKind.Income, start, "Salary", 1000, expectedDay: 1);
        var salary = store.Profile.Items.Single();
        store.ReplaceFromCloud(store.Profile with { IncomeReceipts = [new(salary.Id, start, "Salary", 1000, start)] });
        store.SaveItem(null, RecurringItemKind.FixedCost, start, "Spotify", 25, expectedDay: 2, accountId: revolut.Id);
        var spotify = store.Profile.Items.Single(i => i.Kind == RecurringItemKind.FixedCost);
        store.SetFixedCostPaid(spotify.Id, start, true, today);
        var paymentService = new PaymentPlanService(Path.Combine(root, "subscription-payments.json"));
        var bill = new PaymentPlan { Name = "ChatGPT", AccountId = revolut.Id, AmountChf = 25, FirstDueDate = today, RepeatMonths = 1 };
        paymentService.Save(bill);
        var paid = paymentService.Pay(bill.Id, today, today);
        store.SaveHolding(new(Guid.NewGuid(), revolut.Id, HoldingKind.Crypto, "Bitcoin", "BTC", "", 1, 100, 100, today));
        decimal Left(IEnumerable<Transaction> rows) => MonthlySpendingMoney.Build(store.Profile, rows, paymentService.Book, [], today).Left;
        decimal Main(IEnumerable<Transaction> rows) => MainAccountStatement.Build(store.Profile, rows, paymentService.Book, [], today)!.Balance;
        (decimal Cash, decimal Holdings) Portfolio(IEnumerable<Transaction> rows) => FundBalances.Breakdown(store.Profile, revolut, today, rows, paymentService.Book);
        check(Left([]) == 850 && Main([]) == 850 && Portfolio([]) == (0, 100), "150 transfer, two subscriptions and a Bitcoin purchase reconcile before bill sync");
        var workspace = new FakeWorkspace();
        paymentService.EnsureExpenseRecords(workspace);
        paymentService.EnsureExpenseRecords(workspace);
        check(workspace.Rows.Single().AccountId == revolut.Id && Portfolio(workspace.Rows) == (0, 100) && Left(workspace.Rows) == 850, "posted bill inherits its paying account and cannot charge it twice");
        check(YearReport.MonthEnds(store, paymentService.Book, workspace.Rows, today.Year)[start].Remaining == 850, "year-end period money charges the Revolut top-up once");
        store.SaveItem(spotify.Id, RecurringItemKind.FixedCost, start, "Spotify", 25, expectedDay: 2);
        check(Portfolio([]).Cash == 0 && MonthlyFixedCosts.ForMonth(store.Profile, start.AddMonths(1)).Single().AccountId == null, "changing a subscription leaves the already paid month on Revolut");
        store.SaveFixedCostMonth(start, [new(spotify.Id, null, ChangeAccount: true)]);
        check(Portfolio([]).Cash == 25 && Main([]) == 825 && Left([]) == 825, "correcting one paid subscription moves the charge to Main immediately");
        store.SetFixedCostPaid(spotify.Id, start, false);
        store.SaveFixedCostMonth(start, [new(spotify.Id, null, ChangeAccount: true, AccountId: revolut.Id)]);
        store.SaveFixedCostMonth(start, [new(spotify.Id, null)]);
        store.SetFixedCostPaid(spotify.Id, start, true, today);
        check(Portfolio([]).Cash == 0 && Main([]) == 850 && MonthlyFixedCosts.ForMonth(store.Profile, start.AddMonths(1)).Single().AccountId == null,
            "a one-month payment account survives an amount reset, posting and a different default next month");
        var corrected = new Transaction { Id = paid.Id, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved, Date = today, AmountChf = 25 };
        check(Portfolio([corrected]).Cash == 25 && Left([corrected]) == 825 && Main([corrected]) == 825, "moving a paid bill back to Main credits its old funding account");
        Transaction Steam(Guid? account, int day, ReviewStatus status = ReviewStatus.Approved) => new() {
            Merchant = "  STEAM ", AccountId = account, Date = start.AddDays(day), ReviewStatus = status, AmountChf = 50 };
        var history = new[] { Steam(revolut.Id, 0), Steam(revolut.Id, 1), Steam(null, 2, ReviewStatus.Pending) };
        var suggestions = new PayingAccountSuggestions(store.Profile, history);
        check(suggestions.For("steam") == revolut.Id && suggestions.For("Spotify") == revolut.Id && suggestions.For("Unknown") == null,
            "approved purchases and paid subscriptions teach personal payment account suggestions");
        check(new PayingAccountSuggestions(store.Profile, [.. history, Steam(null, 2)]).For("Steam") == null &&
            new PayingAccountSuggestions(profile with { FundAccounts = [] }, history).For("Steam") == null, "a correction back to Main or a missing account suppresses the previous suggestion");
        store.SaveTransfer(new(Guid.NewGuid(), null, revolut.Id, 50, today, false, null));
        var steamRows = workspace.Rows.Append(Steam(revolut.Id, 2)).ToArray();
        check(Left(steamRows) == 800 && Main(steamRows) == 800 && Portfolio(steamRows) == (0, 100), "an instant top-up and Steam purchase draw cash once and preserve Bitcoin units");

        var cash = new PhysicalAsset(Guid.NewGuid(), "Home cash", PhysicalAssetKind.Cash, 80, today);
        var bar = new PhysicalAsset(Guid.NewGuid(), "Home gold", PhysicalAssetKind.Gold, 750, today, 10, 75);
        var card = new PhysicalAsset(Guid.NewGuid(), "Rare card", PhysicalAssetKind.Collectible, 90, today);
        foreach (var asset in new[] {cash, bar, card}) store.SavePhysicalAsset(asset, null);
        var revised = card with { Value = 110 };
        store.SavePhysicalAsset(revised, card);
        throws(() => store.DeletePhysicalAsset(card), "a stale asset edit cannot remove a newer valuation");
        throws(() => store.SavePhysicalAsset(bar with { Value = 0 }, bar), "a spot valuation matches the recorded fine weight");
        var reloaded = new FinanceProfileStore(path, profile).Profile;
        check(reloaded.PhysicalAssets.Sum(a => a.Value) == 940 && reloaded.FundAccounts.Count == 1 && Left(steamRows) == 800, "physical assets persist separately and never increase available spending money");
        var cipher = new TreeVault(new byte[32], "physical-fixture");
        var wire = cipher.Create(new JsonObject { ["v1"] = new JsonObject { ["financeProfile"] = JsonSerializer.SerializeToNode(reloaded) } });
        var restored = cipher.ReadFull(wire)["v1"]!["financeProfile"]!.Deserialize<FinanceProfile>()!;
        check(restored.PhysicalAssets.SequenceEqual(reloaded.PhysicalAssets) && !wire.ToString().Contains("Rare card") &&
            restored.FixedCostStatuses.Single().AccountId == revolut.Id, "encrypted account sync round-trips physical valuations and subscription payment accounts");
        store.DeletePhysicalAsset(revised);
        check(store.Profile.PhysicalAssets.Sum(a => a.Value) == 830 && JsonSerializer.Deserialize<FinanceProfile>("{}")!.PhysicalAssets.Count == 0, "removal updates asset totals and older profiles load with an empty asset list");
    }
}
