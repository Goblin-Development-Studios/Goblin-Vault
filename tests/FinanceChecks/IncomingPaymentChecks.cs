using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class IncomingPaymentChecks
{
    public static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var first = new DateOnly(2025, 12, 1);
        var payday = first.AddDays(2);
        var dining = new Category { Name = "Dining out" };
        var savings = new FundAccount(Guid.NewGuid(), "Savings", 850, false);
        var initial = new FinanceProfile { Categories = [dining], FundAccounts = [savings] };
        var sample = initial with { MainAccount = new("Main", 0, first), FundAccounts = [savings with { OpeningBalance = 3050 }],
            FundTransfers = [new(Guid.NewGuid(), null, savings.Id, 800, payday, false, null)] };
        var negativeMain = MainAccountStatement.Build(sample, [], new(), [], payday)!.Balance;
        check(negativeMain == -800 && FundBalances.Value(sample, sample.FundAccounts.Single(), payday, []) == 3850
            && negativeMain + FundBalances.Value(sample, sample.FundAccounts.Single(), payday, []) == 3050,
            "CHF 800 moved to savings can leave main at minus 800 while total capital remains 3050");
        var path = Path.Combine(root, "incoming-payments.json");
        var store = new FinanceProfileStore(path, initial);
        var dinner = new Transaction { Date = payday, AmountChf = 100, Category = dining, ReviewStatus = ReviewStatus.Approved };
        Transaction[] expenses = [dinner];
        MainAccountStatement? Bank(DateOnly date) => MainAccountStatement.Build(store.Profile, expenses, new(), [], date);
        decimal Savings(DateOnly date) => FundBalances.Value(store.Profile, store.Profile.FundAccounts.Single(), date, expenses);
        MonthlySpendingMoney Money(DateOnly date) => MonthlySpendingMoney.Build(store.Profile, expenses, new(), [], date);

        store.SaveItem(null, RecurringItemKind.Income, first, "Salary", 2605.80m, expectedDay: 2);
        var salary = store.Profile.Items.Single().Id;
        check(Bank(payday) == null && Savings(payday) == 850 && Money(payday).Left == -100,
            "without a tracked main balance, everyday spending is recorded independently of savings and expected salary");
        store.SetMainAccount(new("Main", 45, payday));
        var transfer = new FundTransfer(Guid.NewGuid(), null, savings.Id, 800, payday, true, null);
        store.SaveTransfer(transfer);
        store.ArchiveTransfer(transfer.Id, payday);
        check(Bank(payday)!.Balance == -855 && Savings(payday) == 1650 && Money(payday).Left == -900,
            "archiving on payday retains the booked transfer on both sides");
        store.SetIncomeReceipt(salary, first, null, 2200, payday);
        check(Bank(payday)!.Balance == 1345 && Money(payday).Left == 1300 && Bank(payday)!.Balance + Savings(payday) == 2995,
            "confirmed actual salary replaces the expectation and internal transfers conserve capital");
        store.DeleteTransfer(transfer.Id);
        check(Bank(payday)!.Balance == 2145 && Savings(payday) == 850 && Money(payday).Left == 2100 &&
            new FinanceProfileStore(path, initial).Profile.FundTransfers.Count == 0,
            "deleting the archived schedule reverses both balances and the period reservation, and survives restart");

        var repayment = new IncomingPayment(Guid.NewGuid(), null, payday, 50, MoneyInKind.Repayment, "TWINT dinner", dinner.Id);
        store.SaveMoneyIn(repayment, null);
        var budget = new PeriodBudget(Guid.NewGuid(), null, first, "Dining", 200, [dining.Id]);
        var usage = new PeriodBudgets(SpendingPeriod.For(store.Profile, payday), Money(payday), store.Profile, expenses, [], payday).Usage([budget]).Single();
        check(dinner.AmountChf == 100 && Money(payday).Left == 2150 && Bank(payday)!.Balance == 2195 && usage.Spent == 50,
            "a CHF 50 TWINT repayment on a CHF 100 dinner leaves a CHF 100 receipt and CHF 50 of budget used");
        throws(() => store.SaveMoneyIn(repayment, null), "a repeated create cannot duplicate a one-off payment");
        var gift = new IncomingPayment(Guid.NewGuid(), savings.Id, payday, 100, MoneyInKind.Gift, "Birthday");
        store.SaveMoneyIn(gift, null);
        check(Savings(payday) == 950 && Money(payday).Left == 2150 && Money(payday).Received == 2200,
            "a gift to savings increases savings without funding the spending period or confirming salary");
        var revised = gift with { Amount = 60, AccountId = null };
        store.SaveMoneyIn(revised, gift);
        check(Savings(payday) == 850 && Bank(payday)!.Balance == 2255 && Money(payday).Left == 2210,
            "correcting an incoming payment moves the credit exactly once");
        check(YearReport.MonthEnds(store, new(), expenses, 2025)[first].Remaining == 2210 &&
            YearReport.Build(store, new(), expenses, 2025).Single(r => r.Label == "Money received").Total == 110,
            "Year includes incoming money on its bank date and preserves gross expenses");
        throws(() => store.DeleteMoneyIn(gift), "a stale delete cannot remove someone else's edit");
        store.DeleteMoneyIn(revised);
        store.SetIncomeReceipt(salary, first, store.Profile.IncomeReceipts.Single(), null, default);
        store.SetMainAccount(new("Main", 2195, payday) { IsClosingBalance = true });
        store.SetIncomeReceipt(salary, first, null, 2200, payday);
        check(Bank(payday)!.Balance == 2195 && Bank(payday.AddDays(1))!.Balance == 2195 && Money(payday).Left == 2150,
            "a closing statement already containing salary and dinner is not credited a second time on late confirmation");
        store.SaveMoneyIn(gift with { AccountId = null, Date = payday.AddDays(1) }, null);
        check(Bank(payday)!.Balance == 2195 && Bank(payday.AddDays(1))!.Balance == 2295,
            "a closing statement includes only postings through its date and later credits update the balance");
        store.SetMainAccount(new("Main", 45, payday) { IsClosingBalance = true });
        check(Money(payday).OpeningOverdraft == 0 && Money(payday).Left == 2150,
            "a small mid-period bank statement cannot manufacture a starting overdraft from an incomplete transaction history");
        store.SetMainAccount(new("Main", -75, first.AddDays(-1)) { IsClosingBalance = true });
        check(Money(payday).OpeningOverdraft == 75 && Money(payday).Left == 2075,
            "a statement covering the real start of the period carries in its known overdraft once");
        store.SaveFund(savings with { ClosingDate = payday }, transfer);
        check(Savings(payday) == 850 && Savings(payday.AddMonths(1)) == 1650,
            "reconciled savings excludes transfers already in the statement and posts the next scheduled occurrence");

        var cipher = new TreeVault(new byte[32], "fixture");
        var wire = cipher.Create(new JsonObject { ["v1"] = new JsonObject { ["financeProfile"] = JsonSerializer.SerializeToNode(store.Profile) } });
        var restored = cipher.ReadFull(wire)["v1"]!["financeProfile"]!.Deserialize<FinanceProfile>()!;
        FinanceProfileStore.Validate(restored);
        check(!wire.ToString().Contains("TWINT dinner") && restored.IncomingPayments.SequenceEqual(store.Profile.IncomingPayments) &&
            restored.MainAccount!.IsClosingBalance && restored.FundAccounts.Single().ClosingDate == payday,
            "encrypted sync round-trips the dated account balances and itemized one-off payments");

        var gifts = new Category { Name = "Gifts" };
        var tracker = new FinanceProfileStore(Path.Combine(root, "shared-purchase.json"), initial with { Categories = [dining, gifts] });
        var meal = new Transaction { Date = payday, AmountChf = 61, Category = dining, ReviewStatus = ReviewStatus.Approved,
            Items = [new() { ProductName = "Meals", AmountChf = 45.75m, CategoryId = dining.Id },
                     new() { ProductName = "Gift meal", AmountChf = 15.25m, CategoryId = gifts.Id }] };
        var a = new OwedShare(Guid.NewGuid(), "Person A", "Lunch", 15.25m, meal.Id);
        var b = a with { Id = Guid.NewGuid(), Person = "Person B" };
        tracker.SaveShare(a, null); tracker.SaveShare(b, null);
        check(MonthlySpendingMoney.Build(tracker.Profile, [meal], new(), [], payday).Left == -61,
            "expected payments do not count as cash");
        var partial = repayment with { ExpenseId = meal.Id, Amount = 13, ShareId = a.Id, RepaymentCategoryId = dining.Id };
        tracker.SaveMoneyIn(partial, null);
        var spending = new PeriodBudgets(SpendingPeriod.For(tracker.Profile, payday),
            MonthlySpendingMoney.Build(tracker.Profile, [meal], new(), [], payday), tracker.Profile, [meal], [], payday);
        check(a.Remaining(tracker.Profile) == 2.25m && b.Remaining(tracker.Profile) == 15.25m &&
            spending.Charges.Single(c => c.Category == gifts.Id).Purchase.Amount == 15.25m &&
            spending.Charges.Single(c => c.Category == dining.Id).Purchase.Amount == 32.75m, "repayment reduces one person's share and the selected budget category");
        var second = partial with { Id = Guid.NewGuid(), Amount = 2.25m };
        tracker.SaveMoneyIn(second, null);
        check(a.Remaining(tracker.Profile) == 0, "multiple repayments settle one share");
        tracker.DeleteMoneyIn(second);
        check(a.Remaining(tracker.Profile) == 2.25m, "removing a mistaken repayment reopens the balance");
        var encrypted = cipher.Create(new JsonObject { ["v1"] = new JsonObject { ["financeProfile"] = JsonSerializer.SerializeToNode(tracker.Profile) } });
        var synced = cipher.ReadFull(encrypted)["v1"]!["financeProfile"]!.Deserialize<FinanceProfile>()!;
        check(!encrypted.ToString().Contains(a.Person) && synced.OwedShares.SequenceEqual(tracker.Profile.OwedShares) && a.Remaining(synced) == 2.25m,
            "names, shares and repayment links survive encrypted sync");
        tracker.DeleteShare(a);
        check(tracker.Profile.IncomingPayments.Single() == (partial with { ShareId = null }) && tracker.Profile.OwedShares.Single() == b,
            "removing a tracked share keeps the payment and original purchase link");
    }
}
