using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.ViewModels;

public sealed class ReceiptsViewModel : ViewModelBase
{
    private readonly IReceiptCaptureService _receiptService;
    private readonly IReceiptAttachmentStorageService _attachmentStorage;
    private readonly IFinanceWorkspaceService _workspace;
    private readonly ICategoryLearningService _categoryLearningService;
    private readonly TransactionReviewNavigationState _transactionNavigationState;
    private readonly IReceiptOcrParserService _ocrParser;
    private readonly IReceiptOcrProvider _ocrProvider;
    private Guid? _editingReceiptId;
    private ReceiptOcrSuggestion? _ocrSuggestion;
    private string _fileName = string.Empty;
    private string _imagePath = string.Empty;
    private string _contentType = string.Empty;
    private string _originalSourceRef = string.Empty;
    private string _merchant = string.Empty;
    private string _amountText = string.Empty;
    private string _dateText = string.Empty;
    private string _confidenceText = string.Empty;
    private string _ocrText = string.Empty;
    private string _notes = string.Empty;
    private string _selectedReviewStatus = ReviewStatus.Pending.ToString();
    private string _feedback = string.Empty;
    private bool _isImportingReceipt;
    private bool _showStorageDetails;
    private bool _isCloudSyncing;

    public ReceiptsViewModel()
        : this(
            ReceiptCaptureService.Instance,
            ReceiptAttachmentStorageService.Instance,
            FinanceWorkspaceService.Instance,
            CategoryLearningService.Instance,
            TransactionReviewNavigationState.Instance,
            ReceiptOcrParserService.Instance,
            LocalSidecarReceiptOcrProvider.Instance)
    {
    }

    public ReceiptsViewModel(IReceiptCaptureService receiptService)
        : this(
            receiptService,
            ReceiptAttachmentStorageService.Instance,
            FinanceWorkspaceService.Instance,
            CategoryLearningService.Instance,
            TransactionReviewNavigationState.Instance,
            ReceiptOcrParserService.Instance,
            LocalSidecarReceiptOcrProvider.Instance)
    {
    }

    public ReceiptsViewModel(
        IReceiptCaptureService receiptService,
        IReceiptAttachmentStorageService attachmentStorage)
        : this(
            receiptService,
            attachmentStorage,
            FinanceWorkspaceService.Instance,
            CategoryLearningService.Instance,
            TransactionReviewNavigationState.Instance,
            ReceiptOcrParserService.Instance,
            LocalSidecarReceiptOcrProvider.Instance)
    {
    }

    public ReceiptsViewModel(
        IReceiptCaptureService receiptService,
        IReceiptAttachmentStorageService attachmentStorage,
        IFinanceWorkspaceService workspace,
        ICategoryLearningService categoryLearningService,
        TransactionReviewNavigationState transactionNavigationState,
        IReceiptOcrParserService ocrParser,
        IReceiptOcrProvider ocrProvider)
    {
        _receiptService = receiptService;
        _attachmentStorage = attachmentStorage;
        _workspace = workspace;
        _categoryLearningService = categoryLearningService;
        _transactionNavigationState = transactionNavigationState;
        _ocrParser = ocrParser;
        _ocrProvider = ocrProvider;
        ReceiptItems = new ObservableCollection<ReceiptReviewItem>();
        ReviewStatusOptions = new[]
        {
            ReviewStatus.Pending.ToString(),
            ReviewStatus.NeedsReview.ToString(),
            ReviewStatus.Approved.ToString(),
            ReviewStatus.Excluded.ToString()
        };
        PickReceiptFileCommand = new Command(async () => await PickReceiptFileAsync());
        CaptureReceiptPhotoCommand = new Command(async () => await CaptureReceiptPhotoAsync());
        ExtractOcrTextCommand = new Command(async () => await ExtractOcrTextAsync());
        AnalyzeOcrTextCommand = new Command(AnalyzeOcrText);
        ApplyOcrSuggestionCommand = new Command(ApplyOcrSuggestion);
        PushReceiptsCommand = new Command(async () => await PushReceiptsAsync());
        PullReceiptsCommand = new Command(async () => await PullReceiptsAsync());
        ToggleStorageDetailsCommand = new Command(ToggleStorageDetails);
        SaveReceiptCommand = new Command(SaveReceipt);
        NewReceiptCommand = new Command(NewReceipt);
        EditReceiptCommand = new Command<Receipt>(BeginEdit);
        CreateTransactionDraftCommand = new Command<Receipt>(CreateTransactionDraft);
        OpenAttachmentCommand = new Command<ReceiptReviewItem>(async item => await OpenAttachmentAsync(item));
        OpenLinkedTransactionCommand = new Command<ReceiptReviewItem>(async item => await OpenLinkedTransactionAsync(item));
        MarkPendingCommand = new Command<Receipt>(receipt => SetStatus(receipt, ReviewStatus.Pending, "Receipt moved back to pending."));
        MarkNeedsReviewCommand = new Command<Receipt>(receipt => SetStatus(receipt, ReviewStatus.NeedsReview, "Receipt flagged for review."));
        MarkReviewedCommand = new Command<Receipt>(receipt => SetStatus(receipt, ReviewStatus.Approved, "Receipt marked reviewed."));
        ExcludeReceiptCommand = new Command<Receipt>(receipt => SetStatus(receipt, ReviewStatus.Excluded, "Receipt excluded."));
        DeleteReceiptCommand = new Command<Receipt>(DeleteReceipt);
        receiptService.ReceiptsChanged += (_, _) => RefreshReceipts();
        workspace.TransactionsChanged += (_, _) => RefreshReceipts();
        RefreshReceipts();
    }

