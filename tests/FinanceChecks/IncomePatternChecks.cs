using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class IncomePatternChecks
{
    public static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var nov = new DateOnly(2026, 11, 1);
        var dec = nov.AddMonths(1);
        var jan = dec.AddMonths(1);
        var early = dec.AddDays(13);
        var salary = new RecurringItem { Kind = RecurringItemKind.Income, Revisions = [
            new() { Name = "Salary", AmountChf = 2000, FromMonth = nov }
        ] };
        var pay = new FinanceProfile {
            SpendingCycle = new(SalaryId: salary.Id) { Pattern = IncomePattern.Mixed }, Items = [salary],
            IncomeReceipts = [new(salary.Id, dec, "Salary", 4000, early), new(salary.Id, nov, "Salary", 2000, nov.AddDays(22))],
            IncomingPayments = [Earnings(early.AddDays(1), 500)]
        };
        var december = SpendingPeriod.For(pay, early.AddDays(-1));
        var january = SpendingPeriod.For(pay, early);
        var ledger = new ExpensePeriodLedger(pay, early);
        check(december.ReportMonth == dec && december.Start == nov.AddDays(22) && december.End == early.AddDays(-1)
            && january.ReportMonth == jan && january.Start == early && january.End == jan.AddDays(21),
            "blank payday keeps 23 November to 13 December separate from January starting 14 December");
        check(ledger.MonthForDueDate(early.AddDays(2)) == jan && ledger.MonthForDueDate(jan.AddDays(21)) == jan
            && ledger.MonthForDueDate(jan.AddDays(22)) == jan.AddMonths(1)
            && ledger.Income(dec, jan).Select(i => i.Period).SequenceEqual([dec, jan]),
            "December bills after early pay and upcoming payroll use the same inferred payday across New Year");
        check(PaydayPlanning.Income(pay, early.AddDays(1), jan.AddDays(25)).Single().Date == jan.AddDays(22) &&
            !PaydayPlanning.Income(pay with { Items = [salary with { Revisions = [salary.Revisions[0] with { ExpectedDay = 23 }] }] },
                early.AddDays(1), jan.AddDays(-1)).Any(),
            "a December salary paid on the 14th is not forecast again on the 23rd");
        Transaction[] expenses = [Purchase(early.AddDays(-1), 100), Purchase(early, 10), Purchase(early, 30)];
        var money = MonthlySpendingMoney.Build(pay, expenses, new(), [], early.AddDays(1));
        check(money.Left == 4460 && money.Received == 4000 && money.OneOffEarnings == 500 &&
            SpendingPeriod.For(pay, early.AddDays(1)).Start == early && ledger.MonthFor(expenses[0]) == dec &&
            expenses.Skip(1).All(t => ledger.MonthFor(t) == jan) &&
            MonthlySpendingMoney.Build(pay, expenses, new(), [], early.AddDays(-1)).Left == 1900,
            "already logged payday purchases follow the new period and a separate bonus counts once without restarting it");
        var earlyMonth = pay with { IncomeReceipts = [
            new(salary.Id, nov, "Salary", 2000, nov.AddDays(4)), new(salary.Id, dec, "Salary", 2000, dec.AddDays(19))
        ] };
        var delayed = SpendingPeriod.For(earlyMonth, dec.AddDays(19));
        check(delayed.ReportMonth == dec && delayed.End == jan.AddDays(3),
            "late posting for an early-month salary does not skip a month");
        var explicitDay = earlyMonth with { Items = [salary with { Revisions = [salary.Revisions[0] with { ExpectedDay = 23 }] }] };
        check(SpendingPeriod.For(explicitDay, dec.AddDays(19)).ReportMonth == jan &&
            SpendingPeriod.For(explicitDay, dec.AddDays(19)).End == jan.AddDays(21) &&
            SpendingPeriod.UsualPayday(pay, salary.Id, nov.AddMonths(-1)) == null,
            "an explicit schedule wins and future receipts cannot set past expectations");
        var file = Path.Combine(root, "irregular.json");
        var first = new DateOnly(2025, 2, 1);
        var next = first.AddMonths(1);
        var store = new FinanceProfileStore(file, new() {
            Categories = [new() { Name = "Other" }],
            MainAccount = new("Main", 100, first), FundAccounts = [new(Guid.NewGuid(), "Savings", 600, false)]
        });
        var irregular = SpendingCycleSettings.ForIncome(IncomePattern.Irregular);
        store.SaveSpendingCycle(irregular);
        var shift = Earnings(first, 70);
        store.SaveMoneyIn(shift, null);
        store.SaveMoneyIn(Earnings(first.AddDays(12), 45), null);
        store.SaveMoneyIn(new(Guid.NewGuid(), null, first.AddDays(14), 5, MoneyInKind.Gift, ""), null);
        store.SaveMoneyIn(Earnings(first.AddDays(12), 60) with { AccountId = store.Profile.FundAccounts[0].Id }, null);
        var restored = new FinanceProfileStore(file, new());
        var p = restored.Profile;
        Transaction[] studentExpenses = [Purchase(first.AddDays(2), 30), Purchase(next.AddDays(3), 15)];
        var (student, points) = MonthlySpendingMoney.WithHistory(p, studentExpenses, new(), [], next.AddDays(-1));
        check(p.SpendingCycle == irregular && p.Items.Count == 0 && student.OpeningCredit == 100 && student.OneOffEarnings == 115 &&
            student.Received == 0 && student.MoneyIn == 120 && student.Left == 190 && points[^1].Left == 190 && points[0].Left == 170,
            "irregular pay persists, adds multiple shifts once and keeps savings out of spendable funds");
        var empty = MonthlySpendingMoney.Build(p, studentExpenses, new(), [], next.AddDays(5));
        check(empty.OpeningCredit == 190 && empty.Left == 175 && empty.MoneyIn == 0 && empty.Received == 0 &&
            MainAccountStatement.Build(p, studentExpenses, new(), [], next.AddDays(5))?.Balance == 175 &&
            !SpendingPeriod.For(p, next).AwaitingFirstSalary && !PaydayPlanning.Income(p, first, next.AddYears(1)).Any(),
            "a month without earnings starts with the actual remaining cash and no projected wage");
        var report = YearReport.Build(restored, new(), studentExpenses, first.Year);
        var monthEnds = YearReport.MonthEnds(restored, new(), studentExpenses, first.Year);
        check(report.Single(r => r.Label == "Earnings").Total == 115 && report.Single(r => r.Label == "Money received").Total == 5 &&
            report.Single(r => r.Label == "Total income").Total == 120 &&
            monthEnds[next].Income == 0 && monthEnds[next].ConfirmedRemaining == 175 && monthEnds[first].ConfirmedRemaining == 190 &&
            ActivityLedger.Events(p, studentExpenses, new(), [], first, next).Count(e => e.Receipt?.IsEarnings == true) == 3,
            "reports separate earnings and gifts without recording carryover as new income");
        var withdrawal = p with { FundTransfers = [new(Guid.NewGuid(), p.FundAccounts.Single().Id, null, 30, next.AddDays(4), false, null)] };
        check(MonthlySpendingMoney.Build(withdrawal, studentExpenses, new(), [], next.AddDays(3)).Left == 175 &&
            MonthlySpendingMoney.Build(withdrawal, studentExpenses, new(), [], next.AddDays(4)) is { Left: 205, Transfers: -30, MoneyIn: 0 },
            "a transfer from savings becomes spendable on arrival without becoming income");
        var snapshot = p with { MainAccount = new("Main", 185, first.AddDays(12)) { IsClosingBalance = true } };
        check(MonthlySpendingMoney.Build(snapshot, studentExpenses, new(), [], next.AddDays(-1)).Left == 190,
            "a statement already including that day's wages and earlier spending is not counted twice");
        foreach (var pattern in Enum.GetValues<IncomePattern>())
        {
            var rule = SpendingCycleSettings.ForIncome(pattern);
            check(rule.Pattern == pattern && rule.StartDay == 1 && !rule.SalaryId.HasValue &&
                rule.IncludeMainBalance == (pattern is IncomePattern.None or IncomePattern.Irregular or IncomePattern.WeeklyOrFortnightly),
                $"income preset {pattern} starts with no imaginary deposits");
        }
        var existing = p with { SpendingCycle = new() };
        check(MonthlySpendingMoney.Build(existing, studentExpenses, new(), [], next.AddDays(5)).Left == -15 &&
            MonthlySpendingMoney.Build(p with { MainAccount = new("Main", -20, first) }, [], new(), [], first).Left == 50,
            "existing defaults keep capital separate and an overdraft still counts once");
        restored.SaveSpendingCycle(new(), next);
        check(restored.Profile.CycleOn(first) == irregular && !restored.Profile.CycleOn(next).IncludeMainBalance &&
            MonthlySpendingMoney.Build(restored.Profile, studentExpenses, new(), [], first).Left == 170,
            "changing income setup preserves earlier periods");
        throws(() => store.SaveMoneyIn(shift with { Kind = MoneyInKind.Repayment }, shift),
            "a repayment cannot also be marked as earnings");
    }

    private static IncomingPayment Earnings(DateOnly date, decimal amount) =>
        new(Guid.NewGuid(), null, date, amount, MoneyInKind.Other, "") { IsEarnings = true };

    private static Transaction Purchase(DateOnly date, decimal amount) =>
        new() { Date = date, AmountChf = amount, ReviewStatus = ReviewStatus.Approved };
}
