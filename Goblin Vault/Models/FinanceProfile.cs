namespace Goblin_Vault.Models;

public enum RecurringItemKind { Income, FixedCost }

// A subscription reuses the fixed invoice identity, account and payment history.
// Store billing terms on dated revisions so price and cadence changes are prospective.
public sealed record SubscriptionBilling(int? AnnualMonth = null, int NoticeDays = 0, DateOnly? FirstCharge = null,
    string? OriginalCurrency = null, decimal? OriginalAmount = null, DateOnly? RateDate = null);

public sealed record RecurringRevision
{
    public Guid? AccountId { get; init; }
    public DateOnly FromMonth { get; init; }
    public string Name { get; init; } = "";
    public decimal AmountChf { get; init; }
    public bool Active { get; init; } = true;
    // Expected day of receipt/payment, independent of the month this revision starts.
    public int? ExpectedDay { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? BillsPreviousMonth { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SubscriptionBilling? Billing { get; init; }

    public bool ChargesIn(DateOnly month) => Active
        && (Billing?.AnnualMonth is not int annual || month.Month == annual)
        && (Billing?.FirstCharge is not DateOnly first || month.Year * 12 + month.Month >= first.Year * 12 + first.Month);
}

public sealed record RecurringItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public RecurringItemKind Kind { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSubscription { get; init; }
    public List<RecurringRevision> Revisions { get; init; } = [];
    public RecurringRevision? At(DateOnly month) => Revisions.Where(r => r.FromMonth <= new DateOnly(month.Year, month.Month, 1))
        .OrderByDescending(r => r.FromMonth).FirstOrDefault();
}

public sealed record SpendingPreferences
{
    public DateOnly FromMonth { get; init; }
    public decimal GoalSavingChf { get; init; }
    public decimal OptionalBudgetChf { get; init; }
}

public sealed record PastSpendingCycle(DateOnly Until, SpendingCycleSettings Settings);
public enum IncomePattern { Monthly, WeeklyOrFortnightly, Irregular, Mixed, None }
public sealed record SpendingCycleSettings(int StartDay = 1, Guid? SalaryId = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IncomePattern? Pattern { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IncludeMainBalance { get; init; }

    public static SpendingCycleSettings ForIncome(IncomePattern pattern) => new() {
        Pattern = pattern,
        IncludeMainBalance = pattern is IncomePattern.WeeklyOrFortnightly or IncomePattern.Irregular or IncomePattern.None
    };
}
public sealed record SavedShop(string Id, string Name);
public enum MoneyInKind { Repayment, Gift, Other }
public sealed record IncomingPayment(Guid Id, Guid? AccountId, DateOnly Date, decimal Amount, MoneyInKind Kind, string Note, Guid? ExpenseId = null)
{
    // Older clients validate the enum. They can still post these as Other.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsEarnings { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Reason => IsEarnings ? "Earnings" : Kind.ToString();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ShareId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? RepaymentCategoryId { get; init; }
}

public sealed record OwedShare(Guid Id, string Person, string Reason, decimal Amount, Guid? ExpenseId)
{
    public decimal Received(FinanceProfile profile) => profile.IncomingPayments
        .Where(p => p.ShareId == Id && p.Kind == MoneyInKind.Repayment && p.ExpenseId == ExpenseId).Sum(p => p.Amount);
    public decimal Remaining(FinanceProfile profile) => Math.Max(0, Amount - Received(profile));
}

public enum PhysicalAssetKind { Cash, Gold, Silver, Platinum, Palladium, Vehicle, Collectible, Other }
public sealed record PhysicalAsset(Guid Id, string Name, PhysicalAssetKind Kind, decimal Value, DateOnly ValuedOn,
    decimal? FineGrams = null, decimal? SpotPerGram = null)
{
    public const decimal GramsPerTroyOunce = 31.1034768m;
    public static string? SpotId(PhysicalAssetKind kind) => kind switch {
        PhysicalAssetKind.Gold => "XAUUSD.FX", PhysicalAssetKind.Silver => "XAGUSD.FX",
        PhysicalAssetKind.Platinum => "XPTUSD.FX", PhysicalAssetKind.Palladium => "XPDUSD.FX", _ => null };
    public static decimal MetalValue(decimal grams, decimal pricePerGram) => decimal.Round(grams * pricePerGram, 2, MidpointRounding.AwayFromZero);
}

public sealed record FinanceProfile
{
    public RegionalPreferences Region { get; init; } = new();
    public bool SeenGettingStarted { get; init; }
    public string DisplayName { get; init; } = "";
    public SpendingCycleSettings SpendingCycle { get; init; } = new();
    public List<PastSpendingCycle> PastCycles { get; init; } = [];
    public SpendingCycleSettings CycleOn(DateOnly date) =>
        PastCycles.Where(x => x.Until >= date).MinBy(x => x.Until)?.Settings ?? SpendingCycle;
    public List<SavedShop> Shops { get; init; } = [];
    public string MigrationNote { get; init; } = "";
    public List<RecurringItem> Items { get; init; } = [];
    public List<SpendingPreferences> Preferences { get; init; } = [];
    public List<Category> Categories { get; init; } = [];
    public List<FixedCostStatus> FixedCostStatuses { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FixedCostCarryFrom { get; init; }
    public List<IncomeReceipt> IncomeReceipts { get; init; } = [];
    public List<IncomingPayment> IncomingPayments { get; init; } = [];
    public List<OwedShare> OwedShares { get; init; } = [];
    public List<MonthlyIncomeOverride> IncomeOverrides { get; init; } = [];
    public List<MonthlyFixedCostOverride> FixedCostOverrides { get; init; } = [];
    public MainBankAccount? MainAccount { get; init; }
    public List<CapitalCategory> AccountCategories { get; init; } = [];
    public List<FundAccount> FundAccounts { get; init; } = [];
    // Each participant can style a joined account independently in their private vault.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<SharedAccountStyle>? SharedAccountStyles { get; init; }
    public List<PhysicalAsset> PhysicalAssets { get; init; } = [];
    public List<PeriodBudget> Budgets { get; init; } = [];
    public List<HoldingSale> HoldingSales { get; init; } = [];
    public List<HoldingMark> HoldingMarks { get; init; } = [];
    public List<InvestmentHolding> Holdings { get; init; } = [];
    public List<FundTransfer> FundTransfers { get; init; } = [];
    public List<HistoricalSavingEntry> HistoricalSavings { get; init; } = [];
}

// Source snapshots remain separate from actual purchases and current savings balances.
public sealed record HistoricalSavingEntry
{
    public Guid Id { get; init; }
    public DateOnly Month { get; init; }
    public string Name { get; init; } = "";
    public decimal AmountChf { get; init; }
    public bool IsTarget { get; init; }
    public bool WasSetAside { get; init; }
    public decimal? OpenChf { get; init; }
    public string SourceRef { get; init; } = "";
}

// A dated exception to the recurring template. A null amount explicitly resets
// this month to its default and allows that reset to merge across devices.
public sealed record MonthlyIncomeOverride
{
    public string Id { get; init; } = "";
    public Guid ItemId { get; init; }
    public DateOnly Month { get; init; }
    public decimal? AmountChf { get; init; }
    public string Note { get; init; } = "";
    public static string Key(Guid itemId, DateOnly month) => $"{itemId:N}:{month.Year:D4}-{month.Month:D2}";
}

// Capture the deposit independently of later revisions to its monthly plan.
public sealed record IncomeReceipt(Guid ItemId, DateOnly Month, string Name, decimal Amount, DateOnly ReceivedOn)
{
    public string Id => MonthlyIncomeOverride.Key(ItemId, Month);
}

public sealed record IncomeMonthChange(Guid ItemId, decimal? AmountChf, string Note = "");

public sealed record MonthlyFixedCostOverride
{
    public bool OverridesAccount { get; init; }
    public Guid? AccountId { get; init; }
    public string Id { get; init; } = "";
    public Guid ItemId { get; init; }
    public DateOnly Month { get; init; }
    // Null restores the template; zero means this month has no charge.
    public decimal? AmountChf { get; init; }
    public string Note { get; init; } = "";
    public static string Key(Guid itemId, DateOnly month) => $"{itemId:N}:{month.Year:D4}-{month.Month:D2}";
}

public sealed record FixedCostMonthChange(Guid ItemId, decimal? AmountChf, string Note = "", bool ChangeAccount = false, Guid? AccountId = null);

// A monthly checklist, like the green cells in the workbook. It does not create
// another expense or change the planned fixed-cost amount.
public sealed record FixedCostStatus
{
    public Guid? AccountId { get; init; }
    public string Id { get; init; } = "";
    public Guid ItemId { get; init; }
    public DateOnly Month { get; init; }
    public bool Paid { get; init; }
    public DateOnly? PaidOn { get; init; }
    public static string Key(Guid itemId, DateOnly month) => $"{itemId:N}:{month.Year:D4}-{month.Month:D2}";
}

public sealed record MonthlyFinances(DateOnly Month, decimal Income, decimal FixedCosts, decimal GoalSaving, decimal OptionalBudget);