    public ObservableCollection<ReceiptReviewItem> ReceiptItems { get; }
    public IReadOnlyList<string> ReviewStatusOptions { get; }
    public ICommand PickReceiptFileCommand { get; }
    public ICommand CaptureReceiptPhotoCommand { get; }
    public ICommand ExtractOcrTextCommand { get; }
    public ICommand AnalyzeOcrTextCommand { get; }
    public ICommand ApplyOcrSuggestionCommand { get; }
    public ICommand PushReceiptsCommand { get; }
    public ICommand PullReceiptsCommand { get; }
    public ICommand ToggleStorageDetailsCommand { get; }
    public ICommand SaveReceiptCommand { get; }
    public ICommand NewReceiptCommand { get; }
    public ICommand EditReceiptCommand { get; }
    public ICommand CreateTransactionDraftCommand { get; }
    public ICommand OpenAttachmentCommand { get; }
    public ICommand OpenLinkedTransactionCommand { get; }
    public ICommand MarkPendingCommand { get; }
    public ICommand MarkNeedsReviewCommand { get; }
    public ICommand MarkReviewedCommand { get; }
    public ICommand ExcludeReceiptCommand { get; }
    public ICommand DeleteReceiptCommand { get; }

    public string EditorTitle => _editingReceiptId is null ? "New Receipt Capture" : "Edit Receipt Capture";
    public string ReceiptSummary => ReceiptItems.Count == 1
        ? "1 receipt capture"
        : $"{ReceiptItems.Count} receipt captures";
    public string ReviewSummary
    {
        get
        {
            var pending = ReceiptItems.Count(item => item.Receipt.ReviewStatus == ReviewStatus.Pending);
            var needsReview = ReceiptItems.Count(item => item.Receipt.ReviewStatus == ReviewStatus.NeedsReview);
            var reviewed = ReceiptItems.Count(item => item.Receipt.ReviewStatus == ReviewStatus.Approved);
            var linked = ReceiptItems.Count(item => item.HasLinkedTransaction);

            return $"{pending} pending, {needsReview} needs review, {reviewed} reviewed, {linked} linked";
        }
    }

