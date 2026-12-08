using System.Globalization;
using Goblin_Vault.Data;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class FinanceDashboardService : IFinanceDashboardService
{
    private const int TopCategoryLimit = 6;
    private readonly BudgetPlanSettings _budgetPlanSettings;
    private readonly ISavingsGoalService _savingsGoalService;
    private readonly IForecastPlanningService _forecastPlanningService;

    public static IFinanceDashboardService Instance { get; } = new FinanceDashboardService(
        BudgetPlanSettings.Instance,
        SavingsGoalService.Instance,
        ForecastPlanningService.Instance);

    public FinanceDashboardService()
        : this(BudgetPlanSettings.Instance, SavingsGoalService.Instance, ForecastPlanningService.Instance)
    {
    }

    public FinanceDashboardService(BudgetPlanSettings budgetPlanSettings)
        : this(budgetPlanSettings, SavingsGoalService.Instance, ForecastPlanningService.Instance)
    {
    }

    public FinanceDashboardService(
        BudgetPlanSettings budgetPlanSettings,
        ISavingsGoalService savingsGoalService)
        : this(budgetPlanSettings, savingsGoalService, ForecastPlanningService.Instance)
    {
    }

    public FinanceDashboardService(
        BudgetPlanSettings budgetPlanSettings,
        ISavingsGoalService savingsGoalService,
        IForecastPlanningService forecastPlanningService)
    {
        _budgetPlanSettings = budgetPlanSettings;
        _savingsGoalService = savingsGoalService;
        _forecastPlanningService = forecastPlanningService;
        _budgetPlanSettings.PlanChanged += (_, _) => PlanChanged?.Invoke(this, EventArgs.Empty);
        _savingsGoalService.GoalsChanged += (_, _) => PlanChanged?.Invoke(this, EventArgs.Empty);
        _forecastPlanningService.ForecastChanged += (_, _) => PlanChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? PlanChanged;

    public FinanceDashboardSnapshot BuildSnapshot(
        IEnumerable<Transaction> transactions,
        int inboxCount)
    {
        var plan = _budgetPlanSettings.CurrentPlan;
        var savingsGoals = _savingsGoalService.Goals;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var approvedTransactions = transactions
            .Where(transaction => transaction.ReviewStatus == ReviewStatus.Approved)
            .ToArray();
        var period = ResolveDashboardPeriod(approvedTransactions, today, out var periodDetail);
        var periodTransactions = approvedTransactions
            .Where(transaction => IsSameMonth(transaction.Date, period))
            .OrderByDescending(transaction => transaction.Date)
            .ThenBy(transaction => transaction.Merchant)
            .ToArray();
        var spendChf = periodTransactions.Sum(transaction => transaction.AmountChf);
        var effectiveVariableBudgetChf = plan.EffectiveVariableBudgetChf;
        var restgeldChf = effectiveVariableBudgetChf - spendChf;
        var forecastStartMonth = period.AddMonths(1);
        var forecastOutlook = _forecastPlanningService.BuildOutlook(plan, forecastStartMonth);
        var forecastGuardrails = _forecastPlanningService.BuildGuardrails(plan, forecastStartMonth, 12);
        var categoryTotals = BuildCategoryTotals(periodTransactions, spendChf);
        var closeSignals = BuildCloseSignals(period, periodTransactions, inboxCount, restgeldChf, plan, savingsGoals)
            .Concat(forecastGuardrails)
            .ToArray();
        var openSignalCount = closeSignals.Count(signal => signal.Status is CheckStatus.Fail or CheckStatus.Warn);
        var closeReadiness = ResolveCloseReadiness(closeSignals);
        var metrics = BuildMetrics(
            periodTransactions,
            categoryTotals,
            savingsGoals,
            plan,
            forecastOutlook,
            spendChf,
            restgeldChf,
            openSignalCount);

        return new FinanceDashboardSnapshot
        {
            MonthPeriodId = CreateMonthPeriodId(period),
            PeriodYear = period.Year,
            PeriodMonth = period.Month,
            PeriodLabel = FormatMonth(period),
            PeriodDetail = periodDetail,
            ModelStatus = ResolveModelStatus(closeSignals),
            CloseReadiness = closeReadiness,
            NextCloseDue = GetNextCloseDue(period).ToString("yyyy-MM-dd"),
            SpendChf = spendChf,
            RestgeldChf = restgeldChf,
            MonthlyBaselineChf = effectiveVariableBudgetChf,
            MonthlyIncomeChf = plan.MonthlyIncomeChf,
            FixedCostsChf = plan.FixedCostsChf,
            SavingsAllocationChf = plan.SavingsAllocationChf,
            PlanSource = plan.PlanSource,
            IsBudgetPlanConfigured = plan.IsConfigured,
            ApprovedTransactionCount = periodTransactions.Length,
            InboxCount = inboxCount,
            OpenSignalCount = openSignalCount,
            Metrics = metrics,
            CategoryTotals = categoryTotals,
            CloseSignals = closeSignals
        };
    }

    private static DateOnly ResolveDashboardPeriod(
        IReadOnlyList<Transaction> approvedTransactions,
        DateOnly today,
        out string periodDetail)
    {
        var currentMonth = new DateOnly(today.Year, today.Month, 1);

        if (!approvedTransactions.Any())
        {
            periodDetail = "Current calendar month; approve transactions to activate the dashboard.";
            return currentMonth;
        }

        if (approvedTransactions.Any(transaction => IsSameMonth(transaction.Date, currentMonth)))
        {
            periodDetail = "Current calendar month.";
            return currentMonth;
        }

        var latestApprovedDate = approvedTransactions.Max(transaction => transaction.Date);
        periodDetail = "Latest approved month; current month has no approved rows yet.";
        return new DateOnly(latestApprovedDate.Year, latestApprovedDate.Month, 1);
    }

    private static IReadOnlyList<CategorySpendSummary> BuildCategoryTotals(
        IReadOnlyList<Transaction> periodTransactions,
        decimal spendChf)
    {
        if (spendChf <= 0)
        {
            return Array.Empty<CategorySpendSummary>();
        }

        return periodTransactions.SelectMany(ProductSpending.Groups)
            .GroupBy(p => p.CategoryName)
            .Select(group =>
            {
                var amount = group.Sum(p => p.Amount);
                return new CategorySpendSummary
                {
                    CategoryName = group.Key,
                    AmountChf = amount,
                    TransactionCount = group.Select(p => p.Expense.Id).Distinct().Count(),
                    ShareOfSpend = amount / spendChf
                };
            })
            .OrderByDescending(summary => summary.AmountChf)
            .ThenBy(summary => summary.CategoryName)
            .Take(TopCategoryLimit)
            .ToArray();
    }

    private static IReadOnlyList<DashboardMetric> BuildMetrics(
        IReadOnlyList<Transaction> periodTransactions,
        IReadOnlyList<CategorySpendSummary> categoryTotals,
        IReadOnlyList<SavingsGoal> savingsGoals,
        MonthlyBudgetPlan plan,
        ForecastOutlook forecastOutlook,
        decimal spendChf,
        decimal restgeldChf,
        int openSignalCount)
    {
        var averageTransaction = periodTransactions.Count == 0
            ? 0m
            : spendChf / periodTransactions.Count;
        var topCategory = categoryTotals.FirstOrDefault();
        var topMerchant = periodTransactions
            .GroupBy(transaction => string.IsNullOrWhiteSpace(transaction.Merchant)
                ? "Unknown"
                : transaction.Merchant)
            .Select(group => new
            {
                Merchant = group.Key,
                AmountChf = group.Sum(transaction => transaction.AmountChf)
            })
            .OrderByDescending(group => group.AmountChf)
            .ThenBy(group => group.Merchant)
            .FirstOrDefault();
        var largestPurchase = periodTransactions
            .OrderByDescending(transaction => transaction.AmountChf)
            .FirstOrDefault();
        var goalOpenTotal = savingsGoals
            .Where(goal => goal.OpenChf > 0)
            .Sum(goal => goal.OpenChf ?? 0m);
        var goalIssueCount = savingsGoals.Count(goal =>
            goal.Status is SavingsGoalStatus.MissingOpenBalance or
                SavingsGoalStatus.OverfundedReview or
                SavingsGoalStatus.OpenPastDue);

        return new[]
        {
            new DashboardMetric
            {
                Label = "Approved spend",
                Value = $"CHF {spendChf:N2}",
                Detail = periodTransactions.Count == 1
                    ? "1 approved transaction"
                    : $"{periodTransactions.Count} approved transactions"
            },
            new DashboardMetric
            {
                Label = "Restgeld",
                Value = $"CHF {restgeldChf:N2}",
                Detail = $"Against {plan.EffectiveVariableBudgetDisplay} plan"
            },
            new DashboardMetric
            {
                Label = "Average transaction",
                Value = $"CHF {averageTransaction:N2}",
                Detail = "Approved rows only"
            },
            new DashboardMetric
            {
                Label = "Top category",
                Value = topCategory?.CategoryName ?? "-",
                Detail = topCategory?.AmountDisplay ?? "No approved spend"
            },
            new DashboardMetric
            {
                Label = "Top merchant",
                Value = topMerchant?.Merchant ?? "-",
                Detail = topMerchant is null ? "No approved spend" : $"CHF {topMerchant.AmountChf:N2}"
            },
            new DashboardMetric
            {
                Label = "Close signals",
                Value = openSignalCount.ToString(CultureInfo.CurrentCulture),
                Detail = largestPurchase is null
                    ? "No largest purchase yet"
                    : $"Largest: {largestPurchase.Description} ({largestPurchase.AmountDisplay})"
            },
            new DashboardMetric
            {
                Label = "Savings goals",
                Value = savingsGoals.Count.ToString(CultureInfo.CurrentCulture),
                Detail = goalIssueCount == 0
                    ? $"CHF {goalOpenTotal:N2} open"
                    : $"{goalIssueCount} need review"
            },
            new DashboardMetric
            {
                Label = "Forecast Restgeld",
                Value = forecastOutlook.ProjectedRestgeldDisplay,
                Detail = $"{forecastOutlook.ForecastMonthDisplay}; {forecastOutlook.SourceSummary}"
            }
        };
    }

    private static IEnumerable<CheckResult> BuildCloseSignals(
        DateOnly period,
        IReadOnlyList<Transaction> periodTransactions,
        int inboxCount,
        decimal restgeldChf,
        MonthlyBudgetPlan plan,
        IReadOnlyList<SavingsGoal> savingsGoals)
    {
        var missingGoalBalanceCount = savingsGoals.Count(goal =>
            goal.Status == SavingsGoalStatus.MissingOpenBalance);
        var overfundedGoalCount = savingsGoals.Count(goal =>
            goal.Status == SavingsGoalStatus.OverfundedReview);
        var pastDueGoalCount = savingsGoals.Count(goal =>
            goal.Status == SavingsGoalStatus.OpenPastDue);

        if (savingsGoals.Count == 0)
        {
            yield return CreateCheck(
                "dashboard-goals-empty",
                "No savings goals tracked",
                CheckStatus.Fail,
                CheckSeverity.Critical,
                CheckBlockingLevel.BlocksClose,
                0,
                "Goals",
                "Create savings goals before closing a month.",
                period);
        }

        if (missingGoalBalanceCount > 0)
        {
            yield return CreateCheck(
                "dashboard-goals-missing-open",
                "Missing savings-goal open balances",
                CheckStatus.Fail,
                CheckSeverity.High,
                CheckBlockingLevel.RequiresReview,
                missingGoalBalanceCount,
                "Goals",
                "Fill open balances or delete goals that should no longer be tracked.",
                period);
        }

        if (overfundedGoalCount > 0)
        {
            yield return CreateCheck(
                "dashboard-goals-overfunded",
                "Negative savings-goal open balances",
                CheckStatus.Fail,
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                overfundedGoalCount,
                "Goals",
                "Review overfunded goals and adjust target, funded, or open amounts.",
                period);
        }

        if (pastDueGoalCount > 0)
        {
            yield return CreateCheck(
                "dashboard-goals-past-due",
                "Past-due savings goals",
                CheckStatus.Warn,
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                pastDueGoalCount,
                "Goals",
                "Review goals whose due date has passed while an open balance remains.",
                period);
        }

        if (!plan.IsConfigured)
        {
            yield return CreateCheck(
                "dashboard-budget-seed",
                "Budget plan not personalized",
                CheckStatus.Warn,
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                null,
                "Settings",
                "Save income, fixed costs, savings allocation, or variable budget before relying on Restgeld.",
                period);
        }

        if (plan.IsConfigured && plan.EffectiveVariableBudgetChf <= 0)
        {
            yield return CreateCheck(
                "dashboard-budget-empty",
                "No variable budget available",
                CheckStatus.Fail,
                CheckSeverity.High,
                CheckBlockingLevel.BlocksClose,
                plan.EffectiveVariableBudgetChf,
                "Settings",
                "Increase income, reduce fixed costs, reduce savings allocation, or enter a manual variable budget.",
                period);
        }

        if (periodTransactions.Count == 0)
        {
            yield return CreateCheck(
                "dashboard-no-approved",
                "No approved dashboard transactions",
                CheckStatus.Warn,
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                0,
                "Inbox / Transactions",
                "Approve transactions for the dashboard month before relying on close totals.",
                period);
        }

        if (inboxCount > 0)
        {
            yield return CreateCheck(
                "dashboard-inbox-open",
                "Inbox still has review items",
                CheckStatus.Fail,
                CheckSeverity.High,
                CheckBlockingLevel.RequiresReview,
                inboxCount,
                "Inbox",
                "Approve, exclude, or edit pending and needs-review transactions before close.",
                period);
        }

        var uncategorizedCount = periodTransactions.Count(transaction => transaction.Category is null);

        if (uncategorizedCount > 0)
        {
            yield return CreateCheck(
                "dashboard-uncategorized",
                "Approved transactions without category",
                CheckStatus.Fail,
                CheckSeverity.Critical,
                CheckBlockingLevel.BlocksClose,
                uncategorizedCount,
                "Transactions",
                "Assign categories to approved transactions before close.",
                period);
        }

        if (restgeldChf < 0)
        {
            yield return CreateCheck(
                "dashboard-negative-restgeld",
                "Negative Restgeld",
                CheckStatus.Fail,
                CheckSeverity.High,
                CheckBlockingLevel.BlocksClose,
                Math.Abs(restgeldChf),
                "Home",
                "Review spending or adjust the budget plan before closing this month.",
                period);
        }

        if (plan.IsConfigured &&
            plan.EffectiveVariableBudgetChf > 0 &&
            periodTransactions.Count > 0 &&
            restgeldChf >= 0 &&
            inboxCount == 0 &&
            uncategorizedCount == 0 &&
            savingsGoals.Count > 0 &&
            missingGoalBalanceCount == 0 &&
            overfundedGoalCount == 0 &&
            pastDueGoalCount == 0)
        {
            yield return CreateCheck(
                "dashboard-ready",
                "Dashboard close checks clean",
                CheckStatus.Pass,
                CheckSeverity.Low,
                CheckBlockingLevel.Informational,
                null,
                "Home",
                "Approved transactions, categories, inbox, and Restgeld are clean for this month.",
                period);
        }
    }

    private static CheckResult CreateCheck(
        string code,
        string name,
        CheckStatus status,
        CheckSeverity severity,
        CheckBlockingLevel blockingLevel,
        decimal? count,
        string whereToFix,
        string fixHint,
        DateOnly period)
    {
        return new CheckResult
        {
            Status = status,
            Count = count,
            WhereToFix = whereToFix,
            Notes = FormatMonth(period),
            Definition = new CheckDefinition
            {
                Code = code,
                Name = name,
                Severity = severity,
                BlockingLevel = blockingLevel,
                FixHint = fixHint
            }
        };
    }

    private static string ResolveModelStatus(IReadOnlyList<CheckResult> closeSignals)
    {
        if (closeSignals.Any(signal =>
                signal.Status == CheckStatus.Fail &&
                signal.Definition.BlockingLevel == CheckBlockingLevel.BlocksClose))
        {
            return "FAIL";
        }

        if (closeSignals.Any(signal => signal.Status is CheckStatus.Fail or CheckStatus.Warn))
        {
            return "REVIEW";
        }

        return "PASS";
    }

    private static string ResolveCloseReadiness(IReadOnlyList<CheckResult> closeSignals)
    {
        if (closeSignals.Any(signal =>
                signal.Status == CheckStatus.Fail &&
                signal.Definition.BlockingLevel == CheckBlockingLevel.BlocksClose))
        {
            return "Blocked";
        }

        if (closeSignals.Any(signal => signal.Status is CheckStatus.Fail or CheckStatus.Warn))
        {
            return "Review open items";
        }

        return "Ready to close";
    }

    private static DateOnly GetNextCloseDue(DateOnly period)
    {
        var nextMonth = period.AddMonths(1);
        return new DateOnly(nextMonth.Year, nextMonth.Month, 5);
    }

    private static bool IsSameMonth(DateOnly value, DateOnly period)
    {
        return value.Year == period.Year && value.Month == period.Month;
    }

    private static string FormatMonth(DateOnly period)
    {
        return new DateTime(period.Year, period.Month, 1).ToString("MMMM yyyy", CultureInfo.CurrentCulture);
    }

    private static Guid CreateMonthPeriodId(DateOnly period)
    {
        return new Guid(
            0x676f766c,
            (short)period.Year,
            (short)period.Month,
            new byte[] { 0x6d, 0x6f, 0x6e, 0x74, 0x68, 0, 0, 1 });
    }
}
