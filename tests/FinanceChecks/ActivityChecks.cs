using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class ActivityChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var day = new DateOnly(2026, 11, 23);
        var dec = new DateOnly(2026, 12, 1);
        var other = new FundAccount(Guid.NewGuid(), "Reserve", 500, false);
        var snacks = new Category { Id = Guid.NewGuid(), Name = "Snacks" };
        var home = new Category { Id = Guid.NewGuid(), Name = "Home" };
        var transfer = new FundTransfer(Guid.NewGuid(), null, other.Id, 100, day, true, null);
        var phone = new RecurringItem { Kind = RecurringItemKind.FixedCost, Revisions = [
            new() { FromMonth = day.AddDays(-22), Name = "Phone", ExpectedDay = 31, AmountChf = 28.95m, BillsPreviousMonth = true }] };
        var invoice = new FixedCostStatus { ItemId = phone.Id, Id = FixedCostStatus.Key(phone.Id, dec), Month = dec,
            Paid = true, PaidOn = dec.AddDays(4) };
        var profile = new FinanceProfile {
            SpendingCycle = new(23), MainAccount = new("Main", 0, day), FundAccounts = [other],
            FundTransfers = [transfer], Categories = [snacks, home], Items = [phone], FixedCostStatuses = [invoice],
            Budgets = [new(Guid.NewGuid(), null, dec, "Lunch", 50, [snacks.Id])],
            IncomingPayments = [new(Guid.NewGuid(), null, day.AddDays(2), 5, MoneyInKind.Repayment, "Refund")],
            IncomeReceipts = [new(Guid.NewGuid(), day.AddDays(-22), "Salary", 2000, day)]
        };
        var plan = new PaymentPlan { Name = "Tax", SetAsides = [new(Guid.NewGuid(), Guid.NewGuid(), null, other.Id, day, 30)] };
        var paid = new PaymentRecord { PlanId = plan.Id, PaidDate = day.AddDays(1), DueDate = dec, Name = "Tax",
            AmountChf = 85, FromSavingsChf = 30, Reserve = new(other.Id) };
        var book = new PaymentBook { Plans = [plan], History = [paid] };
        var receipt = new Transaction { Merchant = "Denner", Date = day, AmountChf = 12, ReviewStatus = ReviewStatus.Approved, Items = [
            new() { ProductName = "High Prot Choc 500ml", AmountChf = 2, CategoryId = snacks.Id, CategoryName = snacks.Name },
            new() { ProductName = "Lamp", AmountChf = 10, CategoryId = home.Id, CategoryName = home.Name }] };
        Transaction[] expenses = [
            receipt, new() { Date = day, AmountChf = 130, ReviewStatus = ReviewStatus.Pending },
            new() { Date = day.AddDays(1), AmountChf = 85, Id = paid.Id, IsPlannedPayment = true, ReviewStatus = ReviewStatus.Approved },
            new() { Date = day.AddDays(2), AmountChf = 3, Merchant = "Coffee", AccountId = other.Id,
                ReviewStatus = ReviewStatus.Approved, OriginalSourceRef = "recurring-expense/example" },
            new() { Date = dec.AddMonths(2), AmountChf = 200, ReviewStatus = ReviewStatus.Approved }
        ];
        var through = dec.AddDays(9);
        var range = new ActivityRange();
        var open = range.Resolve(profile, through);
        var back = range.Move(open, through, -1);
        var prior = back.Resolve(profile, through);
        check(open.Start == day && open.ReportMonth == dec && prior.End == day.AddDays(-1)
            && back.Move(prior, through, 1).Resolve(profile, through) == open,
            "Activity moves between spending periods without skipping or duplicating the payday");
        var calendar = new ActivityRange(Calendar: true).Resolve(profile, through);
        check(calendar.Start == dec && calendar.End == dec.AddDays(30),
            "the calendar month is independent of the configured payday");
        var linked = profile with { SpendingCycle = new(SalaryId: profile.IncomeReceipts.Single().ItemId) };
        var firstSalary = range.Resolve(linked, through);
        var before = range.Move(firstSalary, through, -1).Resolve(linked, through);
        check(before.End == day.AddDays(-1) && range.Move(before, through, 1).Resolve(linked, through).Start == day,
            "a first confirmed salary splits the preceding calendar dates without overlapping them");
        var late = dec.AddDays(26);
        check(range.Move(before, late, 1).Resolve(linked, late) == SpendingPeriod.For(linked, late),
            "navigating forward reaches the full open period when payday is late");
        var events = ActivityLedger.Events(profile, expenses, book, [], DateOnly.MinValue, through).ToArray();
        var index = ActivityLedger.Index(profile, events);
        var all = new ActivityFilter().Apply(index).ToArray();
        check(events.Length == 8 && all.Sum(m => m.Change) == 1876.05m && all[0].Row.Entry.Invoice == invoice,
            "Activity includes confirmed income, reimbursements and paid costs once, without drafts or future charges");
        check(all.Count(m => m.Row.Entry.Kind == MovementKind.Bill) == 1 &&
            all.Single(m => m.Row.Entry.Kind == MovementKind.Bill).Change == -85,
            "a paid bill with a generated expense is one event");
        var main = new ActivityFilter { Account = Guid.Empty }.Apply(index).ToArray();
        var reserve = new ActivityFilter { Account = other.Id }.Apply(index).ToArray();
        check(main.Single(m => m.Row.Entry.Kind == MovementKind.Bill).Change == -55 &&
            reserve.Single(m => m.Row.Entry.Kind == MovementKind.Bill).Change == -30 &&
            reserve.Sum(m => m.Change) + main.Sum(m => m.Change) == all.Sum(m => m.Change),
            "account filters show only that account’s portion of a split bill");
        check(all.Single(m => m.Row.Entry.Kind == MovementKind.Transfer).Change == 0 &&
            all.Single(m => m.Row.Entry.Kind == MovementKind.Reserve).Change == 0 &&
            reserve.Single(m => m.Row.Entry.Kind == MovementKind.Transfer).Change == 100,
            "an internal transfer is visible but only changes cash flow inside one account");
        var advanced = new ActivityFilter { Budget = "Lunch", Shop = "denner", Product = "High Prot Choc 500ml",
            Group = "Protein shake", Category = "Snacks", Search = "choc lunch", From = day, Until = day };
        check(advanced.Apply(index).Single().Change == -12 && !(advanced with { Product = "Lamp" }).Apply(index).Any(),
            "product, budget and group filters use one receipt line and its salary month, retaining the bank amount");
        var query = new ActivityFilter { Kinds = new HashSet<MovementKind> { MovementKind.Recurring, MovementKind.Received },
            From = day.AddDays(2), Until = day.AddDays(2), Minimum = 3, Maximum = 5 };
        check(query.Apply(index).Count() == 2 && (query with { Minimum = 4 }).Apply(index).Single().Change == 5,
            "types combine with inclusive date and absolute amount bounds");
        var points = ActivityLedger.DailyChanges(all);
        check(points.Length == 4 && points[0] == (day, 1988m) && points[^1] == (dec.AddDays(4), 1876.05m)
            && ActivityLedger.DailyChanges(query.Apply(index)).Single().Change == 2, "the cash-flow chart follows all filtered dates before paging");
        var spending = MonthlySpendingMoney.SpendingHistory(profile, expenses, book, [], through);
        check(spending[0].Date == day && spending[^1] == (through, MonthlySpendingMoney.Build(profile, expenses, book, [], through).Left)
            && spending[^1].Left - spending[0].Left == 5m,
            "Activity matches Home from payday through today, counting reimbursements and reserving paid bills once");
        var example = new FinanceProfile { SpendingCycle = new(23), IncomeReceipts = [new(Guid.NewGuid(), day.AddDays(-22), "Salary", 100, day)] };
        Transaction[] purchases = [
            new() { Date = day.AddYears(-1), AmountChf = 21039.93m, ReviewStatus = ReviewStatus.Approved },
            new() { Date = day.AddDays(1), AmountChf = 78, ReviewStatus = ReviewStatus.Approved }
        ];
        var history = MonthlySpendingMoney.SpendingHistory(example, purchases, new(), [], through);
        check(history[0] == (day, 100m) && history[1] == (day.AddDays(1), 22m) && history[^1] == (through, 22m),
            "a previous year’s spending does not replace the current period’s 22 remaining");
        check(history.Length == through.DayNumber - day.DayNumber + 1 && history.Skip(1).All(p => p.Left == 22m),
            "days without movements keep the last available amount");
        check(MonthlySpendingMoney.SpendingHistory(new(), [], new(), [], dec).Single() == (dec, 0m),
            "a new period without transactions still has a valid spending point");
        var snapshots = profile with { MainAccount = new("Main", 1988, day) { IsClosingBalance = true } };
        check(AccountActivity.Lines(snapshots, null, through, expenses, book, [])[0].Balance == 1988
            && AccountActivity.Lines(snapshots, null, through, expenses, book, [])[1].Entry.Change == -55
            && ActivityLedger.Events(snapshots, expenses, book, [], DateOnly.MinValue, through).Any(e => e.Purchase == receipt),
            "booked history remains searchable before a statement without reapplying it to that account");
    }
}
