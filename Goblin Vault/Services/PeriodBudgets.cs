using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record BudgetCharge(Guid? AccountId, Guid? Category, ProductPurchase Purchase, bool Planned);
public sealed record BudgetUsage(PeriodBudget Budget, decimal Funded, decimal Spent, decimal Upcoming)
{
    public decimal Remaining => Funded - Spent - Upcoming;
}

public sealed class PeriodBudgets
{
    public DateOnly Month { get; }
    private readonly decimal _left;
    public IReadOnlyList<BudgetCharge> Charges { get; }

    public PeriodBudgets(SpendingPeriod period, MonthlySpendingMoney money, FinanceProfile profile,
        IEnumerable<Transaction> transactions, IEnumerable<RecurringExpense> schedules, DateOnly today)
    {
        Month = period.ReportMonth;
        _left = money.Left;
        var charges = new List<BudgetCharge>();
        var repayments = profile.IncomingPayments.Where(p => p.ExpenseId.HasValue && p.Date >= period.Start && p.Date <= today)
            .ToLookup(p => p.ExpenseId!.Value);
        void Charge(Transaction transaction, bool planned)
        {
            var received = repayments[transaction.Id];
            var repayment = planned ? 0 : Math.Min(transaction.AmountChf, received.Sum(p => p.Amount));
            var groups = ProductSpending.Groups(transaction);
            var remainingGross = transaction.AmountChf;
            if (repayment > 0 && received.Any(p => p.RepaymentCategoryId.HasValue))
            {
                var targeted = received.Where(p => p.RepaymentCategoryId.HasValue)
                    .GroupBy(p => p.RepaymentCategoryId!.Value).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
                var net = new List<ProductPurchase>();
                foreach (var group in groups)
                {
                    var credit = 0m;
                    if (CategoryFor(profile, group) is Guid id && targeted.TryGetValue(id, out var available))
                    {
                        credit = Math.Min(group.Amount, available);
                        targeted[id] -= credit;
                    }
                    net.Add(group with { Amount = group.Amount - credit });
                    repayment -= credit;
                    remainingGross -= credit;
                }
                groups = net;
            }
            decimal gross = 0, allocated = 0;
            foreach (var purchase in groups)
            {
                var category = CategoryFor(profile, purchase);
                gross += purchase.Amount;
                var refundedThrough = repayment > 0 ? decimal.Round(gross / remainingGross * repayment, 2, MidpointRounding.AwayFromZero) : 0;
                charges.Add(new(transaction.AccountId, category, purchase with { Amount = purchase.Amount - (refundedThrough - allocated) }, planned));
                allocated = refundedThrough;
            }
        }
        foreach (var t in transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment && period.Includes(t, today)))
            Charge(t, false);
        var logged = RecurringExpense.LoggedIds(transactions);
        foreach (var schedule in schedules)
        foreach (var due in schedule.Dates(period.Start, period.End))
            if (!logged.Contains(schedule.ExpenseId(due))) Charge(schedule.Draft(due, profile.Categories), true);
        Charges = charges;
    }

    public static bool Matches(PeriodBudget budget, BudgetCharge charge) =>
        budget.AccountId == charge.AccountId && charge.Category is Guid id && budget.Categories.Contains(id);

    public static Guid? CategoryFor(FinanceProfile profile, ProductPurchase purchase)
    {
        var item = purchase.Items.FirstOrDefault();
        return item?.CategoryId ?? (string.IsNullOrWhiteSpace(item?.CategoryName) ? purchase.Expense.Category?.Id
            : StarterExpenseCategories.ByName(profile.Categories, item.CategoryName)?.Id);
    }

    // Home has already subtracted purchases. Add back only those covered by the proposed envelopes.
    private decimal Capacity(PeriodBudget[] budgets) => Math.Max(0, _left + Charges.Where(c => budgets.Any(b => Matches(b, c))).Sum(c => c.Purchase.Amount));

    public decimal Maximum(PeriodBudget candidate, IEnumerable<PeriodBudget> all)
    {
        var others = all.Where(b => b.Month == Month && b.Id != candidate.Id).ToArray();
        return Math.Max(0, Capacity([.. others, candidate]) - others.Sum(b => b.Limit));
    }

    public void CheckAllocation(IEnumerable<PeriodBudget> all)
    {
        var budgets = all.Where(b => b.Month == Month).ToArray();
        var capacity = Capacity(budgets);
        if (budgets.Sum(b => b.Limit) > capacity)
            throw new ArgumentException(L.F($"Your budgets together can cover up to {L.Money(capacity)} this period."));
    }

    public List<BudgetUsage> Usage(IEnumerable<PeriodBudget> all)
    {
        var budgets = all.Where(b => b.Month == Month).OrderBy(b => b.Id).ToArray();
        var requested = budgets.Sum(b => b.Limit);
        var available = Math.Min(requested, Capacity(budgets));
        decimal cumulative = 0, distributed = 0;
        var result = new List<BudgetUsage>();
        foreach (var b in budgets)
        {
            cumulative += b.Limit;
            var through = decimal.Round(available * (cumulative / requested), 2, MidpointRounding.AwayFromZero);
            var charges = Charges.Where(c => Matches(b, c)).ToArray();
            result.Add(new(b, through - distributed, charges.Where(c => !c.Planned).Sum(c => c.Purchase.Amount),
                charges.Where(c => c.Planned).Sum(c => c.Purchase.Amount)));
            distributed = through;
        }
        return result.OrderBy(b => b.Budget.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static void Validate(FinanceProfile p)
    {
        if (p.Budgets is null || p.Categories is null || p.Budgets.DistinctBy(b => b.Id).Count() != p.Budgets.Count ||
            p.Budgets.Any(b => b.Id == Guid.Empty || b.Month == default || b.Month.Day != 1 || string.IsNullOrWhiteSpace(b.Name)
                || b.Limit <= 0 || decimal.Round(b.Limit, 2) != b.Limit || b.Categories is not { Length: > 0 }
                || b.Categories.Any(id => !p.Categories.Any(category => category.Id == id)) || !FundBalances.IsSpending(p, b.AccountId)))
            throw new ArgumentException(L.T("Choose a spending account, a positive budget and at least one category."));
        var assignments = p.Budgets.SelectMany(b => b.Categories.Select(c => (b.Month, b.AccountId, c)));
        if (assignments.GroupBy(a => a).Any(g => g.Count() > 1))
            throw new ArgumentException(L.T("A category can belong to one budget per account and period."));
    }
}
