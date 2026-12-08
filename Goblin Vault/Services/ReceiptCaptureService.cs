using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class ReceiptCaptureService : IReceiptCaptureService
{
    private readonly IReceiptRepository _localRepository;
    private readonly IReceiptRepository _cloudRepository;
    private readonly FirebaseRealtimeDatabaseSettings _firebaseSettings;
    private readonly List<Receipt> _receipts;

    public static IReceiptCaptureService Instance => Goblin_Vault.Services.AccountData.Get<IReceiptCaptureService>(() => new ReceiptCaptureService(
        JsonReceiptRepository.Instance,
        FirebaseReceiptRepository.Instance,
        FirebaseRealtimeDatabaseSettings.Instance));

    public ReceiptCaptureService(IReceiptRepository repository)
        : this(repository, repository, FirebaseRealtimeDatabaseSettings.Instance)
    {
    }

    public ReceiptCaptureService(
        IReceiptRepository localRepository,
        IReceiptRepository cloudRepository)
        : this(localRepository, cloudRepository, FirebaseRealtimeDatabaseSettings.Instance)
    {
    }

    public ReceiptCaptureService(
        IReceiptRepository localRepository,
        IReceiptRepository cloudRepository,
        FirebaseRealtimeDatabaseSettings firebaseSettings)
    {
        _localRepository = localRepository;
        _cloudRepository = cloudRepository;
        _firebaseSettings = firebaseSettings;
        _receipts = localRepository.LoadReceipts().Select(NormalizeReceipt).ToList();

        if (!localRepository.StoreExists)
        {
            SaveReceipts();
        }
    }

    public event EventHandler? ReceiptsChanged;

    public IReadOnlyList<Receipt> Receipts => _receipts;
    public string StorePath => _localRepository.StorePath;
    public string CloudStorePath => _cloudRepository.StorePath;
    public string AttachmentCloudRootPath => $"{_firebaseSettings.GetEffectiveRootPath(null)}/receiptAttachments";
    public string OcrJobCloudRootPath => $"{_firebaseSettings.GetEffectiveRootPath(null)}/receiptOcrJobs";
    public string LastError
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_localRepository.LastError))
            {
                return _localRepository.LastError;
            }

            if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
            {
                return _cloudRepository.LastError;
            }

            return string.Empty;
        }
    }

    public string SyncStatus { get; private set; } = "Receipts are saved locally.";

    public Receipt? SaveReceipt(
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
        ReviewStatus reviewStatus)
    {
        var trimmedFileName = fileName.Trim();
        var trimmedImagePath = imagePath.Trim();
        var trimmedMerchant = extractedMerchant.Trim();
        var trimmedNotes = notes.Trim();

        if (string.IsNullOrWhiteSpace(trimmedFileName) &&
            string.IsNullOrWhiteSpace(trimmedImagePath) &&
            string.IsNullOrWhiteSpace(trimmedMerchant) &&
            string.IsNullOrWhiteSpace(trimmedNotes))
        {
            return null;
        }

        var existing = receiptId.HasValue
            ? _receipts.FirstOrDefault(receipt => receipt.Id == receiptId.Value)
            : null;
        var savedReceiptId = existing?.Id ?? Guid.NewGuid();
        var saved = new Receipt
        {
            Id = savedReceiptId,
            ImagePath = trimmedImagePath,
            FileName = string.IsNullOrWhiteSpace(trimmedFileName)
                ? InferFileName(trimmedImagePath)
                : trimmedFileName,
            ContentType = string.IsNullOrWhiteSpace(contentType)
                ? InferContentType(trimmedImagePath, trimmedFileName)
                : contentType.Trim(),
            OriginalSourceRef = string.IsNullOrWhiteSpace(originalSourceRef)
                ? null
                : originalSourceRef.Trim(),
            CloudAttachmentPath = ResolveCloudAttachmentPath(existing, savedReceiptId, trimmedImagePath, trimmedFileName),
            OcrJobPath = ResolveOcrJobPath(existing, savedReceiptId),
            OcrText = string.IsNullOrWhiteSpace(ocrText)
                ? null
                : ocrText.Trim(),
            ExtractedDate = extractedDate,
            ExtractedMerchant = string.IsNullOrWhiteSpace(trimmedMerchant)
                ? null
                : trimmedMerchant,
            ExtractedAmountChf = extractedAmountChf,
            ExtractionConfidence = extractionConfidence,
            Notes = string.IsNullOrWhiteSpace(trimmedNotes)
                ? null
                : trimmedNotes,
            ReviewStatus = reviewStatus,
            CreatedAt = existing?.CreatedAt ?? DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now
        };

        if (existing is not null)
        {
            var index = _receipts.IndexOf(existing);
            _receipts[index] = saved;
        }
        else
        {
            _receipts.Add(saved);
        }

        SaveReceipts();
        ReceiptsChanged?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    public bool SetReviewStatus(Guid receiptId, ReviewStatus reviewStatus)
    {
        var receipt = _receipts.FirstOrDefault(item => item.Id == receiptId);

        if (receipt is null)
        {
            return false;
        }

        var updated = new Receipt
        {
            Id = receipt.Id,
            ImagePath = receipt.ImagePath,
            FileName = receipt.FileName,
            ContentType = receipt.ContentType,
            OriginalSourceRef = receipt.OriginalSourceRef,
            CloudAttachmentPath = receipt.CloudAttachmentPath,
            OcrJobPath = receipt.OcrJobPath,
            OcrText = receipt.OcrText,
            ExtractedDate = receipt.ExtractedDate,
            ExtractedMerchant = receipt.ExtractedMerchant,
            ExtractedAmountChf = receipt.ExtractedAmountChf,
            ExtractionConfidence = receipt.ExtractionConfidence,
            Notes = receipt.Notes,
            ReviewStatus = reviewStatus,
            CreatedAt = receipt.CreatedAt,
            UpdatedAt = DateTimeOffset.Now
        };
        var index = _receipts.IndexOf(receipt);
        _receipts[index] = updated;
        SaveReceipts();
        ReceiptsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool DeleteReceipt(Guid receiptId)
    {
        var receipt = _receipts.FirstOrDefault(item => item.Id == receiptId);

        if (receipt is null)
        {
            return false;
        }

        _receipts.Remove(receipt);
        SaveReceipts();
        ReceiptsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool PushReceiptsToCloud()
    {
        var snapshot = SortReceipts(_receipts);
        _cloudRepository.SaveReceipts(snapshot);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        SyncStatus = snapshot.Count == 1
            ? "1 receipt metadata record pushed to Firebase."
            : $"{snapshot.Count} receipt metadata records pushed to Firebase.";
        return true;
    }

    public bool PullReceiptsFromCloud()
    {
        var cloudReceipts = _cloudRepository.LoadReceipts();

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        ReplaceReceipts(MergeReceipts(_receipts, cloudReceipts));
        SaveReceipts();

        if (!string.IsNullOrWhiteSpace(_localRepository.LastError))
        {
            SyncStatus = _localRepository.LastError;
            return false;
        }

        _cloudRepository.SaveReceipts(_receipts);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        SyncStatus = cloudReceipts.Count == 0
            ? "Firebase had no receipt metadata; local receipts were kept and pushed."
            : $"{_receipts.Count} receipt metadata records synced from Firebase.";
        ReceiptsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void SaveReceipts()
    {
        _localRepository.SaveReceipts(SortReceipts(_receipts));
        SyncStatus = string.IsNullOrWhiteSpace(_localRepository.LastError)
            ? "Receipts are saved locally."
            : _localRepository.LastError;
    }

    private static Receipt NormalizeReceipt(Receipt receipt)
    {
        var fileName = string.IsNullOrWhiteSpace(receipt.FileName)
            ? InferFileName(receipt.ImagePath)
            : receipt.FileName;
        return new Receipt
        {
            Id = receipt.Id,
            ImagePath = receipt.ImagePath,
            FileName = fileName,
            ContentType = string.IsNullOrWhiteSpace(receipt.ContentType)
                ? InferContentType(receipt.ImagePath, receipt.FileName)
                : receipt.ContentType,
            OriginalSourceRef = string.IsNullOrWhiteSpace(receipt.OriginalSourceRef)
                ? null
                : receipt.OriginalSourceRef,
            CloudAttachmentPath = string.IsNullOrWhiteSpace(receipt.CloudAttachmentPath)
                ? BuildCloudAttachmentPath(receipt.Id, receipt.ImagePath, fileName)
                : receipt.CloudAttachmentPath,
            OcrJobPath = string.IsNullOrWhiteSpace(receipt.OcrJobPath)
                ? BuildOcrJobPath(receipt.Id)
                : receipt.OcrJobPath,
            OcrText = string.IsNullOrWhiteSpace(receipt.OcrText)
                ? null
                : receipt.OcrText,
            ExtractedDate = receipt.ExtractedDate,
            ExtractedMerchant = string.IsNullOrWhiteSpace(receipt.ExtractedMerchant)
                ? null
                : receipt.ExtractedMerchant,
            ExtractedAmountChf = receipt.ExtractedAmountChf,
            ExtractionConfidence = receipt.ExtractionConfidence,
            Notes = string.IsNullOrWhiteSpace(receipt.Notes)
                ? null
                : receipt.Notes,
            ReviewStatus = receipt.ReviewStatus,
            CreatedAt = receipt.CreatedAt,
            UpdatedAt = receipt.UpdatedAt == default ? receipt.CreatedAt : receipt.UpdatedAt
        };
    }

    private void ReplaceReceipts(IEnumerable<Receipt> receipts)
    {
        _receipts.Clear();
        _receipts.AddRange(SortReceipts(receipts.Select(NormalizeReceipt)));
    }

    private static IReadOnlyList<Receipt> MergeReceipts(
        IEnumerable<Receipt> localReceipts,
        IEnumerable<Receipt> cloudReceipts)
    {
        var merged = new Dictionary<Guid, Receipt>();

        foreach (var receipt in localReceipts.Concat(cloudReceipts).Select(NormalizeReceipt))
        {
            if (!merged.TryGetValue(receipt.Id, out var existing) ||
                receipt.UpdatedAt > existing.UpdatedAt)
            {
                merged[receipt.Id] = receipt;
            }
        }

        return SortReceipts(merged.Values);
    }

    private static IReadOnlyList<Receipt> SortReceipts(IEnumerable<Receipt> receipts)
    {
        return receipts
            .OrderByDescending(receipt => receipt.CreatedAt)
            .ThenBy(receipt => receipt.AttachmentDisplay)
            .ToArray();
    }

    private static string? ResolveCloudAttachmentPath(
        Receipt? existing,
        Guid receiptId,
        string imagePath,
        string fileName)
    {
        if (!string.IsNullOrWhiteSpace(existing?.CloudAttachmentPath))
        {
            return existing.CloudAttachmentPath;
        }

        return BuildCloudAttachmentPath(receiptId, imagePath, fileName);
    }

    private static string ResolveOcrJobPath(Receipt? existing, Guid receiptId)
    {
        return string.IsNullOrWhiteSpace(existing?.OcrJobPath)
            ? BuildOcrJobPath(receiptId)
            : existing.OcrJobPath!;
    }

    private static string? BuildCloudAttachmentPath(Guid receiptId, string imagePath, string fileName)
    {
        var attachmentName = string.IsNullOrWhiteSpace(fileName)
            ? InferFileName(imagePath)
            : fileName;

        if (string.IsNullOrWhiteSpace(attachmentName) ||
            attachmentName == "Receipt attachment")
        {
            return null;
        }

        return $"receiptAttachments/{receiptId:N}/{SanitizeCloudPathSegment(attachmentName)}";
    }

    private static string BuildOcrJobPath(Guid receiptId)
    {
        return $"receiptOcrJobs/{receiptId:N}";
    }

    private static string SanitizeCloudPathSegment(string value)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return string.Concat(value.Select(character =>
            invalidChars.Contains(character) || character is '/' or '\\'
                ? '_'
                : character));
    }

    private static string InferFileName(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return "Receipt attachment";
        }

        return Path.GetFileName(imagePath);
    }

    private static string InferContentType(string imagePath, string fileName)
    {
        var source = string.IsNullOrWhiteSpace(imagePath) ? fileName : imagePath;
        var extension = Path.GetExtension(source).ToLowerInvariant();

        return extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".heic" => "image/heic",
            ".pdf" => "application/pdf",
            _ => string.Empty
        };
    }
}

