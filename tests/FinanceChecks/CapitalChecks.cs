using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class CapitalChecks
{
    public static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var first = new DateOnly(2025, 11, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var initial = new FinanceProfile { Categories = [new() { Name = "Other" }] };
        var path = Path.Combine(root, "capital.json");
        var store = new FinanceProfileStore(path, initial);
        var expenses = new List<Transaction>();
        var bills = new PaymentBook();
        var movements = new List<SavingsGoalMovement>();
        MonthlySpendingMoney Month(DateOnly when) => MonthlySpendingMoney.Build(store, expenses, bills, movements, when);
        store.SaveItem(null, RecurringItemKind.Income, first, "Salary", 100, expectedDay: 23);
        var income = store.Profile.Items.Single().Id;
        store.SaveItem(null, RecurringItemKind.FixedCost, first, "Rent", 50, expectedDay: 24);
        var rent = store.Profile.Items.Last().Id;
        var pay = first.AddDays(22);
        store.SetMainAccount(new("Bank", 2000, first));
        check(Month(pay).Left == -50, "expected pay and accumulated bank savings cannot be spent as this month's income");
        store.SetIncomeReceipt(income, first, null, 100, pay);
        check(Month(pay.AddDays(-1)).Left == -50 && Month(pay).Left == 50, "100 received less 50 rent leaves 50 on the date of receipt");
        store.SetFixedCostPaid(rent, first, true);
        check(Month(last).Left == 50 && MainAccountStatement.Build(store.Profile, expenses, bills, movements, last)!.Balance == 2050,
            "marking rent paid changes cash once and leaves monthly spending money at 50");
        check(Month(last.AddDays(1)).Left == -50, "a positive November close stays in Capital when December begins");

        store.SaveIncomeMonth(first, [new(income, 4545.95m)]);
        store.SetIncomeReceipt(income, first, store.Profile.IncomeReceipts.Single(), 4545.95m, pay);
        store.SaveItem(rent, RecurringItemKind.FixedCost, first, "Rent", 1210, expectedDay: 24);
        store.SaveItem(null, RecurringItemKind.FixedCost, first, "Other costs", 443.10m);
        store.SetMainAccount(new("Bank", -998, pay));
        expenses.Add(new Transaction { Date = pay, AmountChf = 343.28m, ReviewStatus = ReviewStatus.Approved });
        check(Month(last).OpeningOverdraft == 998 && Month(last).Left == 1551.57m &&
            MainAccountStatement.Build(store.Profile, expenses, bills, movements, last)!.Balance == 1994.67m,
            "November real spending money deducts the 998 overdraft, all fixed costs and logged purchases");
        expenses.Add(new Transaction { Date = first, AmountChf = 40, ReviewStatus = ReviewStatus.Approved });
        check(Month(last).OpeningOverdraft == 958 && Month(last).Left == 1551.57m,
            "spending already included in a mid-month opening bank balance is counted once");
        store.SetIncomeReceipt(income, first, store.Profile.IncomeReceipts.Single(), null, default);
        check(Month(last).Left == 1551.57m - 4545.95m && Month(last.AddDays(1)).OpeningOverdraft == 2551.28m,
            "undoing income removes the deposit and the next month's opening debt comes from posted cash");

        var loan = new PaymentRecord { Id = Guid.NewGuid(), PlanId = Guid.NewGuid(), Name = "Bill", DueDate = last, PaidDate = last, AmountChf = 60, FromSavingsChf = 25 };
        bills.History.Add(loan);
        expenses.Add(new Transaction { Id = loan.Id, Date = last, AmountChf = 60, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved });
        check(Month(last).Bills == 35 && Month(last).Everyday == 383.28m, "a paid bill and its matching expense reserve the unfunded portion once");
        store.SavePreferences(first, 20, 1000);
        var withoutContribution = Month(last).Left;
        movements.Add(new SavingsGoalMovement { AmountChf = 8, Date = last });
        check(Month(last).GoalSaving == 20 && Month(last).Left == withoutContribution, "saving part of an allocation does not deduct that portion twice");
        movements.Add(new SavingsGoalMovement { AmountChf = 22, Date = last });
        check(Month(last).GoalSaving == 30 && Month(last).Left == withoutContribution - 10, "saving above the allocation reduces available money by the actual excess");

        var fund = new FundAccount(Guid.NewGuid(), "Broker", 60, true);
        check(CapitalCategory.Resolve(store.Profile, fund.CategoryId, CapitalCategory.Investments) == CapitalCategory.Investments,
            "an existing investment account without an explicit category gets a usable group");
        var custom = store.SaveAccountCategory(null, "Long term");
        store.SetMainAccount(store.Profile.MainAccount! with { CategoryId = custom.Id, Appearance = new("Forest","Wallet") });
        store.SaveFund(fund with { CategoryId = custom.Id, Appearance = new("Amber","Bitcoin") },
            new(Guid.NewGuid(), null, fund.Id, 20, first, true, null));
        var unallocated = Month(last).Left;
        check(Month(last).Transfers == 20, "the month's scheduled transfer reserves spending money");
        store.SaveTransfer(new(Guid.NewGuid(), fund.Id, null, 30, last, false, null));
        check(Month(last).Transfers == 0 && Month(last).Left == unallocated + 20,
            "withdrawing more than this month's contribution cannot turn accumulated savings into new spending money");
        store.SaveAccountCategory(custom.Id, "Long-term savings");
        throws(() => store.SaveAccountCategory(null, "long-term SAVINGS"), "custom account categories have unique names");
        throws(() => store.SaveAccountCategory(null, "Investments"), "a custom category cannot shadow a default category");
        store.MarkGuideSeen();
        store = new(path, initial);
        check(store.Profile.SeenGettingStarted && store.Profile.AccountCategories.Single().Name == "Long-term savings" &&
            store.Profile.FundAccounts.Single().Appearance == new AccountAppearance("Amber","Bitcoin"),
            "onboarding, account icon, color and category survive reopening the app");
        var before = FundBalances.Balance(store.Profile, store.Profile.FundAccounts.Single(), last);
        store.DeleteAccountCategory(custom.Id);
        check(store.Profile.MainAccount!.CategoryId is null && store.Profile.FundAccounts.Single().CategoryId is null &&
            store.Profile.AccountCategories.Count == 0 && FundBalances.Balance(store.Profile, store.Profile.FundAccounts.Single(), last) == before,
            "removing an account category regroups its accounts and preserves all money and transfers");
    }
}
