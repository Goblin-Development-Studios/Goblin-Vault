namespace Goblin_Vault.Models;

public sealed class ReceiptOcrExtractionResult
{
    public bool Succeeded { get; init; }
    public string ProviderName { get; init; } = string.Empty;
    public string ExtractedText { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string SourceRef { get; init; } = string.Empty;
    public decimal? Confidence { get; init; }
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;

    public bool HasText => !string.IsNullOrWhiteSpace(ExtractedText);
}
