using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;
using Goblin_Vault.Repositories;
internal static class AccountSyncChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var uid = "sync-check-" + Guid.NewGuid().ToString("N");
        AccountData.Select(uid);
        var folder = AccountData.DirectoryPath;
        var handler = new RemoteHandler(uid);
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient(handler));
        auth.ConfigureApiKey("test-client-id");
        await auth.SignInEmailAsync("test@example.com", "password", false);
        var sync = new AccountSync(new HttpClient(handler), auth);
        try
        {
            check(!await sync.RefreshAsync() && sync.Access == VaultAccess.Setup && handler.ConditionalWrites == 0,
                "a first device waits for explicit recovery setup before creating a vault");
            handler.RulesEnabled = false;
            check(!await sync.EnrollAsync(handler.Recovery) && handler.ConditionalWrites == 0,
                "migration waits until the server can prevent legacy plaintext writes");
            handler.RulesEnabled = true;
            handler.Cloud["olderCollection"] = "legacy-private-note";
            check(await sync.EnrollAsync(handler.Recovery) && handler.Cloud["financeProfile"] is JsonObject &&
                handler.Cloud["olderCollection"]!.ToString() == "legacy-private-note" && handler.Wire!.Count == 1 &&
                !handler.Wire.ToJsonString().Contains("legacy-private-note") && !handler.Wire.ToJsonString().Contains("financeProfile"),
                "enrollment atomically encrypts the entire account while preserving legacy collections");
            var baselineFile = Path.Combine(folder, "account-sync-base.json");
            File.SetLastWriteTimeUtc(baselineFile, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var previousWrite = File.GetLastWriteTimeUtc(baselineFile);
            var repaints = 0;
            sync.DataChanged += (_, _) => repaints++;
            check(await sync.RefreshAsync() && repaints == 0 && File.GetLastWriteTimeUtc(baselineFile) == previousWrite,
                "unchanged Firebase refresh leaves the baseline on disk and visible screens untouched");
            var previousRevision = sync.ContentRevision;
            check(await sync.PollAsync() && sync.PollInterval.TotalSeconds == 90 &&
                await sync.PollAsync() && sync.PollInterval.TotalSeconds == 120 &&
                await sync.PollAsync() && sync.PollInterval.TotalSeconds == 120 && sync.ContentRevision == previousRevision,
                "idle polling backs off to two minutes without invalidating shared statements");
            PersonalFinances.Instance.SaveName("First device");
            check(sync.PollInterval.TotalSeconds == 45 && sync.ContentRevision != previousRevision,
                "a local edit immediately resets the idle delay and invalidates the old statement");
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["DisplayName"]!.ToString() == "First device", "automatic sync uploads account profile on save");
            check(!sync.HasPendingChanges && handler.ConditionalWrites > 0, "synced state uses conditional writes and has no pending edits");
            var roomStyleId = Guid.NewGuid();
            PersonalFinances.Instance.SaveSharedAccountStyle(roomStyleId, new("Indigo","Travel"));
            check(await sync.RefreshAsync() && !sync.HasPendingChanges &&
                handler.Cloud["financeProfile"]!["SharedAccountStyles"]!.ToJsonString().Contains("Indigo") &&
                !handler.Wire!.ToJsonString().Contains("Indigo"),
                "a joined account's color syncs inside the user's encrypted private vault");
            PersonalFinances.Instance.SaveSharedAccountStyle(roomStyleId, new("Coral","Home"));
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.SharedAccountStyles!.Single().Appearance.Color == "Coral",
                "changing the guest's color replaces one style without creating another account");
            var purchase = new Goblin_Vault.Models.RecurringExpense { Id = Guid.NewGuid(), First = new(2026, 12, 5), OriginalDate = new(2026, 12, 5),
                Frequency = Goblin_Vault.Models.ExpenseFrequency.Monthly, Merchant = "Recurring shop", AmountChf = 5, CategoryId = Guid.NewGuid() };
            RecurringExpenseStore.Current.Change(null, purchase);
            var purchaseKey = purchase.Id.ToString("N");
            check(await sync.RefreshAsync() && handler.Cloud["recurringExpenses"]![purchaseKey]!["AmountChf"]!.GetValue<decimal>() == 5
                && !handler.Wire!.ToJsonString().Contains(purchase.Merchant), "offline recurring purchases sync inside the encrypted vault");
            handler.Cloud["recurringExpenses"]![purchaseKey]!["AmountChf"] = 7; handler.Version++;
            check(await sync.RefreshAsync() && RecurringExpenseStore.Current.Plans.Single().AmountChf == 7,
                "another device's schedule change reaches the local expense manager");
            var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resumeRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.BeforeRead = async () => { reading.SetResult(); await resumeRead.Task; };
            var inFlight = sync.RefreshAsync();
            await reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var explicitRefresh = sync.RefreshAsync();
            resumeRead.SetResult();
            check(await inFlight && await explicitRefresh, "explicit refresh waits for an in-flight sync");
            PersonalFinances.Instance.SetMainAccount(new("Checking", -50, new(2026, 11, 1)));
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["MainAccount"]!["Name"]!.ToString() == "Checking",
                "main account opening settings reach the signed-in Firebase profile");
            handler.Cloud["financeProfile"]!["MainAccount"]!["OpeningBalance"] = 125; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.MainAccount?.OpeningBalance == 125,
                "a second device's opening balance recalibrates the local statement");
            PersonalFinances.Instance.SetMainAccount(null);
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["MainAccount"] is null,
                "removing main account tracking syncs to other devices");
            handler.Cloud["unrelatedLegacyData"] = "keep";
            handler.Cloud["financeProfile"]!["DisplayName"] = "Second device"; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.DisplayName == "Second device", "account sync automatically downloads another device's changes");
            handler.Offline = true; PersonalFinances.Instance.SaveName("Offline edit");
            check(!await sync.RefreshAsync() && sync.HasPendingChanges && PersonalFinances.Instance.Profile.DisplayName == "Offline edit", "offline edits remain safely on the account's device");
            handler.Offline = false;
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["DisplayName"]!.ToString() == "Offline edit", "reconnection automatically uploads offline edits");
            check(handler.Cloud["unrelatedLegacyData"]!.ToString() == "keep", "account sync preserves legacy collections it does not manage");
            PersonalFinances.Instance.SaveName("Local edit"); handler.Cloud["financeProfile"]!["DisplayName"] = "Remote edit"; handler.Version++;
            check(!await sync.RefreshAsync() && sync.HasConflict && PersonalFinances.Instance.Profile.DisplayName == "Local edit", "conflicting device edits preserve local and remote data");
            check(await sync.RefreshAsync("remote") && PersonalFinances.Instance.Profile.DisplayName == "Remote edit", "explicit conflict choice updates the account");
            check(File.Exists(Path.Combine(folder, "before-sync", "finance-profile.json")), "download keeps a recoverable copy of local records");
            PersonalFinances.Instance.SaveName("Write race"); handler.RejectNextWrite = true;
            check(await sync.RefreshAsync() && handler.RejectedWrites == 1 && handler.Cloud["financeProfile"]!["DisplayName"]!.ToString() == "Write race", "ETag rejection retries without overwriting simultaneous cloud changes");
            PersonalFinances.Instance.SaveName("In-flight"); handler.DuringWrite = () => PersonalFinances.Instance.SaveName("Newer input");
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.DisplayName == "Newer input" && sync.HasPendingChanges, "typing during upload is preserved and remains pending");
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["DisplayName"]!.ToString() == "Newer input", "later pass uploads input typed during the previous request");
            var baselinePath = Path.Combine(folder, "account-sync-base.json");
            var olderBaseline = JsonNode.Parse(File.ReadAllText(baselinePath))!;
            olderBaseline["financeProfile"]!.AsObject().Remove("FixedCostStatuses");
            File.WriteAllText(baselinePath, olderBaseline.ToJsonString());
            var month = new DateOnly(2026, 10, 1);
            PersonalFinances.Instance.SaveItem(null, Goblin_Vault.Models.RecurringItemKind.FixedCost, month, "Rent", 500, expectedDay: 1);
            var costId = PersonalFinances.Instance.Profile.Items.Single().Id;
            PersonalFinances.Instance.SetFixedCostPaid(costId, month, true);
            check(await sync.RefreshAsync() && !sync.HasConflict && handler.Cloud["financeProfile"]!["FixedCostStatuses"]!.AsArray().Count == 1,
                "upgrading a pre-checklist Firebase baseline uploads monthly paid status without a false conflict");
            handler.OmitETag = true;
            PersonalFinances.Instance.SaveName("Awaiting a valid version");
            var writes = handler.ConditionalWrites;
            check(!await sync.RefreshAsync() && sync.HasPendingChanges && handler.ConditionalWrites == writes,
                "a missing Firebase ETag keeps edits pending without an unconditional upload");
            handler.OmitETag = false; handler.QuoteETag = true;
            check(await sync.RefreshAsync() && !sync.HasPendingChanges,
                "quoted ETags also round-trip unchanged when Firebase supplies them");
            var preMonthlyBaseline = JsonNode.Parse(File.ReadAllText(baselinePath))!;
            preMonthlyBaseline["financeProfile"]!.AsObject().Remove("IncomeOverrides");
            File.WriteAllText(baselinePath, preMonthlyBaseline.ToJsonString());
            handler.Cloud["financeProfile"]!.AsObject().Remove("IncomeOverrides"); handler.Version++;
            PersonalFinances.Instance.SaveItem(null, Goblin_Vault.Models.RecurringItemKind.Income, month, "Salary", 1000, expectedDay: 25);
            var incomeId = PersonalFinances.Instance.Profile.Items.Single(i => i.Kind == Goblin_Vault.Models.RecurringItemKind.Income).Id;
            PersonalFinances.Instance.SaveIncomeMonth(month, [new(incomeId, 800, "Military service")]);
            check(await sync.RefreshAsync() && !sync.HasConflict
                && handler.Cloud["financeProfile"]!["IncomeOverrides"]![0]!["AmountChf"]!.GetValue<decimal>() == 800,
                "legacy sync baseline upgrades and uploads monthly income without losing the template");
            handler.Cloud["financeProfile"]!["IncomeOverrides"]![0]!["AmountChf"] = 750; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.ForMonth(month).Income == 750
                && PersonalFinances.Instance.ForMonth(month.AddMonths(1)).Income == 1000,
                "another device's monthly income downloads without carrying into the next month");
            PersonalFinances.Instance.SaveIncomeMonth(month, [new(incomeId, null)]);
            check(await sync.RefreshAsync() && PersonalFinances.Instance.ForMonth(month).Income == 1000
                && handler.Cloud["financeProfile"]!["IncomeOverrides"]![0]!["AmountChf"] is null,
                "reset to usual income syncs without deleting the recurring salary");
            var preCostBaseline = JsonNode.Parse(File.ReadAllText(baselinePath))!;
            preCostBaseline["financeProfile"]!.AsObject().Remove("FixedCostOverrides");
            File.WriteAllText(baselinePath, preCostBaseline.ToJsonString());
            handler.Cloud["financeProfile"]!.AsObject().Remove("FixedCostOverrides"); handler.Version++;
            PersonalFinances.Instance.SaveFixedCostMonth(month, [new(costId, 450, "Discount")]);
            check(await sync.RefreshAsync() && !sync.HasConflict
                && handler.Cloud["financeProfile"]!["FixedCostOverrides"]![0]!["AmountChf"]!.GetValue<decimal>() == 450,
                "legacy account baseline upgrades and uploads monthly fixed costs");
            handler.Cloud["financeProfile"]!["FixedCostOverrides"]![0]!["AmountChf"] = 400; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.ForMonth(month).FixedCosts == 400
                && PersonalFinances.Instance.ForMonth(month.AddMonths(1)).FixedCosts == 500 && PersonalFinances.Instance.IsFixedCostPaid(costId, month),
                "another device's monthly fixed cost downloads with the template and paid status intact");
            PersonalFinances.Instance.SaveFixedCostMonth(month, [new(costId, null)]);
            check(await sync.RefreshAsync() && PersonalFinances.Instance.ForMonth(month).FixedCosts == 500
                && handler.Cloud["financeProfile"]!["FixedCostOverrides"]![0]!["AmountChf"] is null,
                "reset to default fixed cost synchronizes without deleting its recurring template");
            var expenseId = Guid.NewGuid();
            var expenseKey = expenseId.ToString("N");
            var expensePath = Path.Combine(folder, "transactions.json");
            File.WriteAllText(expensePath, new JsonArray(new JsonObject { ["Id"] = expenseId.ToString(), ["AmountChf"] = 5,
                ["Description"] = "Keep old note", ["Date"] = "2026-10-15" }).ToJsonString());
            check(await sync.RefreshAsync(), "legacy expense without product fields uploads safely");
            // Reproduce Firebase removing an empty array, including an older saved baseline.
            handler.Cloud["transactions"]![expenseKey]!.AsObject().Remove("Items"); handler.Version++;
            var preProducts = JsonNode.Parse(File.ReadAllText(baselinePath))!;
            preProducts["transactions"]![expenseKey]!.AsObject().Remove("Items");
            File.WriteAllText(baselinePath, preProducts.ToJsonString());
            var productLocal = JsonNode.Parse(File.ReadAllText(expensePath))!;
            productLocal[0]!["Items"] = new JsonArray(new JsonObject { ["ProductName"] = "Milk", ["AmountChf"] = 5 });
            File.WriteAllText(expensePath, productLocal.ToJsonString());
            check(await sync.RefreshAsync() && !sync.HasConflict && handler.Cloud["transactions"]![expenseKey]!["Items"]![0]!["ProductName"]!.ToString() == "Milk",
                "adding product details to a legacy expense uploads through Firebase without false conflicts");
            handler.Cloud["transactions"]![expenseKey]!["Items"]![0]!["ProductName"] = "Whole milk"; handler.Version++;
            check(await sync.RefreshAsync() && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["Items"]![0]!["ProductName"]!.ToString() == "Whole milk",
                "product details edited on another device download to local expense storage");
            var categoryId = Guid.NewGuid().ToString();
            var splitLocal = JsonNode.Parse(File.ReadAllText(expensePath))!;
            splitLocal[0]!["Items"] = new JsonArray(
                new JsonObject { ["ProductName"] = "Milk", ["AmountChf"] = 3, ["CategoryId"] = categoryId, ["CategoryName"] = "Groceries", ["CategoryChosen"] = true },
                new JsonObject { ["ProductName"] = "Pan", ["AmountChf"] = 2, ["CategoryName"] = "Household" });
            File.WriteAllText(expensePath, splitLocal.ToJsonString());
            check(await sync.RefreshAsync() && handler.Cloud["transactions"]![expenseKey]!["Items"]![0]!["CategoryChosen"]!.GetValue<bool>(),
                "an explicit line category and the rest of the receipt upload as one Firebase transaction");
            handler.Cloud["transactions"]![expenseKey]!["Items"]![1]!["CategoryName"] = "Kitchen"; handler.Version++;
            check(await sync.RefreshAsync() && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["Items"]![1]!["CategoryName"]!.ToString() == "Kitchen",
                "an item category edited on a second device downloads with the original receipt");
            productLocal = JsonNode.Parse(File.ReadAllText(expensePath))!;
            productLocal[0]!["Items"] = new JsonArray();
            File.WriteAllText(expensePath, productLocal.ToJsonString());
            check(await sync.RefreshAsync() && handler.Cloud["transactions"]![expenseKey]!["Items"]!.AsArray().Count == 0,
                "switching back to total-only clears product details on Firebase");
            handler.Cloud["transactions"]![expenseKey]!.AsObject().Remove("Items"); handler.Version++;
            check(await sync.RefreshAsync() && !sync.HasPendingChanges
                && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["Description"]!.ToString() == "Keep old note",
                "Firebase omitted empty product arrays do not cause repeated uploads or lose old notes");
            handler.Cloud["transactions"]![expenseKey]!["Items"] = new JsonArray(new JsonObject { ["ProductName"] = "Corrupt total", ["AmountChf"] = 500 }); handler.Version++;
            check(!await sync.RefreshAsync() && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["AmountChf"]!.GetValue<decimal>() == 5,
                "inconsistent product amounts from cloud cannot overwrite a valid local expense");
            handler.Cloud["transactions"]![expenseKey]!.AsObject().Remove("Items"); handler.Version++;
            check(await sync.RefreshAsync(), "sync recovers when cloud product totals are corrected");
            var historical = new Goblin_Vault.Models.HistoricalSavingEntry { Id = Guid.NewGuid(), Month = new(2025, 7, 1), Name = "Taxes", AmountChf = 250, WasSetAside = true };
            var historicalProfile = PersonalFinances.Instance.Profile with { HistoricalSavings = [historical] };
            PersonalFinances.Instance.ReplaceFromCloud(historicalProfile);
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["HistoricalSavings"]![0]!["Name"]!.ToString() == "Taxes",
                "historical saving allocations upload to Firebase through normal profile sync");
            handler.Cloud["financeProfile"]!["HistoricalSavings"]![0]!["AmountChf"] = 240; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.HistoricalSavings.Single().AmountChf == 240,
                "historical saving allocations download on another device without losing source month");
            handler.Cloud["transactions"]![expenseKey]!["DateIsMonthOnly"] = true; handler.Version++;
            check(await sync.RefreshAsync() && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["DateIsMonthOnly"]!.GetValue<bool>(),
                "month-only precision is retained in Firebase expense sync");
            var secondary = new Goblin_Vault.Models.FundAccount(Guid.NewGuid(), "Savings", 50, false);
            var standing = new Goblin_Vault.Models.FundTransfer(Guid.NewGuid(), null, secondary.Id, 20, new(2026,11,1), true, null);
            PersonalFinances.Instance.SaveFund(secondary, standing);
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["FundTransfers"]![0]!["Amount"]!.GetValue<decimal>() == 20,
                "financial accounts and their standing transfers sync together");
            handler.Cloud["transactions"]![expenseKey]!["Items"] = new JsonArray(new JsonObject { ["ProductName"] = "Fruit", ["AmountChf"] = 5.02m });
            handler.Cloud["transactions"]![expenseKey]!["RoundingChf"] = -.02m; handler.Version++;
            check(await sync.RefreshAsync() && JsonNode.Parse(File.ReadAllText(expensePath))![0]!["RoundingChf"]!.GetValue<decimal>() == -.02m,
                "Firebase accepts separately stored receipt rounding and preserves the original item price");
            var order = handler.Cloud["transactions"]![expenseKey]!;
            order["Fees"] = new JsonObject { ["Service"] = .25m, ["Delivery"] = .75m };
            order["Items"]![0]!["AmountChf"] = 4.02m;
            order["RoundingChf"] = .98m;
            handler.Version++;
            check(await sync.RefreshAsync() && !sync.HasConflict, "service and delivery fees download with the receipt");
            var syncedOrder = System.Text.Json.JsonSerializer.Deserialize<StoredTransactionRecord[]>(File.ReadAllText(expensePath))!.Single().ToTransaction([]);
            check(syncedOrder.Fees is { Service: .25m, Delivery: .75m } && syncedOrder.RoundingChf == -.02m &&
                syncedOrder.Items.Single().AmountChf == 4.02m && syncedOrder.AmountChf == 5m,
                "sync preserves separate fees, printed prices and signed rounding without changing the account debit");
            var depositDate = new DateOnly(2026, 10, 23);
            PersonalFinances.Instance.SetIncomeReceipt(incomeId, month, null, 800m, depositDate);
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["IncomeReceipts"]![0]!["Amount"]!.GetValue<decimal>() == 800m,
                "confirmed income syncs to the signed-in Firebase account");
            handler.Cloud["financeProfile"]!["IncomeReceipts"]![0]!["ReceivedOn"] = "2026-10-22"; handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.IncomeReceipts.Single().ReceivedOn.Day == 22,
                "another device's confirmed deposit date downloads without creating a duplicate");
            var bill = new Goblin_Vault.Models.PaymentPlan { Name = "Archive sync", AmountChf = 10, RepeatMonths = 1, FirstDueDate = month };
            PaymentPlanService.Instance.Save(bill); PaymentPlanService.Instance.Archive(bill.Id, depositDate);
            PersonalFinances.Instance.ArchiveTransfer(standing.Id, depositDate);
            PersonalFinances.Instance.EndItem(incomeId, month.AddMonths(1));
            check(await sync.RefreshAsync() && handler.Cloud["paymentBook"]!["Plans"]![0]!["ArchivedFrom"]!.ToString() == "2026-10-23"
                && handler.Cloud["financeProfile"]!["FundTransfers"]![0]!["ArchivedOn"]!.ToString() == "2026-10-23"
                && PersonalFinances.Instance.Profile.Items.Single(i => i.Id == incomeId).At(month.AddMonths(1))?.Active == false,
                "bill, standing order and income archives survive account sync with deposit history intact");
            PersonalFinances.Instance.SaveSpendingCycle(new(SalaryId: incomeId));
            PersonalFinances.Instance.RememberShop("Café Market");
            check(await sync.RefreshAsync() && Guid.Parse(handler.Cloud["financeProfile"]!["SpendingCycle"]!["SalaryId"]!.ToString()) == incomeId
                && handler.Cloud["financeProfile"]!["Shops"]![0]!["Name"]!.ToString() == "Café Market", "saved shop and salary cycle upload with the profile");
            handler.Cloud["financeProfile"]!["SpendingCycle"] = new JsonObject { ["StartDay"] = 25 };
            handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.SpendingCycle == new Goblin_Vault.Models.SpendingCycleSettings(25)
                && PersonalFinances.Instance.Profile.Shops.Single().Name == "Café Market", "remote cycle selection downloads and preserves shop names");
            var customGroup = PersonalFinances.Instance.SaveAccountCategory(null, "Long term");
            PersonalFinances.Instance.MarkGuideSeen();
            PersonalFinances.Instance.SaveFund(secondary with { CategoryId = customGroup.Id, Appearance = new("Amber", "Bitcoin") });
            PersonalFinances.Instance.SetMainAccount(new("Checking", 2000, month) { CategoryId = customGroup.Id, Appearance = new("Teal", "Wallet") });
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["SeenGettingStarted"]!.GetValue<bool>() &&
                handler.Cloud["financeProfile"]!["FundAccounts"]![0]!["Appearance"]!["Icon"]!.ToString() == "Bitcoin" &&
                Guid.Parse(handler.Cloud["financeProfile"]!["MainAccount"]!["CategoryId"]!.ToString()) == customGroup.Id,
                "onboarding and grouped, personalized accounts upload to Firebase");
            File.SetLastWriteTimeUtc(expensePath, previousWrite);
            handler.Cloud["financeProfile"]!["AccountCategories"]![0]!["Name"] = "Family";
            handler.Cloud["financeProfile"]!["MainAccount"]!["Appearance"]!["Color"] = "Violet";
            handler.Version++;
            check(await sync.RefreshAsync() && PersonalFinances.Instance.Profile.AccountCategories.Single().Name == "Family" &&
                PersonalFinances.Instance.Profile.MainAccount!.Appearance!.Color == "Violet",
                "changing an account color or renaming a category reaches a second device");
            check(File.GetLastWriteTimeUtc(expensePath) == previousWrite,
                "a profile-only download leaves the saved expense list intact");
            var writesBeforeRollback = handler.ConditionalWrites;
            handler.Encrypted = false;
            check(!await sync.RefreshAsync() && handler.ConditionalWrites == writesBeforeRollback,
                "a device with an active key refuses a rollback to readable records");
            handler.Encrypted = true;
            PersonalFinances.Instance.DeleteAccountCategory(customGroup.Id);
            check(await sync.RefreshAsync() && handler.Cloud["financeProfile"]!["MainAccount"]!["CategoryId"] is null &&
                handler.Cloud["financeProfile"]!["FundAccounts"]![0]!["OpeningBalance"]!.GetValue<decimal>() == 50m,
                "removing a synced category preserves its accounts on other devices");
            auth.SignOut(); var calls = handler.Calls;
            check(!await sync.RefreshAsync() && handler.Calls == calls, "signed-out account cannot make a cloud request");
        }
        finally { await sync.StopAsync(); Directory.Delete(folder, true); AccountData.Select(""); }
        await CheckReceiptNames(check);
    }

    private static async Task CheckReceiptNames(Action<bool, string> check)
    {
        var uid = "receipt-sync-check-" + Guid.NewGuid().ToString("N");
        AccountData.Select(uid);
        var folder = AccountData.DirectoryPath;
        var handler = new RemoteHandler(uid);
        using var client = new HttpClient(handler, disposeHandler: false);
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, client);
        auth.ConfigureApiKey("test-client-id");
        await auth.SignInEmailAsync("test@example.com", "password", false);
        AccountSync Start() => new(new HttpClient(handler, disposeHandler: false), auth);
        var sync = Start();
        try
        {
            check(await sync.EnrollAsync(handler.Recovery), "scanner dictionary account enrolls");
            // Upgrade from a client with a local spelling dictionary and no correction baseline.
            var baselineFile = Path.Combine(folder, "account-sync-base.json");
            var old = JsonNode.Parse(File.ReadAllText(baselineFile))!.AsObject();
            old.Remove("receiptProductNames");
            File.WriteAllText(baselineFile, old.ToJsonString());
            handler.Cloud.Remove("receiptProductNames");
            File.WriteAllText(Path.Combine(folder, ReceiptProductMemory.FileName),
                new JsonObject { ["MARKET\nC0KE.1"] = "Coke" }.ToJsonString());
            var names = ReceiptProductMemory.Current;
            check(names.Suggest("Market", "C0ke.1") == "Coke" && await sync.RefreshAsync(),
                "previously learned scanner correction survives upgrade and syncs without rescanning");
            var map = handler.Cloud["receiptProductNames"]!.AsObject();
            var first = map.Single();
            check(first.Key.Length == 65 && first.Value!.GetValue<string>() == "Coke" &&
                !map.ToJsonString().Contains("MARKET") && !map.ToJsonString().Contains("C0KE"),
                "unlocked correction contains the reviewed name and a stable lookup ID");
            check(!handler.Wire!.ToJsonString().Contains("Coke") && !handler.Wire.ToJsonString().Contains(first.Key),
                "neither the reviewed product nor its lookup ID is exposed in Firebase");
            var link = await sync.CreateLinkAsync();
            check(link is not null && !handler.LinkRecord!.ToJsonString().Contains(handler.Recovery),
                "a linked device creates an encrypted one-time device invitation");
            await sync.StopAsync();
            Directory.Delete(folder, true); // Simulate a new device with no app data.
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            AccountData.Select(uid);
            names = ReceiptProductMemory.Current;
            sync = Start();
            check(!await sync.RefreshAsync() && sync.Access == VaultAccess.Locked &&
                !await sync.UnlockAsync(VaultEncryption.NewCode()) && !await sync.UnlockAsync("bad-input") &&
                await SecureStorage.Default.GetAsync("goblin-vault.v2." + uid) is null,
                "a new signed-in device cannot read the vault or persist an incorrect key");
            check(names.Suggest("Market", "C0ke.1") == "C0ke.1" && await sync.UnlockAsync(link!)
                && names.Suggest("Market", "C0ke.1") == "Coke" && names.Suggest("Other shop", "C0ke.1") == "C0ke.1",
                "fresh device restores the correction for the same account and shop into its open scanner");
            check(!await sync.UnlockAsync(link!), "device link cannot be redeemed twice");
            var expired = await sync.CreateLinkAsync();
            handler.LinkRecord!["expires"] = 1;
            check(!await sync.UnlockAsync(expired!), "expired invitations cannot unlock a device");
            await SecureStorage.Default.SetAsync("goblin-vault.v2." + uid, "unreadable device key");
            check(!await sync.RefreshAsync() && sync.Access == VaultAccess.Locked &&
                await sync.UnlockAsync(handler.Recovery) && sync.Access == VaultAccess.Ready,
                "a recovery code restores access even if the stored device key becomes unreadable");
            var key = VaultEncryption.ReadCode(handler.Recovery, 32);
            var plain = Encoding.UTF8.GetBytes("synthetic receipt");
            var box = VaultEncryption.Seal(plain, key, uid, "account");
            check(!JsonNode.DeepEquals(box, VaultEncryption.Seal(plain, key, uid, "account")),
                "encrypting the same records twice uses independent nonces");
            bool Rejected(string user, string purpose)
            {
                try { VaultEncryption.Open(box, key, user, purpose); return false; }
                catch (CryptographicException) { return true; }
            }
            check(Rejected("another-user", "account") && Rejected(uid, "device-link"), "ciphertext is bound to account and purpose");
            box["ciphertext"] = Convert.ToBase64String(new byte[plain.Length]);
            check(Rejected(uid, "account"), "altered ciphertext fails authentication");
            var history = RandomNumberGenerator.GetBytes(180000);
            var large = VaultEncryption.Seal(history, key, uid, "account");
            check(large["ciphertext"] is JsonArray && history.SequenceEqual(VaultEncryption.Open(large, key, uid, "account")),
                "long account histories round-trip in bounded database strings");
            handler.Offline = true;
            names.Confirm("Market", [("M1lk", "Milk")]);
            check(!await sync.RefreshAsync() && sync.HasPendingChanges && names.Suggest("Market", "M1lk") == "Milk",
                "offline product correction stays usable and pending");
            handler.Offline = false;
            handler.Cloud["receiptProductNames"]![first.Key] = "Cola";
            handler.Version++;
            handler.DuringWrite = () => names.Confirm("Market", [("Br3ad", "Bread")]);
            check(await sync.RefreshAsync() && await sync.RefreshAsync() && !sync.HasPendingChanges &&
                names.Suggest("Market", "C0ke.1") == "Cola" && names.Suggest("Market", "Br3ad") == "Bread" &&
                handler.Cloud["receiptProductNames"]!.AsObject().Count == 3,
                "independent remote, offline and in-flight scanner edits all survive reconnect");
            handler.Cloud["receiptProductNames"]![first.Key] = "Diet cola"; handler.Version++;
            names.Confirm("Market", [("C0ke.1", "Cola Zero")]);
            PersonalFinances.Instance.SaveName("Another edit");
            check(await sync.RefreshAsync() && !sync.HasConflict && handler.Cloud["receiptProductNames"]![first.Key]!.ToString() == "Cola Zero" &&
                handler.Cloud["financeProfile"]!["DisplayName"]!.ToString() == "Another edit",
                "concurrent reviews of one spelling do not block financial sync");
            names.Confirm("Market", [("M1lk", "M1lk")]);
            check(await sync.RefreshAsync() && handler.Cloud["receiptProductNames"]!.AsObject().Count == 2,
                "reverting a spelling removes only that correction from the account");
            handler.Cloud.Remove("receiptProductNames"); handler.Version++;
            check(await sync.RefreshAsync() && names.Suggest("Market", "C0ke.1") == "C0ke.1" &&
                names.Suggest("Market", "Br3ad") == "Br3ad", "an empty Firebase correction node clears the device cache");
        }
        finally { await sync.StopAsync(); Directory.Delete(folder, true); AccountData.Select(""); }
    }
    private sealed class RemoteHandler(string uid) : HttpMessageHandler
    {
        public JsonObject Cloud = new();
        public readonly string Recovery = VaultEncryption.NewCode();
        public bool RulesEnabled = true, Encrypted;
        public JsonObject? Wire, LinkRecord;
        private string? linkPath;
        public bool Offline, RejectNextWrite, OmitETag, QuoteETag;
        public int Version, Calls, ConditionalWrites, RejectedWrites;
        public Action? DuringWrite;
        public Func<Task>? BeforeRead;
        private string ETag => QuoteETag ? "\"firebase-version-" + Version + "=\"" : "firebase-version-" + Version + "=";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            if (request.RequestUri!.Host == "identitytoolkit.googleapis.com") return Reply(HttpStatusCode.OK,
                new JsonObject { ["localId"] = uid, ["email"] = "test@example.com", ["idToken"] = "fake", ["refreshToken"] = "fake-refresh", ["expiresIn"] = "3600" }.ToJsonString());
            if (Offline) throw new HttpRequestException();
            var path = request.RequestUri.AbsolutePath;
            if (path == "/users/" + uid + "/goblin-vault/v4/_sync/state.json" || path == "/vaultCapabilities/treeSyncEnabled.json") return Reply(HttpStatusCode.OK, "null");
            if (path == "/users/" + uid + "/goblin-vault/v3/head.json" || path == "/vaultCapabilities/recordSyncEnabled.json" || path == "/vaultCapabilities/recordSync/" + uid + ".json") return Reply(HttpStatusCode.OK, "null");
            if (path == "/vaultCapabilities/v2.json") return Reply(HttpStatusCode.OK, RulesEnabled ? "true" : "null");
            if (path.StartsWith("/vaultDeviceLinks/" + uid + "/"))
            {
                if (request.Method == HttpMethod.Put)
                {
                    LinkRecord = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!.AsObject();
                    linkPath = path;
                }
                else if (LinkRecord is null || path != linkPath) return Reply(HttpStatusCode.Forbidden, "null");
                else if (request.Method == HttpMethod.Delete)
                {
                    if (request.Headers.NonValidated["if-match"].Single() != "link-version") return Reply(HttpStatusCode.PreconditionFailed, "null");
                    LinkRecord = null;
                }
                var reply = Reply(HttpStatusCode.OK, LinkRecord?.ToJsonString() ?? "null");
                reply.Headers.TryAddWithoutValidation("ETag", "link-version");
                return reply;
            }
            if (path != "/users/" + uid + "/goblin-vault.json") throw new InvalidOperationException("Wrong account path");
            var vaultKey = VaultEncryption.ReadCode(Recovery, 32);
            if (request.Method == HttpMethod.Get)
            {
                if (BeforeRead is { } before) { BeforeRead = null; await before(); }
                // Firebase returns bare base64 ETags, unlike the quoted HTTP tags
                // accepted by HttpResponseHeaders.ETag. Exercise the actual wire format.
                var root = new JsonObject { ["v1"] = Cloud.DeepClone() };
                var wire = Encrypted ? new JsonObject { ["v2"] = VaultEncryption.Seal(Encoding.UTF8.GetBytes(root.ToJsonString()), vaultKey, uid, "account") } : root;
                var response = Reply(HttpStatusCode.OK, wire.ToJsonString());
                if (!OmitETag) response.Headers.TryAddWithoutValidation("ETag", ETag);
                return response;
            }
            ConditionalWrites++;
            var expected = request.Headers.NonValidated["if-match"].Single();
            if (RejectNextWrite) { RejectNextWrite = false; Version++; RejectedWrites++; return Reply(HttpStatusCode.PreconditionFailed, "{}"); }
            if (expected != ETag) return Reply(HttpStatusCode.PreconditionFailed, "{}");
            Wire = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!.AsObject();
            if (Wire.Count != 1 || Wire["v2"] is null) return Reply(HttpStatusCode.BadRequest, "null");
            Cloud = JsonNode.Parse(VaultEncryption.Open(Wire["v2"]!, vaultKey, uid, "account"))!["v1"]!.AsObject();
            Encrypted = true; Version++;
            var action = DuringWrite; DuringWrite = null; action?.Invoke();
            return Reply(HttpStatusCode.OK, Wire.ToJsonString());
        }
        private static HttpResponseMessage Reply(HttpStatusCode status, string text) => new(status) { Content = new StringContent(text) };
    }
}
