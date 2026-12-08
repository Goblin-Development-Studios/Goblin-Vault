namespace Goblin_Vault.Models;

public enum RecurringItemKind { Income, FixedCost }

public sealed record RecurringRevision
{
    public Guid? AccountId { get; init; }
    public DateOnly FromMonth { get; init; }
    public string Name { get; init; } = "";
    public decimal AmountChf { get; init; }
    public bool Active { get; init; } = true;
    // Expected day of receipt/payment, independent of the month this revision starts.
    public int? ExpectedDay { get; init; }
}

public sealed record RecurringItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public RecurringItemKind Kind { get; init; }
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
public sealed record SpendingCycleSettings(int StartDay = 1, Guid? SalaryId = null);
public sealed record SavedShop(string Id, string Name);
public enum MoneyInKind { Repayment, Gift, Other }
public sealed record IncomingPayment(Guid Id, Guid? AccountId, DateOnly Date, decimal Amount, MoneyInKind Kind, string Note, Guid? ExpenseId = null);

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
    public List<IncomeReceipt> IncomeReceipts { get; init; } = [];
    public List<IncomingPayment> IncomingPayments { get; init; } = [];
    public List<MonthlyIncomeOverride> IncomeOverrides { get; init; } = [];
    public List<MonthlyFixedCostOverride> FixedCostOverrides { get; init; } = [];
    public MainBankAccount? MainAccount { get; init; }
    public List<CapitalCategory> AccountCategories { get; init; } = [];
    public List<FundAccount> FundAccounts { get; init; } = [];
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
