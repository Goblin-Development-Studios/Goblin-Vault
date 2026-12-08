using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class PaydayChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var folder = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "payday-check-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        try
        {
            var profile = new FinanceProfileStore(Path.Combine(folder, "profile.json"), new() { Categories = [new() { Name = "Food" }] });
            profile.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Salary", 1000, expectedDay: 25);
            var salary = profile.Profile.Items.Single().Id;
            var today = new DateOnly(2026, 10, 14);
            var bill = new PaymentPlan { Name = "Taxes", AmountChf = 1200, FirstDueDate = new(2027, 1, 30) };
            var afterPayday = PaydayPlanning.ForBill(bill, profile.Profile, today);
            check(afterPayday.Installments.Select(i => i.Date).SequenceEqual(new DateOnly[] { new(2026, 10, 25), new(2026, 11, 25), new(2026, 12, 25), new(2027, 1, 25) })
                && afterPayday.Installments.All(i => i.Amount == 300), "January 30 bill can use January 25 salary");
            check(PaydayPlanning.SetAsideThisMonth(new() { Plans = [bill] }, profile.Profile, today) == 300,
                "dashboard uses only this month's remaining payday contributions");
            check(PaydayPlanning.SetAsideThisMonth(new() { Plans = [bill] }, profile.Profile, new(2026, 10, 26)) == 0,
                "salary already received is not assumed to remain available for future saving");
            check(PaydayPlanning.SetAsideThisMonth(new() { Plans = [bill with { FirstDueDate = new(2026, 10, 30) }] }, profile.Profile, today) == 0,
                "bill due this month is not deducted again as future-bill saving");
            var beforePayday = PaydayPlanning.ForBill(bill with { FirstDueDate = new(2027, 1, 20) }, profile.Profile, today);
            check(beforePayday.Installments.Count == 3 && beforePayday.Installments.All(i => i.Amount == 400), "January 20 bill excludes January 25 salary");
            var monthOnly = PaydayPlanning.ForBill(bill with { FirstDueDate = new(2027, 1, 1), DueMonthOnly = true }, profile.Profile, today);
            check(monthOnly.Installments.Count == 3 && monthOnly.Installments.Last().Date == new DateOnly(2026, 12, 25), "month-only January bill is funded before January");
            check(PaydayPlanning.ForBill(bill with { FirstDueDate = new(2027, 1, 25) }, profile.Profile, today).Installments.Count == 3,
                "same-day salary is not assumed to arrive before a bill debit");
            check(PaydayPlanning.ForBill(bill with { FirstDueDate = new(2026, 10, 20) }, profile.Profile, today).NeedsNow,
                "bill before next payday needs existing funds, not a fictional future installment");
            var funded = PaydayPlanning.ForBill(bill with { SavedChf = 400 }, profile.Profile, today);
            check(funded.Remaining == 800 && funded.Installments.Sum(i => i.Amount) == 800, "already saved money is deducted once from payday plan");
            var pennies = PaydayPlanning.ForBill(bill with { AmountChf = 100.01m }, profile.Profile, today);
            check(pennies.Installments.Sum(i => i.Amount) == 100.01m && pennies.Installments.All(i => decimal.Round(i.Amount, 2) == i.Amount), "rounded installments sum exactly to the remaining cents");
            profile.SaveItem(salary, RecurringItemKind.Income, new(2027, 1, 1), "Salary", 2000, expectedDay: 23);
            var raised = PaydayPlanning.ForBill(bill, profile.Profile, today);
            check(raised.Installments.Take(3).All(i => i.Amount == 240) && raised.Installments.Last().Amount == 480
                && raised.Installments.Last().Date == new DateOnly(2027, 1, 23), "raise and new payday apply only from their effective month");
            check(profile.Profile.Items.Single().At(new(2026, 12, 1))!.ExpectedDay == 25, "older payday retained in income history");
            profile.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Side income", 100, expectedDay: 25);
            check(PaydayPlanning.ForBill(bill, profile.Profile, today).Installments.First().ExpectedIncome == 1100,
                "two incomes on the same date form one combined payday");
            check(PaydayPlanning.OnDay(new(2028, 2, 1), 31) == new DateOnly(2028, 2, 29)
                && PaydayPlanning.OnDay(new(2027, 2, 1), 31) == new DateOnly(2027, 2, 28), "expected day 31 clamps safely for short and leap months");
            var unknown = new FinanceProfile { Categories = profile.Profile.Categories };
            var fallback = PaydayPlanning.ForBill(bill with { DueMonthOnly = true, FirstDueDate = new(2027, 1, 1) }, unknown, today);
            check(!fallback.UsesPaydays && fallback.MonthlyAmount == 400, "undated income uses an explicit monthly estimate ending before the unknown due month");
            var before = JsonSerializer.Serialize(profile.Profile);
            try { profile.SaveItem(salary, RecurringItemKind.Income, today, "Bad day", 1000, expectedDay: 32); } catch (ArgumentException) { }
            check(JsonSerializer.Serialize(profile.Profile) == before, "invalid payday cannot overwrite saved profile");
            profile.EndItem(salary, new(2026, 12, 1));
            check(profile.ForMonth(new(2026, 11, 1)).Income == 1100 && profile.ForMonth(new(2027, 1, 1)).Income == 100,
                "ending income preserves past amounts and cancels later scheduled raises");
            profile.SaveItem(null, RecurringItemKind.FixedCost, new(2026, 1, 1), "Rent", 500, expectedDay: 1);
            var rent = profile.Profile.Items.Single(i => i.Kind == RecurringItemKind.FixedCost).Id;
            profile.SetFixedCostPaid(rent, today, true); profile.SetFixedCostPaid(rent, today, true);
            check(profile.Profile.FixedCostStatuses.Count == 1 && profile.IsFixedCostPaid(rent, today)
                && !profile.IsFixedCostPaid(rent, new(2026, 11, 1)), "paid checklist is idempotent and belongs only to its own month");
            check(profile.ForMonth(today).FixedCosts == 500, "marking paid does not remove or duplicate the fixed cost");
            var report = YearReport.Build(profile, new(), [], 2026);
            check(report.Single(r => r.Label == "Rent").Paid![9] == true && report.Single(r => r.Label == "Rent").Paid![10] == false
                && report.Single(r => r.Label == "Fixed costs still unpaid").Values[9] == 0, "year cells and unpaid subtotal reflect monthly paid status");
            profile = new FinanceProfileStore(Path.Combine(folder, "profile.json"), unknown);
            check(profile.IsFixedCostPaid(rent, today) && profile.Profile.Items.Single(i => i.Id == rent).At(today)!.ExpectedDay == 1,
                "paid statuses and expected days survive restart");
            var remote = new FakeProfileRemote();
            var sync = new ProfileSyncEngine(profile, Path.Combine(folder, "sync.json"));
            check(await sync.SyncAsync("payday-account", remote) && remote.Profile!.FixedCostStatuses.Single().Paid,
                "paid checklist is included in Firebase profile payload");
            var copy = JsonSerializer.Deserialize<FinanceProfile>(JsonSerializer.Serialize(remote.Profile))!;
            check(copy.Items.Single(i => i.Id == salary).At(today)!.ExpectedDay == 25, "expected salary date survives cloud serialization");
            var baseline = JsonSerializer.SerializeToNode(profile.Profile)!;
            profile.SetFixedCostPaid(rent, new(2026, 11, 1), true);
            var local = JsonSerializer.SerializeToNode(profile.Profile)!;
            profile.ReplaceFromCloud(copy); profile.SetFixedCostPaid(rent, new(2026, 12, 1), true);
            var merged = AccountMerge.Merge(baseline, local, JsonSerializer.SerializeToNode(profile.Profile))!.Deserialize<FinanceProfile>()!;
            check(merged.FixedCostStatuses.Count(s => s.Paid) == 3, "different months checked on different devices merge independently");
            profile.SetFixedCostPaid(rent, today, false);
            check(!profile.IsFixedCostPaid(rent, today) && profile.ForMonth(today).FixedCosts == 500, "undo paid status leaves the fixed-cost amount intact");
            var paymentStore = new PaymentPlanService(Path.Combine(folder, "payments.json"));
            var monthBill = bill with { DueMonthOnly = true, FirstDueDate = new(2027, 1, 1), RepeatMonths = 12 };
            paymentStore.Save(monthBill); paymentStore.Pay(monthBill.Id, monthBill.NextDueDate, today);
            paymentStore = new PaymentPlanService(Path.Combine(folder, "payments.json"));
            check(paymentStore.Book.History.Single().DueMonthOnly && paymentStore.Book.Plans.Single().NextDueDate == new DateOnly(2028, 1, 1),
                "month-only bill precision survives payment, recurrence and restart");
            var legacy = JsonSerializer.Deserialize<PaymentPlan>("{\"Name\":\"Existing\",\"FirstDueDate\":\"2027-01-20\"}")!;
            check(!legacy.DueMonthOnly && legacy.NextDueDate.Day == 20, "existing exact bill dates retain their meaning");
        }
        finally
        {
            var artifacts = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "artifacts")) + Path.DirectorySeparatorChar;
            if (!folder.StartsWith(artifacts, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test path");
            Directory.Delete(folder, true);
        }
    }
}
