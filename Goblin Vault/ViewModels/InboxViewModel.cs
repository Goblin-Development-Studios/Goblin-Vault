using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.ViewModels;

public sealed class InboxViewModel : ViewModelBase
{
    private readonly IFinanceWorkspaceService _workspace;
    private readonly ITransactionImportService _transactionImportService;
    private TransactionImportResult? _pendingImport;
    private ImportSourcePreset? _selectedImportSourcePreset;
    private string _lastAction = string.Empty;
    private string _importSummary = string.Empty;
    private bool _isImporting;

    public InboxViewModel()
        : this(FinanceWorkspaceService.Instance, TransactionImportService.Instance)
    {
    }

    public InboxViewModel(
        IFinanceWorkspaceService workspace,
        ITransactionImportService transactionImportService)
    {
        _workspace = workspace;
        _transactionImportService = transactionImportService;
        Draft = new ManualTransactionViewModel(workspace);
        InboxTransactions = new ObservableCollection<Transaction>();
        ImportPreviewTransactions = new ObservableCollection<Transaction>();
        ImportHistory = workspace.ImportHistory;
        ImportSourcePresets = transactionImportService.Presets;
        _selectedImportSourcePreset = ImportSourcePresets.FirstOrDefault();
        PickImportFileCommand = new Command(async () => await PickImportFileAsync());
        ConfirmImportCommand = new Command(ConfirmImport);
        CancelImportCommand = new Command(CancelImport);
        UndoImportCommand = new Command<Guid>(UndoImport);
        ApproveCommand = new Command<Guid>(Approve);
        ExcludeCommand = new Command<Guid>(Exclude);
        workspace.Transactions.CollectionChanged += OnTransactionsChanged;
        workspace.ImportHistory.CollectionChanged += OnImportHistoryChanged;
        RefreshInbox();
    }

    public ManualTransactionViewModel Draft { get; }
    public ObservableCollection<Transaction> InboxTransactions { get; }
    public ObservableCollection<Transaction> ImportPreviewTransactions { get; }
    public ObservableCollection<ImportBatch> ImportHistory { get; }
    public IReadOnlyList<ImportSourcePreset> ImportSourcePresets { get; }
    public ICommand PickImportFileCommand { get; }
    public ICommand ConfirmImportCommand { get; }
    public ICommand CancelImportCommand { get; }
    public ICommand UndoImportCommand { get; }
    public ICommand ApproveCommand { get; }
    public ICommand ExcludeCommand { get; }

    public string LastAction
    {
        get => _lastAction;
        private set
        {
            if (SetProperty(ref _lastAction, value))
            {
                OnPropertyChanged(nameof(HasLastAction));
            }
        }
    }

    public bool HasLastAction => !string.IsNullOrWhiteSpace(LastAction);
    public string InboxSummary => $"{InboxTransactions.Count} waiting for review";

    public string ImportSummary
    {
        get => _importSummary;
        private set
        {
            if (SetProperty(ref _importSummary, value))
            {
                OnPropertyChanged(nameof(HasImportSummary));
            }
        }
    }

    public bool HasImportSummary => !string.IsNullOrWhiteSpace(ImportSummary);
    public bool HasPendingImport => _pendingImport is not null && ImportPreviewTransactions.Count > 0;
    public bool HasImportHistory => ImportHistory.Count > 0;
    public bool HasInboxTransactions => InboxTransactions.Count > 0;
    public bool HasNoInboxTransactions => !HasInboxTransactions;
    public string EmptyInboxMessage => "No transactions need review right now.";
    public bool CanPickImportFile => !IsImporting;
    public string PreviewSummary => _pendingImport is null
        ? "No import staged"
        : $"{_pendingImport.SourceName}: {_pendingImport.Summary}";
    public string SelectedPresetDescription => SelectedImportSourcePreset?.Description ?? string.Empty;

    public ImportSourcePreset? SelectedImportSourcePreset
    {
        get => _selectedImportSourcePreset;
        set
        {
            if (SetProperty(ref _selectedImportSourcePreset, value))
            {
                OnPropertyChanged(nameof(SelectedPresetDescription));
            }
        }
    }

