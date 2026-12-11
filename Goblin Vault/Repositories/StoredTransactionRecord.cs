using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

internal sealed class StoredTransactionRecord
{
    public Guid Id { get; init; }
    public string Date { get; init; } = string.Empty;
    public bool DateIsMonthOnly { get; init; }
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<ExpenseItem> Items { get; init; } = Array.Empty<ExpenseItem>();
    public string Merchant { get; init; } = string.Empty;
    // Older clients require Items + RoundingChf == AmountChf for sync. Keep
    // that wire total and split out the actual fees when reading the record.
    [System.Text.Json.Serialization.JsonPropertyName("RoundingChf")]
    public decimal ReceiptAdjustment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public OrderFees Fees { get; init; }
    public decimal AmountChf { get; init; }
    public string? CategoryName { get; init; }
    public Guid? CategoryId { get; init; }
    public Guid? AccountId { get; init; }
    public string PaymentType { get; init; } = Goblin_Vault.Models.PaymentType.Unknown.ToString();
    public string SourceType { get; init; } = Goblin_Vault.Models.SourceType.Manual.ToString();
    public string ReviewStatus { get; init; } = Goblin_Vault.Models.ReviewStatus.Pending.ToString();
    public decimal? Confidence { get; init; }
    public Guid? ReceiptId { get; init; }
    public bool IsPlannedPayment { get; init; }
    public Guid? ImportBatchId { get; init; }
    public Guid? MonthPeriodId { get; init; }
    public string? OriginalSourceRef { get; init; }
    public string? OriginalRowHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    public static StoredTransactionRecord FromTransaction(Transaction transaction)
    {
        return new StoredTransactionRecord
        {
            Id = transaction.Id,
            Date = transaction.Date.ToString("yyyy-MM-dd"),
            DateIsMonthOnly = transaction.DateIsMonthOnly,
            Description = transaction.Description,
            Items = transaction.Items,
            ReceiptAdjustment = transaction.RoundingChf + transaction.Fees.Total,
            Fees = transaction.Fees,
            Merchant = transaction.Merchant,
            AmountChf = transaction.AmountChf,
            CategoryName = transaction.Category?.Name,
            CategoryId = transaction.Category?.Id,
            AccountId = transaction.AccountId,
            PaymentType = transaction.PaymentType.ToString(),
            SourceType = transaction.SourceType.ToString(),
            ReviewStatus = transaction.ReviewStatus.ToString(),
            Confidence = transaction.Confidence,
            ReceiptId = transaction.ReceiptId,
            IsPlannedPayment = transaction.IsPlannedPayment,
            ImportBatchId = transaction.ImportBatchId,
            MonthPeriodId = transaction.MonthPeriodId,
            OriginalSourceRef = transaction.OriginalSourceRef,
            OriginalRowHash = transaction.OriginalRowHash,
            CreatedAt = transaction.CreatedAt,
            UpdatedAt = transaction.UpdatedAt
        };
    }

    public Transaction ToTransaction(IReadOnlyList<Category> categories)
    {
        var date = DateOnly.TryParse(Date, out var parsedDate)
            ? parsedDate
            : DateOnly.FromDateTime(DateTime.Today);
        var category = categories.FirstOrDefault(item => CategoryId.HasValue && item.Id == CategoryId)
            ?? Goblin_Vault.Services.StarterExpenseCategories.ByName(categories, CategoryName)
            ?? (string.IsNullOrWhiteSpace(CategoryName) ? null : new Category { Id = CategoryId ?? Guid.NewGuid(), Name = CategoryName, IsActive = false });

        return new Transaction
        {
            Id = Id == Guid.Empty ? Guid.NewGuid() : Id,
            Date = date,
            DateIsMonthOnly = DateIsMonthOnly,
            Description = Description,
            RoundingChf = ReceiptAdjustment - Fees.Total,
            Fees = Fees,
            Items = (Items ?? []).Select(item =>
                categories.FirstOrDefault(c => c.Id == item.CategoryId) is { } current && current.Name != item.CategoryName
                    ? item with { CategoryName = current.Name } : item).ToArray(),
            Merchant = Merchant,
            AmountChf = AmountChf,
            Category = category,
            AccountId = AccountId,
            PaymentType = ParseEnum(PaymentType, Goblin_Vault.Models.PaymentType.Unknown),
            SourceType = ParseEnum(SourceType, Goblin_Vault.Models.SourceType.Manual),
            ReviewStatus = ParseEnum(ReviewStatus, Goblin_Vault.Models.ReviewStatus.Pending),
            Confidence = Confidence,
            ReceiptId = ReceiptId,
            IsPlannedPayment = IsPlannedPayment,
            ImportBatchId = ImportBatchId,
            MonthPeriodId = MonthPeriodId,
            OriginalSourceRef = OriginalSourceRef,
            OriginalRowHash = OriginalRowHash,
            CreatedAt = CreatedAt == default ? DateTimeOffset.Now : CreatedAt,
            UpdatedAt = UpdatedAt == default ? DateTimeOffset.Now : UpdatedAt
        };
    }

    private static T ParseEnum<T>(string value, T fallback)
        where T : struct
    {
        return Enum.TryParse<T>(value, out var parsed)
            ? parsed
            : fallback;
    }
}
