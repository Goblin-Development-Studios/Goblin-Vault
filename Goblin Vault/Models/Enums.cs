namespace Goblin_Vault.Models;

public enum PeriodStatus
{
    Actual,
    ActualCleaned,
    ActualLastAvailable,
    MilitaryPaused,
    Forecast
}

public enum ReviewStatus
{
    Pending,
    NeedsReview,
    Approved,
    Excluded
}

public enum SourceType
{
    Manual,
    Receipt,
    WorkbookImport,
    CsvImport,
    BankImport
}

public enum CheckStatus
{
    Pass,
    Fail,
    Warn
}

public enum CheckSeverity
{
    Critical,
    High,
    Medium,
    Low
}

public enum CheckBlockingLevel
{
    BlocksClose,
    RequiresReview,
    Warning,
    Informational
}

public enum PaymentType
{
    Unknown,
    Cash,
    Card,
    Twint,
    BankTransfer
}

public enum SavingsGoalStatus
{
    MissingOpenBalance,
    InProgress,
    OpenPastDue,
    Funded,
    OverfundedReview
}

public enum CloseDecision
{
    Closed,
    ClosedWithDocumentedIssues,
    Reopened
}