    public string StorePath => _receiptService.StorePath;
    public string CloudStorePath => _receiptService.CloudStorePath;
    public string SyncStatus => _receiptService.SyncStatus;
    public string AttachmentStorePath => _attachmentStorage.AttachmentDirectory;
    public string AttachmentCloudRootPath => _receiptService.AttachmentCloudRootPath;
    public string OcrJobCloudRootPath => _receiptService.OcrJobCloudRootPath;
    public bool HasReceipts => ReceiptItems.Count > 0;
    public bool HasNoReceipts => !HasReceipts;
    public bool CanImportReceipt => !IsImportingReceipt;
    public bool CanExtractOcrText => !IsImportingReceipt && !string.IsNullOrWhiteSpace(ImagePath);
    public bool CanRunCloudSync => !IsCloudSyncing;
    public string OcrProviderStatus => $"{_ocrProvider.ProviderName}: {_ocrProvider.Status}";
    public bool HasOcrSuggestion => _ocrSuggestion is not null;
    public string OcrSuggestionSummary => _ocrSuggestion?.Summary ?? "No OCR suggestion yet";
    public string OcrSuggestionMerchant => _ocrSuggestion?.MerchantDisplay ?? "Merchant pending";
    public string OcrSuggestionDate => _ocrSuggestion?.DateDisplay ?? "Date pending";
    public string OcrSuggestionAmount => _ocrSuggestion?.AmountDisplay ?? "Amount pending";
    public string OcrSuggestionConfidence => _ocrSuggestion?.ConfidenceDisplay ?? "0.00";
    public string OcrSuggestionSignals => _ocrSuggestion?.SignalDisplay ?? "No parser signals";
    public bool ShowStorageDetails
    {
        get => _showStorageDetails;
        private set
        {
            if (SetProperty(ref _showStorageDetails, value))
            {
                OnPropertyChanged(nameof(StorageDetailsButtonText));
            }
        }
    }

    public string StorageDetailsButtonText => ShowStorageDetails
        ? "Hide Storage Details"
        : "Show Storage Details";

    public bool IsImportingReceipt
    {
        get => _isImportingReceipt;
        private set
        {
            if (SetProperty(ref _isImportingReceipt, value))
            {
                OnPropertyChanged(nameof(CanImportReceipt));
                OnPropertyChanged(nameof(CanExtractOcrText));
            }
        }
    }

    public bool IsCloudSyncing
    {
        get => _isCloudSyncing;
        private set
        {
            if (SetProperty(ref _isCloudSyncing, value))
            {
                OnPropertyChanged(nameof(CanRunCloudSync));
            }
        }
    }

    public string FileName
    {
        get => _fileName;
        set => SetProperty(ref _fileName, value);
    }

    public string ImagePath
    {
        get => _imagePath;
        set
        {
            if (SetProperty(ref _imagePath, value))
            {
                OnPropertyChanged(nameof(CanExtractOcrText));
            }
        }
    }

    public string ContentType
    {
        get => _contentType;
        set => SetProperty(ref _contentType, value);
    }

    public string OriginalSourceRef
    {
        get => _originalSourceRef;
        set => SetProperty(ref _originalSourceRef, value);
    }

    public string Merchant
    {
        get => _merchant;
        set => SetProperty(ref _merchant, value);
    }

    public string AmountText
    {
        get => _amountText;
        set => SetProperty(ref _amountText, value);
    }

    public string DateText
    {
        get => _dateText;
        set => SetProperty(ref _dateText, value);
    }

    public string ConfidenceText
    {
        get => _confidenceText;
        set => SetProperty(ref _confidenceText, value);
    }

    public string OcrText
    {
        get => _ocrText;
        set
        {
            if (SetProperty(ref _ocrText, value))
            {
                ClearOcrSuggestion();
            }
        }
    }

    public string Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public string SelectedReviewStatus
    {
        get => _selectedReviewStatus;
        set => SetProperty(ref _selectedReviewStatus, value);
    }

    public string Feedback
    {
        get => _feedback;
        private set
        {
            if (SetProperty(ref _feedback, value))
            {
                OnPropertyChanged(nameof(HasFeedback));
            }
        }
    }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(Feedback);

