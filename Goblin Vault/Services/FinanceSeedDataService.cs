using Goblin_Vault.Data;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class FinanceSeedDataService : IFinanceSeedDataService
{
    public static IFinanceSeedDataService Instance { get; } = new FinanceSeedDataService();

    public IReadOnlyList<Category> Categories { get; }
    public IReadOnlyList<CheckResult> CheckResults { get; }
    public IReadOnlyList<DashboardMetric> DashboardMetrics { get; }
    public IReadOnlyList<MonthPeriod> MonthPeriods { get; }
    public IReadOnlyList<SavingsGoal> SavingsGoals { get; }
    public IReadOnlyList<Transaction> RecentTransactions { get; }

    public FinanceSeedDataService()
    {
        Categories = CreateCategories();
        CheckResults = CreateChecks();
        DashboardMetrics = CreateDashboardMetrics();
        MonthPeriods = CreateMonthPeriods();
        SavingsGoals = CreateSavingsGoals();
        RecentTransactions = CreateRecentTransactions(Categories);
    }

    private static IReadOnlyList<Category> CreateCategories()
    {
        var names = new[]
        {
            "Essen (Auswärts)",
            "Lebensmittel",
            "Alkohol & Tabak",
            "Ferien",
            "Kleider",
            "Events",
            "Spiele",
            "Auto",
            "Bürosachen",
            "Snacks",
            "Elektr. Geräte",
            "Taxi",
            "Haushalt",
            "Ausgang",
            "Gesundheit",
            "Freizeitaktivität",
            "Möbel",
            "Hygiene & Pflege",
            "Velo",
            "Transportmittel",
            "Geschenke",
            "Bücher",
            "Sport",
            "Sonstiges"
        };

        return names.Select((name, index) => new Category
        {
            Name = name,
            SortOrder = index + 1,
            Group = index < 3 ? "Daily spend" : "Personal"
        }).ToArray();
    }

    private static IReadOnlyList<DashboardMetric> CreateDashboardMetrics()
    {
        return new[]
        {
            new DashboardMetric
            {
                Label = "Actual period",
                Value = WorkbookBaseline.ActualPeriodLabel,
                Detail = "Workbook baseline"
            },
            new DashboardMetric
            {
                Label = "Total spend",
                Value = $"CHF {WorkbookBaseline.TotalSpendChf:N2}",
                Detail = $"{WorkbookBaseline.TransactionCount:N0} transactions"
            },
            new DashboardMetric
            {
                Label = "Average transaction",
                Value = $"CHF {WorkbookBaseline.AverageTransactionChf:N2}",
                Detail = "Across approved actual rows"
            },
            new DashboardMetric
            {
                Label = "Top category",
                Value = WorkbookBaseline.TopCategory,
                Detail = $"CHF {WorkbookBaseline.TopCategorySpendChf:N2}"
            },
            new DashboardMetric
            {
                Label = "Top merchant",
                Value = WorkbookBaseline.TopMerchant,
                Detail = $"CHF {WorkbookBaseline.TopMerchantSpendChf:N2}"
            },
            new DashboardMetric
            {
                Label = "Open checks",
                Value = WorkbookBaseline.OpenCheckCount.ToString(),
                Detail = "Close blocked until reviewed"
            }
        };
    }

    private static IReadOnlyList<CheckResult> CreateChecks()
    {
        return new[]
        {
            CreateFailedCheck(
                "negative-restgeld",
                "Negative Restgeld months",
                CheckSeverity.High,
                CheckBlockingLevel.BlocksClose,
                1,
                "Monthly summary",
                "Review spending, savings allocations, fixed costs, or income in negative months."),
            CreateFailedCheck(
                "duplicate-transactions",
                "Duplicate transaction reviews open",
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                5,
                "Transaction inbox",
                "Confirm whether flagged duplicates are real repeated purchases or duplicate entries."),
            CreateFailedCheck(
                "negative-goal-balances",
                "Negative savings-goal open balances",
                CheckSeverity.Medium,
                CheckBlockingLevel.RequiresReview,
                2,
                "Goals",
                "Review overfunded goals or formula links with negative open amounts."),
            CreateFailedCheck(
                "missing-goal-balances",
                "Missing savings-goal open balances",
                CheckSeverity.High,
                CheckBlockingLevel.RequiresReview,
                5,
                "Goals",
                "Fill open balance or confirm the goal should be excluded.")
        };
    }

    private static CheckResult CreateFailedCheck(
        string code,
        string name,
        CheckSeverity severity,
        CheckBlockingLevel blockingLevel,
        decimal count,
        string whereToFix,
        string fixHint)
    {
        return new CheckResult
        {
            Status = CheckStatus.Fail,
            Count = count,
            WhereToFix = whereToFix,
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

    private static IReadOnlyList<MonthPeriod> CreateMonthPeriods() => [
        new() { Year = 2025, Month = 1, Status = PeriodStatus.Actual, SourceLabel = "Example January" },
        new() { Year = 2025, Month = 2, Status = PeriodStatus.Actual, SourceLabel = "Example February" },
        new() { Year = 2025, Month = 3, Status = PeriodStatus.ActualLastAvailable, SourceLabel = "Example March" }
    ];

    private static IReadOnlyList<SavingsGoal> CreateSavingsGoals() => [
        new() {
            GoalCode = "EX-001", Name = "Example holiday", GoalType = "Travel",
            TargetChf = 1200m, FundedChf = 300m, OpenChf = 900m,
            DueDate = new DateOnly(2025, 7, 1), SourceRef = "Example!E2"
        }
    ];

    private static IReadOnlyList<Transaction> CreateRecentTransactions(IReadOnlyList<Category> categories) => [
        new() {
            Date = new DateOnly(2025, 3, 1), Description = "Weekly shop", Merchant = "Example Market",
            AmountChf = 75m, Category = categories.First(c => c.Name == "Lebensmittel"),
            SourceType = SourceType.WorkbookImport, ReviewStatus = ReviewStatus.Approved, OriginalSourceRef = "Example!A2"
        }
    ];
}
