using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class RecurringExpenseChecks
{
    public static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var jan = new DateOnly(2028, 1, 31);
        var feb = jan.AddMonths(1);
        var category = new Category { Name = "Groceries" };
        var plan = new RecurringExpense { Id = Guid.NewGuid(), OriginalDate = jan, First = jan, Frequency = ExpenseFrequency.Monthly,
            CategoryId = category.Id, Merchant = "Corner shop", AmountChf = 5, Items = [new() { ProductName = "Coffee", AmountChf = 5 }] };
        check(plan.Dates(jan, jan.AddMonths(2)).SequenceEqual([jan, feb, new(2028, 3, 31)]), "monthly purchases keep their day after leap February");
        var daily = plan with { Frequency = ExpenseFrequency.Daily };
        var weekly = plan with { Frequency = ExpenseFrequency.Weekly };
        check(daily.Dates(feb, feb.AddDays(2)).Count() == 3 && weekly.Dates(jan.AddDays(1), jan.AddDays(14)).SequenceEqual([jan.AddDays(7), jan.AddDays(14)]),
            "daily and weekly purchases include only their scheduled dates");
        var ids = new HashSet<Guid> { plan.Id };
        check(plan.Next(ids) == feb && plan.Draft(feb, [category]) is { IsPlannedPayment: false, ReceiptId: null, Items.Count: 1 } draft
            && draft.Category == category && draft.Id == plan.ExpenseId(feb), "a recurring purchase starts an ordinary editable expense with a stable ID");

        var profile = new FinanceProfile { MainAccount = new("Bank", 100, jan) };
        var actual = new Transaction { Id = plan.ExpenseId(feb), Date = feb.AddDays(-1), AmountChf = 4.30m, ReviewStatus = ReviewStatus.Approved };
        MonthlySpendingMoney Budget(Transaction[] rows, RecurringExpense p) => MonthlySpendingMoney.Build(profile, rows, new(), [], feb, [p]);
        check(Budget([], plan) is { Everyday: 0, PlannedPurchases: 5 } && Budget([actual], plan) is { Everyday: 4.30m, PlannedPurchases: 0 },
            "the confirmed price replaces the estimate exactly once even when bought early");
        check(MainAccountStatement.Build(profile, [], new(), [], feb)!.Balance == 100
            && MainAccountStatement.Build(profile, [actual], new(), [], feb)!.Balance == 95.70m, "only the confirmed purchase changes Capital");
        var cycle = profile with { SpendingCycle = new(25) };
        check(MonthlySpendingMoney.Build(cycle, [], new(), [], feb, [daily]).PlannedPurchases == 29 * 5,
            "daily reserves use the configured spending period across calendar months");

        var path = Path.Combine(root, "recurring-expenses.json");
        var store = new RecurringExpenseStore(path);
        store.Change(null, plan);
        var basket = new[] { new ExpenseItem { ProductName = "coffee", AmountChf = 4.30m } };
        check(store.MatchPurchase(feb, "CORNER SHOP", basket, []) == plan && store.MatchPurchase(feb, "Corner shop", basket, [actual]) is null,
            "a normal expense fulfils the matching purchase at its actual price once");
        check(store.MatchPurchase(feb.AddDays(-1), plan.Merchant, basket, []) is null && store.MatchPurchase(feb, "Other shop", basket, []) is null
            && store.MatchPurchase(feb, plan.Merchant, [], []) is null, "different dates, shops and total-only receipts are not silently matched");
        var similar = plan with { Id = Guid.NewGuid() };
        store.Change(null, similar);
        check(store.MatchPurchase(feb, plan.Merchant, basket, []) is null, "ambiguous purchases keep their independent schedules");
        store.Change(similar, null);
        var skipped = plan with { SkippedThrough = feb };
        store.Change(plan, skipped);
        throws(() => store.Change(plan, null), "a stale schedule cannot discard a newer edit");
        var other = new RecurringExpenseStore(path);
        var saved = other.Plans.Single();
        check(saved.Next(ids) == jan.AddMonths(2) && Budget([], saved).PlannedPurchases == 0 && saved.ExpenseId(feb) == actual.Id,
            "skips persist across restart and both devices identify the same occurrence");
        var rescheduled = saved with { First = feb.AddDays(2), SkippedThrough = null };
        check(rescheduled.Next(ids) == feb.AddDays(2) && rescheduled.ExpenseId(rescheduled.First) != plan.Id,
            "rescheduling preserves the identity of the original logged expense");
        other.Change(saved, null);
        check(new RecurringExpenseStore(path).Plans.Count == 0 && Budget([actual], plan).Everyday == 4.30m,
            "stopping a schedule retains purchase history");
    }
}
