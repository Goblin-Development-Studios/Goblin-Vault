using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class MainAccountChecks
{
    public static void Run(Action<bool, string> check)
    {
        DateOnly Dec(int day) => new(2026, 12, day);
        DateOnly Jan(int day) => new(2027, 1, day);
        var salary = new RecurringItem { Kind = RecurringItemKind.Income,
            Revisions = [new() { FromMonth = Dec(1), Name = "Salary", AmountChf = 1000, ExpectedDay = 23 }] };
        var rent = new RecurringItem { Kind = RecurringItemKind.FixedCost,
            Revisions = [new() { FromMonth = Dec(1), Name = "Rent", AmountChf = 400, ExpectedDay = 2 }] };
        var profile = new FinanceProfile { MainAccount = new("Checking", -10, Dec(20)), Items = [salary, rent],
            IncomeReceipts = [new(salary.Id, Dec(1), "Salary", 1000, Dec(23)), new(salary.Id, Jan(1), "Salary", 750, Jan(23))],
            IncomeOverrides = [new() { Id = MonthlyIncomeOverride.Key(salary.Id, Jan(1)), ItemId = salary.Id, Month = Jan(1), AmountChf = 750 }],
            FixedCostOverrides = [new() { Id = MonthlyFixedCostOverride.Key(rent.Id, Jan(1)), ItemId = rent.Id, Month = Jan(1), AmountChf = 420 }],
            FixedCostStatuses = [new() { Id = FixedCostStatus.Key(rent.Id, Jan(1)), ItemId = rent.Id, Month = Jan(1), Paid = true, PaidOn = Jan(7) }] };
        var bill = new PaymentRecord { PaidDate = Dec(25), AmountChf = 125, FromSavingsChf = 100 };
        var books = new PaymentBook { History = [bill], Plans = [new() { AmountChf = 250, FirstDueDate = Jan(12) }] };
        var expenses = new Transaction[] {
            new() { Date = Dec(19), AmountChf = 999, ReviewStatus = ReviewStatus.Approved },
            new() { Date = Dec(20), AmountChf = 4, ReviewStatus = ReviewStatus.Approved },
            new() { Date = Dec(1), DateIsMonthOnly = true, AmountChf = 10, ReviewStatus = ReviewStatus.Approved },
            new() { Id = bill.Id, Date = Dec(25), AmountChf = 125, ReviewStatus = ReviewStatus.Approved },
            new() { Date = Jan(4), AmountChf = 80, ReviewStatus = ReviewStatus.Pending } };
        var moves = new SavingsGoalMovement[] { new() { Date = Dec(26), AmountChf = 15 },
            new() { Date = Dec(26), AmountChf = 4, TransactionId = expenses[1].Id },
            new() { Date = Jan(5), AmountChf = -5 } };
        var fundA = Guid.NewGuid(); var fundB = Guid.NewGuid();
        profile = profile with { FundTransfers = [
            new(Guid.NewGuid(), null, fundA, 20, new(2026, 10, 31), true, null),
            new(Guid.NewGuid(), fundA, null, 7, Jan(3), false, null),
            new(Guid.NewGuid(), fundA, fundB, 300, Jan(1), false, null)] };
        MainAccountStatement? At(DateOnly date) => MainAccountStatement.Build(profile, expenses, books, moves, date);
        check(At(Dec(19)) is null && At(Dec(20))?.Balance == -14, "start-of-day overdraft includes the opening day and excludes earlier entries");
        check(At(Dec(22))?.Income == 0 && At(Dec(23))?.Income == 1000, "confirmed salary enters the main account on its deposit date");
        check(At(Dec(30)) == new MainAccountStatement(-10, 1000, 129, 15), "paid bill and matching expense count once; linked savings are not a second transfer");
        check(At(Dec(31)) == new MainAccountStatement(-10, 1000, 139, 35), "month-only spending and the standing order post at calendar month-end");
        check(At(Jan(1)) == new MainAccountStatement(816, 0, 0, 0), "December surplus rolls forward intact into January");
        check(At(Jan(6)) == new MainAccountStatement(816, 0, 0, -12), "return transfers and withdrawals reach checking; unpaid bills, draft expenses and internal transfers have no impact");
        check(At(Jan(7))?.Spending == 420 && At(Jan(22))?.Balance == 408 && At(Jan(23))?.Balance == 1158,
            "the paid date and both monthly overrides affect the running balance");
        check(At(new(2027, 2, 1))?.CarriedIn == 1138, "new month starts at the previous closing balance including its transfers");
        var monthEnd = profile with { Items = [salary with { Revisions = [salary.Revisions[0] with { ExpectedDay = null }] }] };
        check(MainAccountStatement.Build(monthEnd, [], new(), [], new(2027, 2, 28))?.Income == 0 &&
            MainAccountStatement.Build(profile, [], new(), [], new(2027, 2, 28))?.Income == 0,
            "both scheduled and undated income wait for a confirmed deposit even at month-end");
        var overdraft = new FinanceProfile { MainAccount = new("Checking", -123, Dec(1)) };
        check(MainAccountStatement.Build(overdraft, [], new(), [], Jan(5))?.Balance == -123, "negative balances also carry forward");
        check(MainAccountStatement.Build(new(), expenses, books, moves, Jan(5)) is null, "legacy profiles have no invented main account balance");
    }
}
