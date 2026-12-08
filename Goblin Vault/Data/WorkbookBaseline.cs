namespace Goblin_Vault.Data;

// Synthetic values for the legacy workbook preview.
public static class WorkbookBaseline
{
    public const string WorkbookPath = "ExampleBudget.xlsx";
    public const string ActualPeriodLabel = "Jan–Mar 2025";
    public const decimal TotalSpendChf = 1800m;
    public const int ActualMonthCount = 3;
    public const decimal MonthlySpendBaselineChf = TotalSpendChf / ActualMonthCount;
    public const int TransactionCount = 120;
    public const decimal AverageTransactionChf = TotalSpendChf / TransactionCount;
    public const string TopCategory = "Groceries";
    public const decimal TopCategorySpendChf = 600m;
    public const string TopMerchant = "Example Market";
    public const decimal TopMerchantSpendChf = 300m;
    public const string LargestPurchase = "Weekly shop";
    public const decimal LargestPurchaseChf = 75m;
    public const string ModelStatus = "FAIL";
    public const int OpenCheckCount = 4;
    public const string NextCloseDue = "2025-04-01";
}
