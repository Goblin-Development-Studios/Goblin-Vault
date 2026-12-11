using System.Security.Cryptography;
using System.Text;

namespace Goblin_Vault.Models;

public enum ExpenseFrequency { Daily, Weekly, Monthly, Yearly }

// A template contains purchase details only. Receipt photos and payment history belong to individual expenses.
public sealed record RecurringExpense
{
    public Guid Id { get; init; }
    public DateOnly OriginalDate { get; init; }
    public DateOnly First { get; init; }
    public ExpenseFrequency Frequency { get; init; }
    public RepeatPattern? Pattern { get; init; }
    public Guid? AccountId { get; init; }
    public DateOnly? SkippedThrough { get; init; }
    public string Merchant { get; init; } = "";
    public string Description { get; init; } = "";
    public decimal AmountChf { get; init; }
    // Match the backwards-compatible adjustment in StoredTransactionRecord.
    [System.Text.Json.Serialization.JsonPropertyName("RoundingChf")]
    public decimal ReceiptAdjustment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public OrderFees Fees { get; init; }
    public Guid CategoryId { get; init; }
    public IReadOnlyList<ExpenseItem> Items { get; init; } = [];

    private const string Prefix = "recurring-expense/";
    public string SourceRef() => $"{Prefix}{Id:N}";

    public static Guid? ScheduleId(Transaction t, IReadOnlyDictionary<Guid, RecurringExpense>? templates = null)
    {
        if (t.OriginalSourceRef is { } source && source.StartsWith(Prefix, StringComparison.Ordinal)
            && Guid.TryParseExact(source.AsSpan(Prefix.Length), "N", out var id)) return id;
        return templates?.ContainsKey(t.Id) == true ? t.Id : null;
    }

    public static HashSet<Guid> LoggedIds(IEnumerable<Transaction> expenses) =>
        expenses.Where(t => t.ReviewStatus == ReviewStatus.Approved).Select(t => t.Id).ToHashSet();

    // The first purchase may already exist when a user turns on Repeat in the expense editor.
    // Later occurrences get the same identity on every device, even when purchased on a different day.
    public Guid ExpenseId(DateOnly due) => due == OriginalDate ? Id :
        new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{Id:N}/{due.DayNumber}"))).AsSpan(0, 16));

    public IEnumerable<DateOnly> Dates(DateOnly from, DateOnly until)
    {
        var start = Math.Max(First.DayNumber, Math.Max(from.DayNumber, (SkippedThrough?.DayNumber ?? -1) + 1));
        if (start > until.DayNumber) yield break;
        foreach (var due in (Pattern ?? new(Frequency)).Dates(First, DateOnly.FromDayNumber(start), until))
            yield return due;
    }

    public DateOnly? Next(IReadOnlySet<Guid> logged)
    {
        foreach (var date in Dates(First, DateOnly.MaxValue))
            if (!logged.Contains(ExpenseId(date))) return date;
        return null;
    }

    public Transaction Draft(DateOnly due, IReadOnlyList<Category> categories) => new() {
        Id = ExpenseId(due), Date = due, Merchant = Merchant, Description = Description, AmountChf = AmountChf,
        RoundingChf = ReceiptAdjustment - Fees.Total, Fees = Fees, Items = Items, Category = categories.FirstOrDefault(c => c.Id == CategoryId),
        OriginalSourceRef = SourceRef(), AccountId = AccountId
    };
}
