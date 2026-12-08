namespace Goblin_Vault.Models;

public sealed class TransactionImportResult
{
    public Guid BatchId { get; init; } = Guid.NewGuid();
    public string SourceName { get; init; } = string.Empty;
    public string SourcePresetName { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; init; }
    public int RowsRead { get; init; }
    public int RowsImported { get; init; }
    public int RowsSkippedDuplicate { get; init; }
    public int RowsSkippedInvalid { get; init; }
    public int RowsFlaggedReview { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public IReadOnlyList<Transaction> Transactions { get; init; } = Array.Empty<Transaction>();

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string Summary
    {
        get
        {
            if (HasError)
            {
                return ErrorMessage;
            }

            return $"{RowsImported} imported, {RowsSkippedDuplicate} duplicates skipped, {RowsSkippedInvalid} invalid rows skipped, {RowsFlaggedReview} need review";
        }
    }

    public ImportBatch ToImportBatch(int rowsImported)
    {
        return new ImportBatch
        {
            Id = BatchId,
            SourceType = SourceType.CsvImport,
            SourcePath = SourceName,
            StartedAt = StartedAt,
            CompletedAt = CompletedAt ?? DateTimeOffset.Now,
            RowsRead = RowsRead,
            RowsImported = rowsImported,
            RowsFlagged = RowsFlaggedReview,
            RowsSkippedDuplicate = RowsSkippedDuplicate,
            RowsSkippedInvalid = RowsSkippedInvalid,
            SourcePresetName = SourcePresetName,
            Notes = Summary
        };
    }
}
