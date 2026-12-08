namespace Goblin_Vault.Models;

public sealed class ImportBatch
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public SourceType SourceType { get; init; }
    public string? SourcePath { get; init; }
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; init; }
    public int RowsRead { get; init; }
    public int RowsImported { get; init; }
    public int RowsFlagged { get; init; }
    public int RowsSkippedDuplicate { get; init; }
    public int RowsSkippedInvalid { get; init; }
    public string? SourcePresetName { get; init; }
    public string? Notes { get; init; }

    public string SourceName => string.IsNullOrWhiteSpace(SourcePath)
        ? SourceType.ToString()
        : Path.GetFileName(SourcePath);

    public string CompletedDisplay => (CompletedAt ?? StartedAt).ToString("yyyy-MM-dd HH:mm");

    public string Summary => $"{RowsImported} imported, {RowsSkippedDuplicate} duplicates, {RowsSkippedInvalid} invalid, {RowsFlagged} flagged";
    public string PresetDisplay => string.IsNullOrWhiteSpace(SourcePresetName)
        ? SourceType.ToString()
        : SourcePresetName;
}