    public bool IsImporting
    {
        get => _isImporting;
        private set
        {
            if (SetProperty(ref _isImporting, value))
            {
                OnPropertyChanged(nameof(CanPickImportFile));
            }
        }
    }

    private void OnTransactionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshInbox();
    }

    private void OnImportHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasImportHistory));
    }

    private void RefreshInbox()
    {
        InboxTransactions.Clear();

        foreach (var transaction in _workspace.Transactions.Where(transaction => transaction.CanApprove))
        {
            InboxTransactions.Add(transaction);
        }

        OnPropertyChanged(nameof(InboxSummary));
        OnPropertyChanged(nameof(HasInboxTransactions));
        OnPropertyChanged(nameof(HasNoInboxTransactions));
        OnPropertyChanged(nameof(EmptyInboxMessage));
    }

    private async Task PickImportFileAsync()
    {
        if (IsImporting)
        {
            return;
        }

        try
        {
            IsImporting = true;
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Import transactions",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = new[] { ".csv", ".txt" },
                    [DevicePlatform.Android] = new[] { "text/csv", "text/comma-separated-values", "text/plain" },
                    [DevicePlatform.iOS] = new[] { "public.comma-separated-values-text", "public.plain-text" },
                    [DevicePlatform.MacCatalyst] = new[] { "public.comma-separated-values-text", "public.plain-text" }
                })
            });

            if (result is null)
            {
                return;
            }

            await using var stream = await result.OpenReadAsync();
            var importResult = await _transactionImportService.ImportCsvAsync(
                stream,
                result.FileName,
                SelectedImportSourcePreset ?? ImportSourcePresets.First(),
                _workspace.Categories,
                _workspace.Transactions);

            StageImport(importResult);
        }
        catch (Exception ex)
        {
            ImportSummary = $"Import failed: {ex.Message}";
        }
        finally
        {
            IsImporting = false;
        }
    }

    private void StageImport(TransactionImportResult importResult)
    {
        _pendingImport = importResult.HasError || importResult.RowsImported == 0
            ? null
            : importResult;
        ImportPreviewTransactions.Clear();

        foreach (var transaction in importResult.Transactions)
        {
            ImportPreviewTransactions.Add(transaction);
        }

        ImportSummary = importResult.HasError
            ? importResult.ErrorMessage
            : $"Preview ready: {importResult.Summary}";
        RefreshImportState();
    }

    private void ConfirmImport()
    {
        if (_pendingImport is null)
        {
            ImportSummary = "Pick a file before confirming an import.";
            return;
        }

        var added = _workspace.AddImportedTransactions(_pendingImport.Transactions);
        _workspace.AddImportBatch(_pendingImport.ToImportBatch(added));
        ImportSummary = $"Confirmed {added} imported transactions.";
        _pendingImport = null;
        ImportPreviewTransactions.Clear();
        RefreshImportState();
    }

    private void CancelImport()
    {
        _pendingImport = null;
        ImportPreviewTransactions.Clear();
        ImportSummary = "Import preview cleared.";
        RefreshImportState();
    }

    private void UndoImport(Guid importBatchId)
    {
        if (importBatchId == Guid.Empty)
        {
            ImportSummary = "Choose an import to undo.";
            return;
        }

        var removedCount = _workspace.UndoImportBatch(importBatchId);
        ImportSummary = removedCount == 0
            ? "Import history entry removed. No matching transactions were found."
            : $"Undid import and removed {removedCount} transactions.";
        RefreshImportState();
    }

    private void RefreshImportState()
    {
        OnPropertyChanged(nameof(HasPendingImport));
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(HasImportHistory));
    }

    private void Approve(Guid transactionId)
    {
        if (_workspace.ApproveTransaction(transactionId))
        {
            LastAction = "Transaction approved. Category rule learned.";
        }
    }

    private void Exclude(Guid transactionId)
    {
        if (_workspace.SetReviewStatus(transactionId, ReviewStatus.Excluded))
        {
            LastAction = "Transaction excluded from review.";
        }
    }
}
