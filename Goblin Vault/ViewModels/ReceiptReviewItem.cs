using Goblin_Vault.Models;

namespace Goblin_Vault.ViewModels;

public sealed class ReceiptReviewItem
{
    public ReceiptReviewItem(Receipt receipt, Transaction? linkedTransaction)
    {
        Receipt = receipt;
        LinkedTransaction = linkedTransaction;
    }

    public Receipt Receipt { get; }
    public Transaction? LinkedTransaction { get; }
    public string Title => Receipt.Title;
    public string AmountDisplay => Receipt.AmountDisplay;
    public string DateDisplay => Receipt.DateDisplay;
    public string StatusDisplay => Receipt.StatusDisplay;
    public string AttachmentDisplay => Receipt.AttachmentDisplay;
    public string SourceDisplay => Receipt.SourceDisplay;
    public string CloudAttachmentDisplay => Receipt.CloudAttachmentDisplay;
    public string OcrJobDisplay => Receipt.OcrJobDisplay;
    public string ContentTypeDisplay => Receipt.ContentTypeDisplay;
    public string NotesDisplay => Receipt.NotesDisplay;
    public bool HasLinkedTransaction => LinkedTransaction is not null;
    public bool HasDraftRequiredFields => Receipt.ExtractedDate.HasValue &&
        !string.IsNullOrWhiteSpace(Receipt.ExtractedMerchant) &&
        Receipt.ExtractedAmountChf.HasValue &&
        Receipt.ExtractedAmountChf.Value > 0m;
    public bool CanCreateTransactionDraft => !HasLinkedTransaction && HasDraftRequiredFields;
    public bool CanOpenLinkedTransaction => HasLinkedTransaction;
    public bool HasStoredAttachment => !string.IsNullOrWhiteSpace(Receipt.ImagePath) && File.Exists(Receipt.ImagePath);
    public bool IsImageAttachment => HasStoredAttachment && IsImageContent(Receipt.ContentType, Receipt.ImagePath);
    public bool IsPdfAttachment => HasStoredAttachment && IsPdfContent(Receipt.ContentType, Receipt.ImagePath);
    public bool HasAttachmentPreview => HasStoredAttachment && (IsImageAttachment || IsPdfAttachment);
    public bool CanOpenAttachment => HasStoredAttachment;
    public string PreviewImagePath => IsImageAttachment ? Receipt.ImagePath : string.Empty;
    public string AttachmentPreviewDisplay
    {
        get
        {
            if (!HasStoredAttachment)
            {
                return "Attachment file is missing";
            }

            if (IsImageAttachment)
            {
                return "Stored image preview";
            }

            if (IsPdfAttachment)
            {
                return "Stored PDF attachment";
            }

            return "Stored attachment";
        }
    }

    public string TransactionLinkDisplay => LinkedTransaction is null
        ? "No transaction draft yet"
        : $"{LinkedTransaction.DateDisplay} | {LinkedTransaction.AmountDisplay} | {LinkedTransaction.StatusLabel}";
    public string DraftReadinessDisplay
    {
        get
        {
            if (HasLinkedTransaction)
            {
                return "Linked transaction draft exists";
            }

            if (HasDraftRequiredFields)
            {
                return "Ready to create transaction draft";
            }

            var missing = new List<string>();

            if (!Receipt.ExtractedDate.HasValue)
            {
                missing.Add("date");
            }

            if (string.IsNullOrWhiteSpace(Receipt.ExtractedMerchant))
            {
                missing.Add("merchant");
            }

            if (!Receipt.ExtractedAmountChf.HasValue || Receipt.ExtractedAmountChf.Value <= 0m)
            {
                missing.Add("amount");
            }

            return $"Needs {string.Join(", ", missing)}";
        }
    }

    private static bool IsImageContent(string contentType, string path)
    {
        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".heic";
    }

    private static bool IsPdfContent(string contentType, string path)
    {
        return contentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    }
}
