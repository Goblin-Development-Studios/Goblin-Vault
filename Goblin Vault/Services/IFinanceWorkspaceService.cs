using System.Collections.ObjectModel;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IFinanceWorkspaceService
{
    event EventHandler? TransactionsChanged;

    IReadOnlyList<Category> Categories { get; }
    ObservableCollection<Transaction> Transactions { get; }
    ObservableCollection<ImportBatch> ImportHistory { get; }
    int InboxCount { get; }
    int ApprovedCount { get; }
    int ManualDraftCount { get; }
    string StorePath { get; }
    string PersistenceStatus { get; }
    void PersistTransactions();
    bool ReloadTransactions();
    int AddImportedTransactions(IEnumerable<Transaction> transactions);
    void AddImportBatch(ImportBatch importBatch);
    int UndoImportBatch(Guid importBatchId);

    Transaction AddManualDraft(
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category);

    Transaction? AddReceiptDraft(
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category,
        Guid receiptId,
        string sourceRef,
        decimal? confidence);

    bool UpdateTransaction(
        Guid transactionId,
        DateOnly date,
        string description,
        string merchant,
        decimal amountChf,
        Category category,
        IReadOnlyList<ExpenseItem>? items = null,
        bool? dateIsMonthOnly = null,
        decimal? roundingChf = null,
        Guid? accountId = null,
        bool changeAccount = false,
        OrderFees? fees = null);

    bool ApproveTransaction(Guid transactionId);
    bool ChangePayingAccount(Guid transactionId, Guid? accountId);
    bool AttachReceipt(Guid transactionId, Guid receiptId);
    bool SetReviewStatus(Guid transactionId, ReviewStatus reviewStatus);
    bool DeleteTransaction(Guid transactionId);
}
