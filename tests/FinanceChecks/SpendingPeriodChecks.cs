using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class SpendingPeriodChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var nov = new DateOnly(2025, 11, 1);
        var dec = nov.AddMonths(1);
        var pay = nov.AddDays(22);
        var window = new SpendingPeriod(pay, dec.AddDays(21), dec, false, false);
        var spend = new MonthlySpendingMoney(2000, 0, 1570, 400, 20, 0, 0, 9.90m);
        var asOf = dec.AddDays(10);
        check(spend.ProjectedLeft(window, asOf) == -908.85m && spend.Left == .10m,
            "ten rappen left minus eleven days at the unrounded spending rate forecasts a shortfall without changing Home");
        check((spend with { MoneyIn = 1000 }).ProjectedLeft(window, asOf) == 91.15m &&
            (spend with { MoneyIn = 908.85m }).ProjectedLeft(window, asOf) == 0m,
            "incoming money changes the projected remainder without changing the spending rate or deducting bills twice");
        check((spend with { OpeningOverdraft = 50 }).ProjectedLeft(window, asOf) == -958.85m &&
            spend.ProjectedLeft(window, window.End) == spend.Left &&
            spend.ProjectedLeft(window with { AwaitingFirstSalary = true }, asOf) == spend.Left,
            "the forecast keeps existing deficits and stops extrapolating on the final day or while waiting for the first salary");
        var store = new FinanceProfileStore(Path.Combine(root, "cycle.json"), new() { Categories = [new() { Name = "Other" }] });
        store.SaveItem(null, RecurringItemKind.Income, nov, "Salary", 2000, expectedDay: 23);
        var salary = store.Profile.Items.Single().Id;
        store.SaveItem(null, RecurringItemKind.Income, nov, "Refund", 25);
        var refund = store.Profile.Items.Last().Id;
        store.SaveItem(null, RecurringItemKind.FixedCost, nov, "Rent", 750, expectedDay: 25);
        store.SaveItem(null, RecurringItemKind.FixedCost, nov, "Fixed fee", 50, expectedDay: 2);
        var fee = store.Profile.Items.Last().Id;
        store.SaveFixedCostMonth(dec, [new(fee, 55)]);
        store.SaveItem(null, RecurringItemKind.FixedCost, nov, "Undated", 15);
        store.SetMainAccount(new("Bank", -100, pay));
        var bills = new PaymentBook { Plans = [new() { Name = "One-off", AmountChf = 35, FirstDueDate = dec.AddDays(4) }] };
        var expenses = new[] { new Transaction { Date = pay.AddDays(-1), AmountChf = 99, ReviewStatus = ReviewStatus.Approved },
            new Transaction { Date = pay, AmountChf = 10, ReviewStatus = ReviewStatus.Approved },
            new Transaction { Date = dec, AmountChf = 15, ReviewStatus = ReviewStatus.Approved },
            new Transaction { Date = dec, DateIsMonthOnly = true, AmountChf = 90, ReviewStatus = ReviewStatus.Approved } };
        MonthlySpendingMoney At(DateOnly d) => MonthlySpendingMoney.Build(store, expenses, bills, [], d);
        SpendingPeriod Period(DateOnly d) => SpendingPeriod.For(store.Profile, d);
        store.SaveSpendingCycle(new(SalaryId: salary));
        check(Period(dec).AwaitingFirstSalary, "no spendable salary period before first confirmed deposit");
        store.SetIncomeReceipt(salary, nov, null, 2000, pay);
        store.SetIncomeReceipt(refund, dec, null, 25, dec);
        var tax = new PaymentPlan { Name = "January tax", FirstDueDate = new DateOnly(2026,1,1), AmountChf = 600, SavedChf = 100 };
        check(PaydayPlanning.SetAsideForBill(tax, store.Profile, Period(dec)) == 250 &&
            PaydayPlanning.SetAsideForBill(tax with { FirstDueDate = dec.AddDays(22) }, store.Profile, Period(dec)) == 500,
            "the current salary and the next salary share a January bill, while same-day pay cannot fund a bill");
        var result = At(dec);
        check(Period(dec).Start == pay && Period(dec).End == dec.AddDays(21) && Period(pay).ReportMonth == dec && result.Received == 2025,
            "December continues the November deposit and a secondary income does not restart the cycle");
        check(result.FixedCosts == 820 + 50 + 15 && result.Everyday == 115 && result.OpeningOverdraft == 100 && result.Bills == 35 && result.Left == 890,
            "salary cycle reserves its fixed costs and two unpaid November charges, with one opening overdraft");
        check(At(nov.AddDays(29)).Left == result.Left - 25 + 15, "calendar rollover only changes the new day's transactions");
        check(Period(dec.AddDays(23)).Start == pay, "passing expected payday cannot reset money before confirmation");
        var early = dec.AddDays(20);
        store.SetIncomeReceipt(salary, dec, null, 1900, early);
        check(Period(early.AddDays(-1)).End == early.AddDays(-1) && Period(early).Start == early && At(early).Received == 1900,
            "actual early payday closes the previous period, and opens the next on the deposit date");
        store.SetIncomeReceipt(salary, dec, store.Profile.IncomeReceipts.Single(r => r.ItemId == salary && r.Month == dec), null, default);
        check(Period(early).Start == pay, "undoing a salary confirmation restores previous period");
        store.SetIncomeReceipt(salary, dec, null, 2100, dec.AddDays(24));
        var jan = dec.AddMonths(1);
        var nextPay = dec.AddDays(24);
        var periodExpenses = expenses.Append(new Transaction { Date = nextPay, AmountChf = 6.05m, ReviewStatus = ReviewStatus.Approved }).ToArray();
        var ledger = new ExpensePeriodLedger(store.Profile);
        var decemberRows = YearReport.Build(store, bills, periodExpenses, 2025);
        var januaryRows = YearReport.Build(store, bills, periodExpenses, 2026);
        var decTotal = decemberRows.Single(r => r.Label == "Everyday expenses").Values[11];
        check(decTotal == result.Everyday && januaryRows.Single(r => r.Label == "Everyday expenses").Values[0] == 6.05m
            && periodExpenses.Where(t => ledger.MonthFor(t) == dec).Sum(t => t.AmountChf) == decTotal
            && ledger.MonthForDate(nextPay) == jan && ledger.MonthForDate(nextPay.AddDays(-1)) == dec,
            "Year, Home and expense drill-down use the same period across the actual payday and the year boundary");
        var decemberClose = YearReport.MonthEnds(store, bills, periodExpenses, 2025)[dec];
        check(decemberClose.Everyday == decTotal && decemberClose.Income == 2025 && decemberClose.Commitments == 855
            && januaryRows.Single(r => r.IncomeId == salary).Deposits![0]?.Amount == 2100
            && decemberRows.Single(r => r.IncomeId == salary).SourceMonths![11] == nov,
            "the late salary and its actual amount appear once in the funded month with the original payroll edit target");
        var overlapping = new[] { "Ausgaben_MAI!A4:E4", "Ausgaben_JUN" }.Select(s => new Transaction {
            Date = new(2025,5,22), AmountChf = 2, ReviewStatus = ReviewStatus.Approved, OriginalSourceRef = s, SourceType = SourceType.WorkbookImport
        }).ToArray();
        check(ledger.MonthFor(overlapping[0]) == new DateOnly(2025,5,1) && ledger.MonthFor(overlapping[1]) == new DateOnly(2025,6,1)
            && YearReport.Build(store, bills, overlapping, 2025).Single(r => r.Label == "Everyday expenses").Total == 4,
            "two receipts with the same date on different Excel sheets retain their own period and count exactly once");
        check(Period(dec.AddDays(23)).Start == pay && Period(dec.AddDays(24)).Start == dec.AddDays(24)
            && At(dec.AddDays(24)).Received == 2100, "late salary closes the old period only on the actual bank date");
        store.SaveSpendingCycle(new(31));
        var feb = new DateOnly(2025, 2, 28);
        check(Period(feb).Start == feb && Period(feb).End == new DateOnly(2025,3,30)
            && Period(new DateOnly(2026,1,1)).Start == new DateOnly(2025,12,31), "fixed-day periods clamp to short months and cross years");
        store.SaveSpendingCycle(new());
        check(Period(dec).Calendar && At(dec).Received == 25, "returning to calendar mode preserves stored history");
        store.RememberShop("  Café   Müller ");
        store.RememberShop("CAFÉ MÜLLER");
        var reopened = new FinanceProfileStore(Path.Combine(root, "cycle.json"), new());
        var names = new ShopNames(reopened.Profile, [new() { Merchant = "Coop City" }, new() { Merchant = "Coop" }]);
        check(names.Suggest("Copm").Count() == 0 && names.Suggest("Cooop").Contains("Coop")
            && names.FromReceipt("Shop", "Coop City\nBread 2.00") == "Coop City", "small typing errors suggest a shop and an exact OCR header reuses a saved name");
        check(reopened.Profile.Shops.Count == 1 && names.Suggest("mull").Single() == "Café Müller"
            && names.Suggest("coo").Count() == 2 && names.Canonical("  café  müller ") == "Café Müller"
            && names.Canonical("Co") == "Co", "saved shops survive restart, include older expenses and never silently merge a partial match");

        var subscriptions = new FinanceProfileStore(Path.Combine(root, "subscriptions.json"),
            new() { SpendingCycle = new(23), Categories = [new() { Name = "Other" }] });
        var decemberPeriod = SpendingPeriod.For(subscriptions.Profile, dec);
        var nextBill = new PaymentPlan { Name = "ChatGPT", AmountChf = 19.40m, FirstDueDate = dec.AddMonths(1).AddDays(9), RepeatMonths = 1 };
        check(!decemberPeriod.MonthlyBills(new() { Plans = [nextBill] }).Any(),
            "January's legacy subscription is absent from the December Home checklist");
        var behind = nextBill with { FirstDueDate = nov.AddMonths(-1).AddDays(9), SavedChf = 10m };
        var arrears = new PaymentBook { Plans = [behind] };
        check(decemberPeriod.MonthlyBills(arrears).Select(b => b.Due).SequenceEqual(
            new[] { nov.AddMonths(-1).AddDays(9), nov.AddDays(9), dec.AddDays(9) })
            && MonthlySpendingMoney.Build(subscriptions, [], arrears, [], dec).Bills == 48.20m,
            "older monthly plans carry unpaid instalments and deduct existing funding just once");
        check(!decemberPeriod.MonthlyBills(new() { Plans = [behind with { ArchivedFrom = nov }] }).Any(),
            "archived legacy bills do not reappear as arrears");
        var oldBill = nextBill with { FirstDueDate = nov.AddDays(9), PaidOccurrences = 2 };
        var paidBill = new PaymentRecord { PlanId = oldBill.Id, DueDate = dec.AddDays(9), PaidDate = dec.AddDays(10), AmountChf = 19.40m };
        check(decemberPeriod.MonthlyBills(new() { Plans = [oldBill], History = [paidBill] }).Single().Receipt == paidBill,
            "a paid subscription shows its posted occurrence once without adding the next due instalment");
        var revolut = new FundAccount(Guid.NewGuid(), "Revolut", 0, false) { Spending = true };
        subscriptions.SaveFund(revolut);
        subscriptions.SaveItem(null, RecurringItemKind.FixedCost, nov, "ChatGpt Plus", 25);
        var subscription = subscriptions.Profile.Items.Single().Id;
        subscriptions.SetFixedCostPaid(subscription, nov, true, nov.AddDays(25));
        subscriptions.SaveItem(subscription, RecurringItemKind.FixedCost, dec, "ChatGpt Plus", 19.40m,
            expectedDay: 10, accountId: revolut.Id);
        var occurrences = SpendingPeriod.For(subscriptions.Profile, dec).FixedCosts(subscriptions.Profile).OrderBy(r => r.Month).ToArray();
        check(subscriptions.Profile.Items.Single().Id == subscription && occurrences.Length == 2
            && occurrences.All(r => r.Cost.ItemId == subscription)
            && occurrences[0].Month == nov && occurrences[0].Cost.Amount == 25 && occurrences[0].Cost.AccountId is null
            && occurrences[1].Month == dec && occurrences[1].Cost.Amount == 19.40m && occurrences[1].Cost.AccountId == revolut.Id,
            "changing a subscription's paying account and amount keeps one identity and two independent billing months");
        check(subscriptions.Profile.FixedCostStatuses.Single().Id == FixedCostStatus.Key(subscription, nov)
            && MonthlySpendingMoney.Build(subscriptions, [], new(), [], dec).FixedCosts == 44.40m,
            "the November paid status stays with November and each billing month counts once in the spending period");
        // Earlier app versions could mark the month paid without recording a posting day.
        var legacy = subscriptions.Profile with { FixedCostStatuses = [subscriptions.Profile.FixedCostStatuses.Single() with { PaidOn = null }] };
        var legacyStore = new FinanceProfileStore(Path.Combine(root, "month-only-subscription.json"), legacy);
        var worksheet = YearReport.Build(legacyStore, new(), [], dec.Year).Where(r => r.FixedCostId == subscription).ToArray();
        check(worksheet.Length == 1 && worksheet[0].Values[10] == 25 && worksheet[0].Paid![10] == true
            && worksheet[0].Values[11] == 19.40m && worksheet[0].Paid![11] == false
            && YearReport.MonthEnds(legacyStore, new(), [], dec.Year)[dec].Commitments == 19.40m
            && MonthlySpendingMoney.Build(legacy, [], new(), [], dec).FixedCosts == 19.40m,
            "a paid November cost with only a month stays in November when December introduces a dated Revolut charge");
        subscriptions.SaveFixedCostMonth(nov, [new(subscription, 0)]);
        var corrected = YearReport.Build(subscriptions, new(), [], dec.Year).Single(r => r.FixedCostId == subscription);
        check(corrected.Values[10] == null && corrected.Values[11] == 19.40m && corrected.SourceMonths![11] == dec
            && !subscriptions.IsFixedCostPaid(subscription, nov) && !MonthlyFixedCosts.Posted(subscriptions.Profile, null, nov, dec).Any()
            && MonthlySpendingMoney.Build(subscriptions, [], new(), [], dec).FixedCosts == 19.40m,
            "skipping a superseded paid estimate removes its bank posting and worksheet occurrence while keeping the Revolut schedule");
        subscriptions.SaveFixedCostMonth(nov, [new(subscription, null)]);
        check(MonthlyFixedCosts.ForMonth(subscriptions.Profile, nov).Single().Amount == 25 && !subscriptions.IsFixedCostPaid(subscription, nov),
            "the original monthly amount can be restored without claiming another payment");
        subscriptions.SetFixedCostPaid(subscription, nov, true, dec.AddDays(3));
        var calendar = subscriptions.Profile with { SpendingCycle = new() };
        check(SpendingPeriod.For(calendar, dec.AddDays(3)).FixedCosts(calendar).Sum(r => r.Cost.Amount) == 44.40m
            && new ExpensePeriodLedger(calendar).FixedCosts(nov, dec).Single(r => r.SourceMonth == nov).Period == dec,
            "a confirmed December bank date also governs a November charge in calendar-based Home and Year");
        subscriptions.SetFixedCostPaid(subscription, nov, true, nov.AddDays(20));
        subscriptions.SetFixedCostPaid(subscription, nov, true, nov.AddDays(20));
        var posted = MonthlyFixedCosts.Posted(subscriptions.Profile, null, nov, dec.AddDays(4)).ToArray();
        var afterDateEdit = YearReport.Build(subscriptions, new(), [], dec.Year).Single(r => r.FixedCostId == subscription);
        check(posted.Length == 1 && posted[0] == (nov.AddDays(20), 25m) && afterDateEdit.Values[10] == 25
            && afterDateEdit.Paid![10] == true && afterDateEdit.Values[11] == 19.40m && afterDateEdit.Paid![11] == false
            && MonthlySpendingMoney.Build(subscriptions, [], new(), [], dec.AddDays(3)).FixedCosts == 19.40m,
            "correcting the December posting of a November charge moves its single debit and updates Home and Year");
        var invalidDate = false;
        try { subscriptions.SetFixedCostPaid(subscription, nov, true, DateOnly.FromDateTime(DateTime.Today).AddDays(1)); }
        catch (ArgumentException) { invalidDate = true; }
        check(invalidDate && subscriptions.Profile.FixedCostStatuses.Single(s => s.ItemId == subscription).PaidOn == nov.AddDays(20),
            "a future payment date cannot replace the recorded bank date");
        subscriptions.SaveFixedCostMonth(nov, [new(subscription, 0)]);
        var removed = false;
        try { subscriptions.SetFixedCostPaid(subscription, nov, true, nov.AddDays(20)); }
        catch (ArgumentException) { removed = true; }
        check(removed && !subscriptions.IsFixedCostPaid(subscription, nov), "a removed occurrence cannot be marked paid by a stale checklist");
    }
}