    private void RefreshReceipts()
    {
        var transactionsByReceipt = _workspace.Transactions
            .Where(transaction => transaction.ReceiptId.HasValue)
            .GroupBy(transaction => transaction.ReceiptId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(transaction => transaction.CreatedAt)
                    .First());

        ReceiptItems.Clear();

        foreach (var receipt in _receiptService.Receipts.OrderByDescending(receipt => receipt.CreatedAt))
        {
            transactionsByReceipt.TryGetValue(receipt.Id, out var linkedTransaction);
            ReceiptItems.Add(new ReceiptReviewItem(receipt, linkedTransaction));
        }

        OnPropertyChanged(nameof(ReceiptSummary));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(HasReceipts));
        OnPropertyChanged(nameof(HasNoReceipts));
        OnPropertyChanged(nameof(StorePath));
        OnPropertyChanged(nameof(CloudStorePath));
        OnPropertyChanged(nameof(SyncStatus));
        OnPropertyChanged(nameof(AttachmentStorePath));
        OnPropertyChanged(nameof(AttachmentCloudRootPath));
        OnPropertyChanged(nameof(OcrJobCloudRootPath));
    }

    private async Task PickReceiptFileAsync()
    {
        if (IsImportingReceipt)
        {
            return;
        }

        try
        {
            IsImportingReceipt = true;
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Import receipt",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = new[] { ".jpg", ".jpeg", ".png", ".heic", ".pdf" },
                    [DevicePlatform.Android] = new[] { "image/jpeg", "image/png", "image/heic", "application/pdf" },
                    [DevicePlatform.iOS] = new[] { "public.jpeg", "public.png", "public.heic", "com.adobe.pdf" },
                    [DevicePlatform.MacCatalyst] = new[] { "public.jpeg", "public.png", "public.heic", "com.adobe.pdf" }
                })
            });

            if (result is null)
            {
                Feedback = "Receipt import cancelled.";
                return;
            }

            await ImportAttachmentAsync(result, "Picked file");
        }
        catch (Exception ex)
        {
            Feedback = $"Receipt import failed: {ex.Message}";
        }
        finally
        {
            IsImportingReceipt = false;
        }
    }

    private async Task CaptureReceiptPhotoAsync()
    {
        if (IsImportingReceipt)
        {
            return;
        }

        try
        {
            IsImportingReceipt = true;

            if (!MediaPicker.Default.IsCaptureSupported)
            {
                Feedback = "Camera capture is not available on this device.";
                return;
            }

            var result = await MediaPicker.Default.CapturePhotoAsync();

            if (result is null)
            {
                Feedback = "Receipt capture cancelled.";
                return;
            }

            await ImportAttachmentAsync(result, "Camera capture");
        }
        catch (FeatureNotSupportedException)
        {
            Feedback = "Camera capture is not available on this device.";
        }
        catch (PermissionException)
        {
            Feedback = "Camera permission is required to capture a receipt photo.";
        }
        catch (Exception ex)
        {
            Feedback = $"Receipt capture failed: {ex.Message}";
        }
        finally
        {
            IsImportingReceipt = false;
        }
    }

    private async Task ImportAttachmentAsync(FileResult file, string sourceLabel)
    {
        var imported = await _attachmentStorage.CopyIntoAppStorageAsync(file, sourceLabel);

        if (imported is null)
        {
            Feedback = "No receipt attachment was imported.";
            return;
        }

        var receipt = _receiptService.SaveReceipt(
            null,
            imported.FileName,
            imported.StoredPath,
            imported.ContentType,
            imported.SourceRef,
            string.Empty,
            null,
            null,
            string.Empty,
            null,
            string.Empty,
            ReviewStatus.NeedsReview);

        if (receipt is null)
        {
            Feedback = "Receipt attachment was copied, but metadata could not be saved.";
            return;
        }

        RefreshReceipts();
        BeginEdit(receipt);
        Feedback = $"Imported {imported.OriginalFileName}.";
    }

    private void AnalyzeOcrText()
    {
        if (string.IsNullOrWhiteSpace(OcrText))
        {
            Feedback = "Paste OCR text before analyzing.";
            ClearOcrSuggestion();
            return;
        }

        OcrSuggestion = _ocrParser.BuildSuggestion(OcrText, FileName);
        Feedback = $"OCR suggestion ready: {OcrSuggestionSummary}.";
    }

    private async Task ExtractOcrTextAsync()
    {
        if (IsImportingReceipt)
        {
            return;
        }

        try
        {
            IsImportingReceipt = true;
            var result = await _ocrProvider.ExtractTextAsync(BuildEditorReceiptSnapshot());

            if (!result.Succeeded || !result.HasText)
            {
                Feedback = result.Message;
                return;
            }

            OcrText = result.ExtractedText;
            OcrSuggestion = _ocrParser.BuildSuggestion(OcrText, FileName);
            ConfidenceText = result.Confidence?.ToString("0.##", CultureInfo.CurrentCulture)
                ?? ConfidenceText;
            Feedback = $"{result.Message} Suggestion ready.";
        }
        catch (Exception ex)
        {
            Feedback = $"OCR extraction failed: {ex.Message}";
        }
        finally
        {
            IsImportingReceipt = false;
        }
    }

    private void ApplyOcrSuggestion()
    {
        if (_ocrSuggestion is null)
        {
            Feedback = "Analyze OCR text before applying a suggestion.";
            return;
        }

        if (_ocrSuggestion.HasMerchant)
        {
            Merchant = _ocrSuggestion.Merchant;
        }

        if (_ocrSuggestion.HasDate)
        {
            DateText = _ocrSuggestion.Date!.Value.ToString("yyyy-MM-dd");
        }

        if (_ocrSuggestion.HasAmount)
        {
            AmountText = _ocrSuggestion.AmountChf!.Value.ToString("0.##", CultureInfo.CurrentCulture);
        }

        ConfidenceText = _ocrSuggestion.Confidence.ToString("0.##", CultureInfo.CurrentCulture);
        SelectedReviewStatus = ReviewStatus.NeedsReview.ToString();
        Feedback = "OCR suggestion applied. Review the fields, then save.";
    }

    private Receipt BuildEditorReceiptSnapshot()
    {
        return new Receipt
        {
            Id = _editingReceiptId ?? Guid.NewGuid(),
            FileName = FileName,
            ImagePath = ImagePath,
            ContentType = ContentType,
            OriginalSourceRef = OriginalSourceRef,
            OcrText = OcrText,
            ExtractedMerchant = Merchant,
            ExtractedAmountChf = TryParseOptionalMoney(AmountText, out var amount) ? amount : null,
            ExtractedDate = TryParseOptionalDate(DateText, out var date) ? date : null,
            ExtractionConfidence = TryParseOptionalConfidence(ConfidenceText, out var confidence) ? confidence : null,
            Notes = Notes,
            ReviewStatus = Enum.TryParse<ReviewStatus>(SelectedReviewStatus, out var reviewStatus)
                ? reviewStatus
                : ReviewStatus.Pending
        };
    }

    private void SaveReceipt()
    {
        if (!TryParseOptionalMoney(AmountText, out var amountChf))
        {
            Feedback = "Amount must be a valid CHF number.";
            return;
        }

        if (!TryParseOptionalDate(DateText, out var receiptDate))
        {
            Feedback = "Date must be blank or yyyy-MM-dd.";
            return;
        }

        if (!TryParseOptionalConfidence(ConfidenceText, out var confidence))
        {
            Feedback = "Confidence must be blank or a number between 0 and 1.";
            return;
        }

        if (!Enum.TryParse<ReviewStatus>(SelectedReviewStatus, out var reviewStatus))
        {
            reviewStatus = ReviewStatus.Pending;
        }

        var receipt = _receiptService.SaveReceipt(
            _editingReceiptId,
            FileName,
            ImagePath,
            ContentType,
            OriginalSourceRef,
            Merchant,
            amountChf,
            receiptDate,
            OcrText,
            confidence,
            Notes,
            reviewStatus);

        if (receipt is null)
        {
            Feedback = "Add a file name, file path, merchant, or note before saving.";
            return;
        }

        Feedback = _editingReceiptId is null
            ? $"Saved receipt capture for {receipt.Title}."
            : $"Updated receipt capture for {receipt.Title}.";
        NewReceipt(clearFeedback: false);
        RefreshReceipts();
    }

    private async Task PushReceiptsAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _receiptService.PushReceiptsToCloud();
            await Task.CompletedTask;
            Feedback = _receiptService.SyncStatus;
            RecordSyncSuccess("Push cloud", success);
            RefreshReceipts();
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
            OnPropertyChanged(nameof(CloudStorePath));
        }
    }

    private async Task PullReceiptsAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _receiptService.PullReceiptsFromCloud();
            await Task.CompletedTask;
            Feedback = _receiptService.SyncStatus;
            RecordSyncSuccess("Pull cloud", success);
            RefreshReceipts();
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
            OnPropertyChanged(nameof(CloudStorePath));
        }
    }

    private bool TryBeginCloudSync()
    {
        if (IsCloudSyncing)
        {
            Feedback = "Cloud sync is already running.";
            return false;
        }

        IsCloudSyncing = true;
        return true;
    }

    private void EndCloudSync()
    {
        IsCloudSyncing = false;
    }

    private void RecordSyncSuccess(string operation, bool success)
    {
        if (success)
        {
            SyncMetadataService.Instance.RecordSuccess("Receipts", operation, _receiptService.SyncStatus);
        }
    }

    private void ToggleStorageDetails()
    {
        ShowStorageDetails = !ShowStorageDetails;
    }

    private void NewReceipt()
    {
        NewReceipt(clearFeedback: true);
    }

    private void NewReceipt(bool clearFeedback)
    {
        _editingReceiptId = null;
        FileName = string.Empty;
        ImagePath = string.Empty;
        ContentType = string.Empty;
        OriginalSourceRef = string.Empty;
        Merchant = string.Empty;
        AmountText = string.Empty;
        DateText = string.Empty;
        ConfidenceText = string.Empty;
        OcrText = string.Empty;
        Notes = string.Empty;
        SelectedReviewStatus = ReviewStatus.Pending.ToString();
        OcrSuggestion = null;

        if (clearFeedback)
        {
            Feedback = string.Empty;
        }

        OnPropertyChanged(nameof(EditorTitle));
    }

    private void BeginEdit(Receipt? receipt)
    {
        if (receipt is null)
        {
            return;
        }

        _editingReceiptId = receipt.Id;
        FileName = receipt.FileName;
        ImagePath = receipt.ImagePath;
        ContentType = receipt.ContentType;
        OriginalSourceRef = receipt.OriginalSourceRef ?? string.Empty;
        Merchant = receipt.ExtractedMerchant ?? string.Empty;
        AmountText = receipt.ExtractedAmountChf?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty;
        DateText = receipt.ExtractedDate?.ToString("yyyy-MM-dd") ?? string.Empty;
        ConfidenceText = receipt.ExtractionConfidence?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty;
        OcrText = receipt.OcrText ?? string.Empty;
        Notes = receipt.Notes ?? string.Empty;
        SelectedReviewStatus = receipt.ReviewStatus.ToString();
        OcrSuggestion = null;
        Feedback = $"Editing {receipt.Title}.";
        OnPropertyChanged(nameof(EditorTitle));
    }

    private void SetStatus(Receipt? receipt, ReviewStatus reviewStatus, string feedback)
    {
        if (receipt is null)
        {
            return;
        }

        if (_receiptService.SetReviewStatus(receipt.Id, reviewStatus))
        {
            Feedback = feedback;
            RefreshReceipts();
        }
    }

    private void CreateTransactionDraft(Receipt? receipt)
    {
        if (receipt is null)
        {
            return;
        }

        if (_workspace.Transactions.Any(transaction => transaction.ReceiptId == receipt.Id))
        {
            Feedback = "This receipt already has a linked transaction draft.";
            RefreshReceipts();
            return;
        }

        if (receipt.ExtractedDate is null ||
            string.IsNullOrWhiteSpace(receipt.ExtractedMerchant) ||
            receipt.ExtractedAmountChf is null ||
            receipt.ExtractedAmountChf <= 0m)
        {
            Feedback = "Add date, merchant, and a positive amount before creating a transaction draft.";
            BeginEdit(receipt);
            return;
        }

        var merchant = receipt.ExtractedMerchant.Trim();
        var description = $"Receipt: {merchant}";
        var categorySuggestion = _categoryLearningService.SuggestCategory(
            string.Empty,
            description,
            merchant,
            _workspace.Categories);
        var confidence = receipt.ExtractionConfidence ?? categorySuggestion.Confidence;
        var transaction = _workspace.AddReceiptDraft(
            receipt.ExtractedDate.Value,
            description,
            merchant,
            receipt.ExtractedAmountChf.Value,
            categorySuggestion.Category,
            receipt.Id,
            receipt.OriginalSourceRef ?? receipt.AttachmentDisplay,
            confidence);

        if (transaction is null)
        {
            Feedback = "This receipt already has a linked transaction draft.";
            RefreshReceipts();
            return;
        }

        _receiptService.SetReviewStatus(receipt.Id, ReviewStatus.Approved);
        Feedback = $"Created inbox draft for {transaction.CounterpartyDisplay}.";
        RefreshReceipts();
    }

    private async Task OpenAttachmentAsync(ReceiptReviewItem? item)
    {
        if (item is null || !item.CanOpenAttachment)
        {
            Feedback = "Attachment file is not available.";
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest(
                item.AttachmentDisplay,
                new ReadOnlyFile(item.Receipt.ImagePath)));
            Feedback = $"Opened {item.AttachmentDisplay}.";
        }
        catch (Exception ex)
        {
            Feedback = $"Could not open attachment: {ex.Message}";
        }
    }

    private async Task OpenLinkedTransactionAsync(ReceiptReviewItem? item)
    {
        if (item?.LinkedTransaction is null)
        {
            Feedback = "No linked transaction is available.";
            return;
        }

        try
        {
            _transactionNavigationState.RequestFocus(item.LinkedTransaction.Id);
            await Shell.Current.GoToAsync("//transactions");
        }
        catch (Exception ex)
        {
            Feedback = $"Could not open linked transaction: {ex.Message}";
        }
    }

    private void DeleteReceipt(Receipt? receipt)
    {
        if (receipt is null)
        {
            return;
        }

        if (_workspace.Transactions.Any(transaction => transaction.ReceiptId == receipt.Id))
        {
            Feedback = "Delete the linked transaction before deleting this receipt.";
            RefreshReceipts();
            return;
        }

        if (_receiptService.DeleteReceipt(receipt.Id))
        {
            _attachmentStorage.TryDeleteStoredAttachment(receipt.ImagePath);
            Feedback = $"Deleted receipt capture for {receipt.Title}.";
            if (_editingReceiptId == receipt.Id)
            {
                NewReceipt(clearFeedback: false);
            }

            RefreshReceipts();
        }
    }

    private static bool TryParseOptionalMoney(string value, out decimal? amount)
    {
        amount = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) &&
            !decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out parsed))
        {
            return false;
        }

        amount = parsed;
        return true;
    }

    private static bool TryParseOptionalDate(string value, out DateOnly? date)
    {
        date = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!DateOnly.TryParse(value.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed) &&
            !DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }

    private static bool TryParseOptionalConfidence(string value, out decimal? confidence)
    {
        confidence = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) &&
            !decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out parsed))
        {
            return false;
        }

        if (parsed < 0m || parsed > 1m)
        {
            return false;
        }

        confidence = parsed;
        return true;
    }

    private ReceiptOcrSuggestion? OcrSuggestion
    {
        get => _ocrSuggestion;
        set
        {
            if (SetProperty(ref _ocrSuggestion, value))
            {
                OnPropertyChanged(nameof(HasOcrSuggestion));
                OnPropertyChanged(nameof(OcrSuggestionSummary));
                OnPropertyChanged(nameof(OcrSuggestionMerchant));
                OnPropertyChanged(nameof(OcrSuggestionDate));
                OnPropertyChanged(nameof(OcrSuggestionAmount));
                OnPropertyChanged(nameof(OcrSuggestionConfidence));
                OnPropertyChanged(nameof(OcrSuggestionSignals));
            }
        }
    }

    private void ClearOcrSuggestion()
    {
        if (_ocrSuggestion is not null)
        {
            OcrSuggestion = null;
        }
    }
}
