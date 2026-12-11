using System.Collections.ObjectModel;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class FinanceWorkspaceService : IFinanceWorkspaceService
{
    private readonly ITransactionRepository _transactionRepository;
    private readonly IImportBatchRepository _importBatchRepository;
    private readonly ICategoryLearningService _categoryLearningService;
    private bool _isReloading;

    public static IFinanceWorkspaceService Instance => Goblin_Vault.Services.AccountData.Get<IFinanceWorkspaceService>(() => new FinanceWorkspaceService(
        FinanceSeedDataService.Instance,
        ConfiguredTransactionRepository.Instance,
        JsonImportBatchRepository.Instance,
        CategoryLearningService.Instance));

    public FinanceWorkspaceService(
        IFinanceSeedDataService seedData,
        ITransactionRepository transactionRepository,
        IImportBatchRepository importBatchRepository,
        ICategoryLearningService categoryLearningService)
    {
        _transactionRepository = transactionRepository;
        _importBatchRepository = importBatchRepository;
        _categoryLearningService = categoryLearningService;
        var persistedTransactions = transactionRepository.LoadTransactions(Categories);
        Transactions = new ObservableCollection<Transaction>(persistedTransactions ?? Array.Empty<Transaction>());
        ImportHistory = new ObservableCollection<ImportBatch>(
            importBatchRepository.LoadImportBatches()
                .OrderByDescending(importBatch => importBatch.CompletedAt ?? importBatch.StartedAt));
        Transactions.CollectionChanged += (_, _) =>
        {
            if (!_isReloading)
            {
                PersistAndNotify();
            }
        };
        var categories = Categories;
        PersonalFinances.Instance.Changed += (_, _) => {
            if (ReferenceEquals(categories, Categories)) return;
            categories = Categories;
            RefreshCategories();
        };
    }

    public event EventHandler? TransactionsChanged;

    public IReadOnlyList<Category> Categories => PersonalFinances.Instance.Profile.Categories;
    private void RefreshCategories()
    {
        _isReloading = true;
        try
        {
            for (var i = 0; i < Transactions.Count; i++)
                Transactions[i] = StoredTransactionRecord.FromTransaction(Transactions[i]).ToTransaction(Categories);
        }
        finally { _isReloading = false; }
        TransactionsChanged?.Invoke(this, EventArgs.Empty);
    }
    public ObservableCollection<Transaction> Transactions { get; }
    public ObservableCollection<ImportBatch> ImportHistory { get; }
    public int InboxCount => Transactions.Count(transaction => transaction.CanApprove);
    public int ApprovedCount => Transactions.Count(transaction => transaction.ReviewStatus == ReviewStatus.Approved);
    public int ManualDraftCount => Transactions.Count(transaction => transaction.SourceType == SourceType.Manual);
    public string StorePath => _transactionRepository.StorePath;
    public string PersistenceStatus => _transactionRepository.Status;

    public void PersistTransactions()
    {
        PersistAndNotify();
    }

    public bool ReloadTransactions()
    {
        var loadedTransactions = _transactionRepository.LoadTransactions(Categories);

        if (loadedTransactions is null)
        {
            return false;
        }

        _isReloading = true;

        try
        {
            Transactions.Clear();

            foreach (var transaction in loadedTransactions)
            {
                Transactions.Add(transaction);
            }
        }
        finally
        {
            _isReloading = false;
        }

        TransactionsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public int AddImportedTransactions(IEnumerable<Transaction> transactions)
    {
        var snapshot = transactions.ToArray();

        if (snapshot.Length == 0)
        {
            return 0;
        }

        _isReloading = true;

        try
        {
            foreach (var transaction in snapshot.Reverse())
            {
                Transactions.Insert(0, transaction);
            }
        }
        finally
        {
            _isReloading = false;
        }

        PersistAndNotify();
        return snapshot.Length;
    }

    public void AddImportBatch(ImportBatch importBatch)
    {
        ImportHistory.Insert(0, importBatch);

        while (ImportHistory.Count > 20)
        {
            ImportHistory.RemoveAt(ImportHistory.Count - 1);
        }

        _importBatchRepository.SaveImportBatches(ImportHistory);
    }

    public int UndoImportBatch(Guid importBatchId)
    {
        var transactionsToRemove = Transactions
            .Where(transaction => transaction.ImportBatchId == importBatchId)
            .ToArray();
        var importBatch = ImportHistory.FirstOrDefault(batch => batch.Id == importBatchId);

        _isReloading = true;

        try
        {
            foreach (var transaction in transactionsToRemove)
            {
                Transactions.Remove(transaction);
            }
        }
        finally
        {
            _isReloading = false;
        }

        if (importBatch is not null)
        {
            ImportHistory.Remove(importBatch);
            _importBatchRepository.SaveImportBatches(ImportHistory);
        }

        if (transactionsToRemove.Length > 0)
        {
            PersistAndNotify();
        }
        else
        {
            TransactionsChanged?.Invoke(this, EventArgs.Empty);
        }

        return transactionsToRemove.Length;
    }

    public Transaction AddManualDraft(
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category)
    {
        var transaction = new Transaction
        {
            Date = date,
            Description = description.Trim(),
            Merchant = merchant.Trim(),
            AmountChf = amountChf,
            Category = category,
            SourceType = SourceType.Manual,
            ReviewStatus = ReviewStatus.Pending,
            Confidence = 1m,
            OriginalSourceRef = "Manual draft"
        };

        Transactions.Insert(0, transaction);
        return transaction;
    }

    public Transaction? AddReceiptDraft(
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category,
        Guid receiptId,
        string sourceRef,
        decimal? confidence)
    {
        if (Transactions.Any(transaction => transaction.ReceiptId == receiptId))
        {
            return null;
        }

        var transaction = new Transaction
        {
            Date = date,
            Description = description.Trim(),
            Merchant = merchant.Trim(),
            AmountChf = amountChf,
            Category = category,
            SourceType = SourceType.Receipt,
            ReviewStatus = ReviewStatus.NeedsReview,
            Confidence = confidence,
            ReceiptId = receiptId,
            OriginalSourceRef = string.IsNullOrWhiteSpace(sourceRef)
                ? "Receipt draft"
                : sourceRef.Trim()
        };

        Transactions.Insert(0, transaction);
        return transaction;
    }

    public bool ApproveTransaction(Guid transactionId)
    {
        return SetReviewStatus(transactionId, ReviewStatus.Approved);
    }

    public bool AttachReceipt(Guid transactionId, Guid receiptId) => ReplaceTransaction(transactionId,
        transaction => CopyTransaction(transaction, receiptId: receiptId));

    public bool ChangePayingAccount(Guid transactionId, Guid? accountId) => ReplaceTransaction(transactionId,
        transaction => CopyTransaction(transaction, accountId: accountId, changeAccount: true));

    public bool UpdateTransaction(
        Guid transactionId,
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category,
        IReadOnlyList<ExpenseItem>? items = null,
        bool? dateIsMonthOnly = null,
        decimal? roundingChf = null, Guid? accountId = null, bool changeAccount = false, OrderFees? fees = null)
    {
        var updated = ReplaceTransaction(transactionId, transaction => CopyTransaction(
            transaction,
            date: date,
            description: description.Trim(),
            merchant: merchant.Trim(),
            amountChf: amountChf,
            category: category,
            items: items,
            dateIsMonthOnly: dateIsMonthOnly, roundingChf: roundingChf, accountId: accountId, changeAccount: changeAccount, fees: fees));

        if (updated)
        {
            LearnFromTransaction(transactionId);
        }

        return updated;
    }

    public bool SetReviewStatus(Guid transactionId, ReviewStatus reviewStatus)
    {
        var updated = ReplaceTransaction(transactionId, transaction => CopyTransaction(
            transaction,
            reviewStatus: reviewStatus));

        if (updated && reviewStatus == ReviewStatus.Approved)
        {
            LearnFromTransaction(transactionId);
        }

        return updated;
    }

    public bool DeleteTransaction(Guid transactionId)
    {
        var transaction = Transactions.FirstOrDefault(item => item.Id == transactionId);

        if (transaction is null)
        {
            return false;
        }

        Transactions.Remove(transaction);
        return true;
    }

    private void PersistAndNotify()
    {
        _transactionRepository.SaveTransactions(Transactions);
        TransactionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool ReplaceTransaction(Guid transactionId, Func<Transaction, Transaction> update)
    {
        for (var i = 0; i < Transactions.Count; i++)
        {
            if (Transactions[i].Id != transactionId)
            {
                continue;
            }

            Transactions[i] = update(Transactions[i]);
            return true;
        }

        return false;
    }

    private void LearnFromTransaction(Guid transactionId)
    {
        var transaction = Transactions.FirstOrDefault(item => item.Id == transactionId);

        if (transaction is not null)
        {
            _categoryLearningService.LearnFromTransaction(transaction);
        }
    }

    private static Transaction CopyTransaction(
        Transaction transaction,
        DateOnly? date = null,
        string? description = null,
        string? merchant = null,
        decimal? amountChf = null,
        Category? category = null,
        ReviewStatus? reviewStatus = null,
        Guid? receiptId = null,
        IReadOnlyList<ExpenseItem>? items = null,
        bool? dateIsMonthOnly = null,
        decimal? roundingChf = null, Guid? accountId = null, bool changeAccount = false, OrderFees? fees = null)
    {
        return new Transaction
        {
            Id = transaction.Id,
            Date = date ?? transaction.Date,
            DateIsMonthOnly = dateIsMonthOnly ?? transaction.DateIsMonthOnly,
            Description = description ?? transaction.Description,
            Items = ProductSpending.Validate(items ?? transaction.Items, amountChf ?? transaction.AmountChf, roundingChf ?? transaction.RoundingChf, fees ?? transaction.Fees),
            Fees = fees ?? transaction.Fees,
            RoundingChf = roundingChf ?? transaction.RoundingChf,
            Merchant = merchant ?? transaction.Merchant,
            AmountChf = amountChf ?? transaction.AmountChf,
            Category = category ?? transaction.Category,
            AccountId = changeAccount ? accountId : transaction.AccountId,
            PaymentType = transaction.PaymentType,
            SourceType = transaction.SourceType,
            ReviewStatus = reviewStatus ?? transaction.ReviewStatus,
            Confidence = transaction.Confidence,
            ReceiptId = receiptId ?? transaction.ReceiptId,
            IsPlannedPayment = transaction.IsPlannedPayment,
            ImportBatchId = transaction.ImportBatchId,
            MonthPeriodId = transaction.MonthPeriodId,
            OriginalSourceRef = transaction.OriginalSourceRef,
            OriginalRowHash = transaction.OriginalRowHash,
            CreatedAt = transaction.CreatedAt,
            UpdatedAt = DateTimeOffset.Now
        };
    }
}

