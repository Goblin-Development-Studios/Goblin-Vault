using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IReceiptCaptureService
{
    event EventHandler? ReceiptsChanged;

    IReadOnlyList<Receipt> Receipts { get; }
    string StorePath { get; }
    string CloudStorePath { get; }
    string AttachmentCloudRootPath { get; }
    string OcrJobCloudRootPath { get; }
    string LastError { get; }
    string SyncStatus { get; }

    Receipt? SaveReceipt(
        Guid? receiptId,
        string fileName,
        string imagePath,
        string contentType,
        string originalSourceRef,
        string extractedMerchant,
        decimal? extractedAmountChf,
        DateOnly? extractedDate,
        string ocrText,
        decimal? extractionConfidence,
        string notes,
        ReviewStatus reviewStatus);

    bool SetReviewStatus(Guid receiptId, ReviewStatus reviewStatus);
    bool DeleteReceipt(Guid receiptId);
    bool PushReceiptsToCloud();
    bool PullReceiptsFromCloud();
}
