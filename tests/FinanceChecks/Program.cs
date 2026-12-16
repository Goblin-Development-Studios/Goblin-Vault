using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;
using static Goblin_Vault.Services.PersonalFinanceMath;

if (args is ["--record-device", var stage, var run]) { Console.WriteLine(await DeviceRecordChecks.Run(stage, run)); return; }
if (args is ["--scanner-emulator"]) { await ScannerLearningChecks.Emulator(); return; }
if (args is ["--vault-emulator"])
{
    await VaultEmulatorChecks.Run();
    return;
}

var passed = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); passed++; Console.WriteLine($"PASS {label}"); }
void Throws(Action action, string label) { try { action(); } catch { Check(true, label); return; } throw new Exception(label); }
SharingChecks.Run(Check,Throws);
PlayUpdateChecks.Run(Check);
BetaUpdateChecks.Run(Check);
var today = new DateOnly(2026, 10, 13);
Check(TryMoney("12,50", out var comma) && comma == 12.50m, "comma decimal is not a thousands separator");
Check(TryMoney("CHF 1’250.50", out var swiss) && swiss == 1250.50m, "Swiss amount parsing");
Check(!TryMoney("12.345", out _), "sub-cent input rejected");
Check(!TryMoney("1,234.56", out _), "ambiguous mixed separators rejected");
Check(MonthlySaving(1000, 100, today, new DateOnly(2026, 12, 1)) == 300, "inclusive saving months");
Check(MonthlySaving(100, 0, today, today.AddMonths(2)) == 33.34m, "round required saving upward to cents");
Check(MonthlySaving(100, 125, today, today.AddMonths(2)) == 0, "overfunded goals do not create negative saving");
Check(MonthlySaving(100, 25, today, today.AddMonths(-1)) == 75, "past-due goals require remaining balance now");
var monthly = new PaymentPlan { Name = "Rent", AmountChf = 1200, FirstDueDate = new(2026, 1, 31), RepeatMonths = 1 };
var dates = Occurrences(monthly, new(2026, 1, 1), new(2026, 3, 31)).Select(p => p.DueDate).ToArray();
Check(dates.SequenceEqual(new DateOnly[] { new(2026, 1, 31), new(2026, 2, 28), new(2026, 3, 31) }), "month-end recurring dates preserve anchor");
var leap = monthly with { FirstDueDate = new(2024, 2, 29), RepeatMonths = 12 };
Check(Occurrences(leap, new(2024, 1, 1), new(2028, 12, 31)).Last().DueDate == new DateOnly(2028, 2, 29), "yearly leap-day anchor restored");
var annual = new PaymentPlan { Name = "Insurance", AmountChf = 900, SavedChf = 300, FirstDueDate = new(2026, 10, 20), RepeatMonths = 12 };
var book = new PaymentBook { Plans = [annual] };
Check(BillBudget(book, today) == 600, "only unfunded bill portion consumes this month's budget");
Check(FutureBillSaving(book, today) == 0, "current bill is not also deducted as future saving");
var future = annual with { FirstDueDate = new(2027, 1, 20) };
Check(FutureBillSaving(new() { Plans = [future] }, today) == 150, "reserve crosses year boundary");
var root = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "finance-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    await ReceiptModelChecks.Run(root, Check);
    ScannerLearningChecks.Run(root, Check);
    ArchiveDepositChecks.Run(root, Check, Throws);
    CapitalChecks.Run(root, Check, Throws);
    BalanceWorkflowChecks.Run(root, Check);
    IncomingPaymentChecks.Run(root, Check, Throws);
    AccountSpendingAndAssetChecks.Run(root, Check, Throws);
    SpendingPeriodChecks.Run(root, Check);
    IncomePatternChecks.Run(root, Check, Throws);
    SubscriptionChecks.Run(root, Check, Throws);
    BillReserveChecks.Run(root, Check, Throws);
    RecurringExpenseChecks.Run(root, Check, Throws);
    await PeriodPlanningChecks.Run(root, Check);
    ExpenseCategoryChecks.Run(root, Check, Throws);
    var path = Path.Combine(root, "payments.json");
    var service = new PaymentPlanService(path);
    service.Save(annual);
    var paid = service.Pay(annual.Id, annual.NextDueDate, today);
    Check(service.Book.Plans.Single().NextDueDate == new DateOnly(2027, 10, 20), "pay advances recurring bill");
    Check(BillBudget(service.Book, today) == 600, "payment retains the same budget impact");
    Check(FutureBillSaving(service.Book, today) == 0, "next annual saving cycle begins after payment month");
    Throws(() => service.Pay(annual.Id, annual.NextDueDate, today), "stale pay action cannot double-log");
    var workspace = new FakeWorkspace();
    service.EnsureExpenseRecords(workspace); service.EnsureExpenseRecords(workspace);
    Check(workspace.Rows.Count == 1 && workspace.Rows[0].IsPlannedPayment, "receipt recovery is idempotent");
    Check(EverydaySpend(workspace.Rows, today) == 0, "paid bills not deducted again as everyday spending");
    Check(BillBudget(new(), today, workspace.Rows) == 900, "downloaded bill expenses count even before payment plans are synced");
    var stored = JsonSerializer.Deserialize<StoredTransactionRecord>(JsonSerializer.Serialize(StoredTransactionRecord.FromTransaction(workspace.Rows[0])))!;
    Check(stored.ToTransaction(workspace.Categories).IsPlannedPayment, "bill flag survives JSON persistence/cloud record");
    service = new PaymentPlanService(path);
    Check(service.Book.History.Single().FromSavingsChf == 300, "saved funding history survives restart");
    service.UndoPayment(paid.Id);
    Check(service.Book.Plans.Single().SavedChf == 300 && service.Book.Plans.Single().NextDueDate == annual.NextDueDate, "undo restores due date and saved funds");
    var cloud = JsonSerializer.Deserialize<PaymentBook>(JsonSerializer.Serialize(service.Book))!;
    service.ReplaceFromCloud(cloud);
    Check(service.Book.Plans.Single().SavedChf == 300 && File.Exists(path + ".before-sync"), "cloud payment restore preserves balance and keeps local backup");
    Throws(() => service.ReplaceFromCloud(new PaymentBook { Plans = [annual, annual] }), "duplicate cloud plans rejected");
    Check(service.Book.Plans.Count == 1, "invalid cloud data cannot replace local plans");
    var oneOff = annual with { Id = Guid.NewGuid(), RepeatMonths = 0 };
    service.Save(oneOff); service.Pay(oneOff.Id, oneOff.NextDueDate, today);
    Check(!Occurrences(service.Book.Plans.Single(p => p.Id == oneOff.Id), today, today.AddYears(2)).Any(), "paid one-off does not recur");
    File.WriteAllText(path, "broken-json"); service = new PaymentPlanService(path);
    Throws(() => service.Save(annual), "corrupt saved payment file is not overwritten");
    Check(File.ReadAllText(path) == "broken-json", "corrupt original retained intact");
    var profilePath = Path.Combine(root, "profile.json");
    var originalCategory = new Category { Name = "Food" };
    var initial = new FinanceProfile { Categories = [originalCategory, new Category { Name = "Transport" }] };
    var profile = new FinanceProfileStore(profilePath, initial);
    profile.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Salary", 1000);
    var salaryId = profile.Profile.Items.Single().Id;
    profile.SaveItem(salaryId, RecurringItemKind.Income, new(2026, 10, 13), "Salary", 1200);
    Check(profile.ForMonth(new(2026, 9, 30)).Income == 1000 && profile.ForMonth(today).Income == 1200, "raise applies from chosen month without rewriting past months");
    profile.SaveItem(salaryId, RecurringItemKind.Income, new(2027, 1, 1), "Salary", 1400);
    profile.SaveItem(salaryId, RecurringItemKind.Income, new(2026, 5, 1), "Salary", 1050);
    Check(profile.ForMonth(new(2026, 4, 1)).Income == 1000 && profile.ForMonth(new(2026, 6, 1)).Income == 1050
        && profile.ForMonth(today).Income == 1200 && profile.ForMonth(new(2027, 1, 1)).Income == 1400, "backdated corrections preserve subsequent scheduled raises");
    profile.SaveItem(null, RecurringItemKind.FixedCost, new(2026, 1, 1), "Rent", 500);
    profile.SaveItem(null, RecurringItemKind.FixedCost, new(2026, 1, 1), "Phone", 20);
    var phone = profile.Profile.Items.Single(i => i.At(today)?.Name == "Phone");
    profile.SaveItem(phone.Id, RecurringItemKind.FixedCost, new(2026, 7, 1), "Phone", 25);
    profile.SaveItem(phone.Id, RecurringItemKind.FixedCost, new(2026, 11, 1), "Phone", 25, false);
    Check(profile.ForMonth(new(2026, 6, 1)).FixedCosts == 520 && profile.ForMonth(today).FixedCosts == 525
        && profile.ForMonth(new(2026, 11, 1)).FixedCosts == 500, "individual fixed costs change and stop without erasing old costs");
    profile.SavePreferences(new(2026, 3, 1), 50, 0); profile.SavePreferences(new(2026, 10, 1), 75, 300);
    Check(profile.ForMonth(new(2026, 2, 1)).GoalSaving == 0 && profile.ForMonth(new(2026, 9, 1)).GoalSaving == 50
        && profile.ForMonth(today).OptionalBudget == 300, "optional plans also retain effective-month history");
    profile.SaveName("Test profile");
    profile = new FinanceProfileStore(profilePath, initial);
    Check(profile.Profile.DisplayName == "Test profile" && profile.ForMonth(new(2026, 9, 1)).Income == 1050
        && profile.ForMonth(today).FixedCosts == 525, "profile and dated amounts survive restart");
    var savedProfile = File.ReadAllText(profilePath);
    Throws(() => profile.SaveItem(salaryId, RecurringItemKind.Income, today, "Salary", -2), "negative recurring amount rejected");
    Check(File.ReadAllText(profilePath) == savedProfile, "invalid amount leaves profile file unchanged");
    var year = YearReport.Build(profile, new(), [], 2026);
    Check(year.Single(r => r.Label == "Total income").Total == 12850, "year total reflects midyear and October raises");
    Check(year.Single(r => r.Label == "Total fixed costs").Total == 6220, "year total uses itemized costs and stop dates");
    Check(year.Single(r => r.Label == "Phone").Values[10] is null, "stopped fixed cost absent from later months in yearly table");
    var paidBook = new PaymentBook { Plans = [monthly with { PaidOccurrences = 1 }], History = [new() { PlanId = monthly.Id, Name = "Rent", DueDate = new(2026, 1, 31), PaidDate = new(2026, 2, 1), AmountChf = 1200 }] };
    var paidTx = new Transaction { Date = new(2026, 2, 1), AmountChf = 1200, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved };
    var billYear = YearReport.Build(profile, paidBook, [paidTx], 2026);
    Check(billYear.Single(r => r.Label == "Total bills due").Values[0] == 1200
        && billYear.Single(r => r.Label == "Total expenses logged").Values[0] == 0
        && billYear.Single(r => r.Label == "Total expenses logged").Values[1] == 1200, "year view distinguishes bill due month from actual payment month");
    profile.SaveCategory(originalCategory.Id, "Groceries");
    var legacyExpense = new StoredTransactionRecord { Date = "2026-01-04", AmountChf = 12, CategoryName = "Food" };
    Check(legacyExpense.ToTransaction(profile.Profile.Categories).CategoryName == "Groceries", "category rename resolves older expenses without stored category IDs");
    profile.DeleteCategory(originalCategory.Id);
    Check(!profile.Profile.Categories.Single(c => c.Id == originalCategory.Id).IsActive
        && legacyExpense.ToTransaction(profile.Profile.Categories).AmountChf == 12
        && legacyExpense.ToTransaction(profile.Profile.Categories).CategoryName == "Groceries", "deleting a category preserves earlier expenses");
    Throws(() => profile.SaveCategory(null, "Food"), "old category name cannot hijack historical expenses");
    Throws(() => profile.DeleteCategory(profile.Profile.Categories.Single(c => c.IsActive).Id), "last active category cannot be deleted");
    profile.SaveCategory(originalCategory.Id, "Groceries");
    Check(profile.Profile.Categories.Count(c => c.IsActive) == 2, "deleted category can be restored");
    profile.RemoveRevision(salaryId, new(2026, 5, 1));
    Check(profile.ForMonth(new(2026, 9, 1)).Income == 1000 && profile.ForMonth(today).Income == 1200, "removing mistaken change restores preceding amount only until next revision");
    var cloudProfile = JsonSerializer.Deserialize<FinanceProfile>(JsonSerializer.Serialize(profile.Profile))!;
    profile.ReplaceFromCloud(cloudProfile);
    Check(File.Exists(profilePath + ".before-sync") && profile.ForMonth(new(2026, 9, 1)).Income == 1000, "device transfer retains complete income history and keeps backup");
    Throws(() => profile.ReplaceFromCloud(cloudProfile with { Items = [cloudProfile.Items[0], cloudProfile.Items[0]] }), "duplicate cloud profile items rejected");
    File.WriteAllText(profilePath, "broken-json"); profile = new FinanceProfileStore(profilePath, initial);
    Throws(() => profile.SaveName("Overwrite"), "unreadable profile cannot be overwritten");
    Check(File.ReadAllText(profilePath) == "broken-json", "original unreadable profile preserved");
    var syncStore = new FinanceProfileStore(Path.Combine(root, "sync-profile.json"), initial);
    var sync = new ProfileSyncEngine(syncStore, Path.Combine(root, "sync-state.json"));
    var remote = new FakeProfileRemote();
    Check(await sync.SyncAsync("account-a", remote) && remote.Profile is not null, "new profile uploads to empty authenticated cloud location");
    syncStore.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Salary", 1000);
    Check(await sync.SyncAsync("account-a", remote) && remote.Profile!.Items.Single().At(today)!.AmountChf == 1000, "local changes upload automatically against known cloud version");
    remote.Profile = remote.Profile! with { DisplayName = "Changed on phone" }; remote.Version++;
    Check(await sync.SyncAsync("account-a", remote) && syncStore.Profile.DisplayName == "Changed on phone", "clean local profile receives newer phone changes");
    syncStore.SaveName("Local edit"); remote.Profile = remote.Profile! with { DisplayName = "Concurrent phone edit" }; remote.Version++;
    Check(!await sync.SyncAsync("account-a", remote) && syncStore.Profile.DisplayName == "Local edit"
        && remote.Profile.DisplayName == "Concurrent phone edit", "concurrent edits retain both copies instead of silently overwriting");
    Check(await sync.SyncAsync("account-a", remote, "download") && syncStore.Profile.DisplayName == "Concurrent phone edit", "explicit conflict download selects cloud profile");
    syncStore.SaveName("Offline edit"); remote.Offline = true;
    Check(!await sync.SyncAsync("account-a", remote) && syncStore.Profile.DisplayName == "Offline edit", "offline edits persist locally");
    remote.Offline = false;
    Check(await sync.SyncAsync("account-a", remote) && remote.Profile!.DisplayName == "Offline edit", "offline edits upload after reconnect");
    syncStore.SaveName("Racing edit"); remote.Race = true;
    Check(!await sync.SyncAsync("account-a", remote) && remote.Profile!.DisplayName == "Offline edit", "conditional write rejects change made during upload");
    remote.Race = false;
    Check(!await sync.SyncAsync("account-b", remote), "account change cannot automatically send old profile to another user");
    Check(await sync.SyncAsync("account-a", remote, "upload") && remote.Profile!.DisplayName == "Racing edit", "explicit upload resolves chosen local profile");
    var secondDevice = new FinanceProfileStore(Path.Combine(root, "second-device.json"), initial);
    var secondSync = new ProfileSyncEngine(secondDevice, Path.Combine(root, "second-sync.json"));
    Check(!await secondSync.SyncAsync("account-a", remote) && remote.Profile!.DisplayName == "Racing edit", "unlinked device cannot overwrite existing cloud profile");
    Check(await secondSync.SyncAsync("account-a", remote, "download") && secondDevice.ForMonth(today).Income == 1000,
        "linking second device downloads complete recurring income history");
}
finally { Directory.Delete(root, true); }
var expenses = new[] {
    new Transaction { Date = today, AmountChf = 10, ReviewStatus = ReviewStatus.Approved },
    new Transaction { Date = today.AddDays(-1), AmountChf = 20, ReviewStatus = ReviewStatus.Approved },
    new Transaction { Date = today.AddDays(-2), AmountChf = 35, ReviewStatus = ReviewStatus.Approved },
    new Transaction { Date = today.AddMonths(-1), AmountChf = 999, ReviewStatus = ReviewStatus.Approved },
    new Transaction { Date = today, AmountChf = 999, ReviewStatus = ReviewStatus.Pending }
};
Check(EverydaySpend(expenses, today) == 65, "month boundaries and unreviewed drafts excluded");
Check(EverydaySpend(expenses, today.AddMonths(1)) == 0, "empty current month never falls back to historical spending");
Check(SpendingProjection(expenses, today) == 155, "month-end spending pace uses elapsed calendar days");
Check(SpendingProjection([], today) is null, "no prediction fabricated for empty month");
Check(FutureBillSaving(new() { Plans = [monthly with { FirstDueDate = today.AddMonths(1) }] }, today) == 0, "monthly rent is not reserved a second time for next month");
var suggestion = ReceiptOcrParserService.Instance.BuildSuggestion("COOP\n13.10.2026\nMilk 2.50\nTOTAL CHF 12.50", "");
Check(suggestion.Merchant == "COOP" && suggestion.AmountChf == 12.50m && suggestion.Date == today, "receipt total date and shop extraction");
ProductChecks.Run(Check);
FundChecks.Run(Check);
MainAccountChecks.Run(Check);
ReceiptProductChecks.Run(Check);
HistoricalPlanChecks.Run(Check);
await RegionalChecks.Run(Check);
await PaydayChecks.Run(Check);
MonthlyIncomeChecks.Run(Check);
MonthlyFixedCostChecks.Run(Check);
await AccountChecks.Run(Check);
await MfaChecks.Run(Check);
await AccountSyncChecks.Run(Check);
RecordVaultChecks.Run(Check);
TreeVaultChecks.Run(Check);
Console.WriteLine($"{passed} checks passed.");

