namespace Goblin_Vault.Models;

public sealed record PeriodBudget(Guid Id, Guid? AccountId, DateOnly Month, string Name, decimal Limit, Guid[] Categories);

public sealed record HoldingMark(Guid HoldingId, DateOnly Date, decimal UnitValue, string Currency)
{
    public string Id => $"{HoldingId:N}-{Date.DayNumber}";
}

public sealed record NativeQuote(string Currency, decimal Price, DateOnly QuoteDate, decimal LedgerRate, DateOnly RateDate);

public sealed record HoldingSale(Guid Id, Guid AccountId, Guid HoldingId, string Name, DateOnly Date,
    decimal Units, decimal Gross, decimal Fees, decimal ReleasedCost)
{
    public DateOnly? PurchasedOn { get; init; }
}

public enum HoldingKind { Stock, ETF, Crypto, Bond, PreciousMetal, Pillar3a }

// Cost is the part of the account's recorded capital invested in these units.
// Value and cost are in the ledger currency. Only the gain/loss is added to capital.
public sealed record InvestmentHolding(Guid Id, Guid AccountId, HoldingKind Kind, string Name, string Symbol,
    string Exchange, decimal Units, decimal Cost, decimal UnitValue, DateOnly AsOf)
{
    public DateOnly? PurchasedOn { get; init; }
    public NativeQuote? NativePrice { get; init; }
    public string? QuoteId { get; init; }
}
