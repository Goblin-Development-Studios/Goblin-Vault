namespace Goblin_Vault.Models;

public sealed class Receipt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string ImagePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public string? OriginalSourceRef { get; init; }
    public string? CloudAttachmentPath { get; init; }
    public string? OcrJobPath { get; init; }
    public string? OcrText { get; init; }
    public DateOnly? ExtractedDate { get; init; }
    public string? ExtractedMerchant { get; init; }
    public decimal? ExtractedAmountChf { get; init; }
    public decimal? ExtractionConfidence { get; init; }
    public string? Notes { get; init; }
    public ReviewStatus ReviewStatus { get; init; } = ReviewStatus.Pending;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public string Title => string.IsNullOrWhiteSpace(ExtractedMerchant)
        ? AttachmentDisplay
        : ExtractedMerchant;
    public string AttachmentDisplay => string.IsNullOrWhiteSpace(FileName)
        ? (string.IsNullOrWhiteSpace(ImagePath) ? "Receipt attachment" : Path.GetFileName(ImagePath))
        : FileName;
    public string AmountDisplay => ExtractedAmountChf.HasValue
        ? $"CHF {ExtractedAmountChf.Value:N2}"
        : "Amount pending";
    public string DateDisplay => ExtractedDate?.ToString("yyyy-MM-dd") ?? "Date pending";
    public string StatusDisplay => ReviewStatus.ToString();
    public string SourceDisplay => string.IsNullOrWhiteSpace(OriginalSourceRef)
        ? "Manual capture"
        : OriginalSourceRef;
    public string CloudAttachmentDisplay => string.IsNullOrWhiteSpace(CloudAttachmentPath)
        ? "Cloud attachment path pending"
        : CloudAttachmentPath;
    public string OcrJobDisplay => string.IsNullOrWhiteSpace(OcrJobPath)
        ? "OCR job path pending"
        : OcrJobPath;
    public string ContentTypeDisplay => string.IsNullOrWhiteSpace(ContentType)
        ? "Content type pending"
        : ContentType;
    public string NotesDisplay => string.IsNullOrWhiteSpace(Notes)
        ? "No notes"
        : Notes;
    public string CreatedDisplay => CreatedAt.ToString("yyyy-MM-dd HH:mm");
}
