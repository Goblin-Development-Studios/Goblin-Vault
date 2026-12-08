using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class TransactionsViewModel : ViewModelBase
{
    private const string AllStatuses = "All";
    private const string AllCategories = "All categories";

    private readonly IFinanceWorkspaceService _workspace;
    private readonly TransactionReviewNavigationState _navigationState;
    private string _selectedStatusFilter = AllStatuses;
    private string _selectedCategoryFilter = AllCategories;
    private string _searchText = string.Empty;
    private bool _isEditing;
    private Guid? _editingTransactionId;
    private DateTime _editDate = DateTime.Today;
    private string _editDescription = string.Empty;
    private string _editMerchant = string.Empty;
    private string _editAmountText = string.Empty;
    private Category? _editSelectedCategory;
    private string _reviewFeedback = string.Empty;

    public TransactionsViewModel()
        : this(FinanceWorkspaceService.Instance, TransactionReviewNavigationState.Instance)
    {
    }

    public TransactionsViewModel(IFinanceWorkspaceService workspace)
        : this(workspace, TransactionReviewNavigationState.Instance)
    {
    }

    public TransactionsViewModel(
        IFinanceWorkspaceService workspace,
        TransactionReviewNavigationState navigationState)
    {
        _workspace = workspace;
        _navigationState = navigationState;
        Categories = workspace.Categories;
        CategoryFilters = new[] { AllCategories }.Concat(Categories.Select(category => category.DisplayName)).ToArray();
        StatusFilters = new[] { AllStatuses, "Pending", "NeedsReview", "Approved", "Excluded" };
        FilteredTransactions = new ObservableCollection<Transaction>();
        EditCommand = new Command<Transaction>(BeginEdit);
        SaveEditCommand = new Command(SaveEdit);
        CancelEditCommand = new Command(CancelEdit);
        ClearFiltersCommand = new Command(ClearFilters);
        ApproveCommand = new Command<Transaction>(transaction => SetStatus(transaction, ReviewStatus.Approved, "Transaction approved. Category rule learned."));
        ReviewCommand = new Command<Transaction>(transaction => SetStatus(transaction, ReviewStatus.NeedsReview, "Transaction moved back to review."));
        ExcludeCommand = new Command<Transaction>(transaction => SetStatus(transaction, ReviewStatus.Excluded, "Transaction excluded."));
        DeleteCommand = new Command<Transaction>(Delete);
        workspace.TransactionsChanged += (_, _) => RefreshFilteredTransactions();
        RefreshFilteredTransactions();
    }

    public IReadOnlyList<Category> Categories { get; }
    public IReadOnlyList<string> CategoryFilters { get; }
    public IReadOnlyList<string> StatusFilters { get; }
    public ObservableCollection<Transaction> FilteredTransactions { get; }
    public ICommand EditCommand { get; }
    public ICommand SaveEditCommand { get; }
    public ICommand CancelEditCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand ApproveCommand { get; }
    public ICommand ReviewCommand { get; }
    public ICommand ExcludeCommand { get; }
    public ICommand DeleteCommand { get; }

    public string SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value))
            {
                RefreshFilteredTransactions();
            }
        }
    }

    public string SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (SetProperty(ref _selectedCategoryFilter, value))
            {
                RefreshFilteredTransactions();
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RefreshFilteredTransactions();
            }
        }
    }

    public string FilterSummary => $"{FilteredTransactions.Count} shown";
    public bool HasFilteredTransactions => FilteredTransactions.Count > 0;
    public bool HasNoFilteredTransactions => !HasFilteredTransactions;
    public bool IsFiltering => SelectedStatusFilter != AllStatuses ||
        SelectedCategoryFilter != AllCategories ||
        !string.IsNullOrWhiteSpace(SearchText);
    public string EmptyFilterMessage => IsFiltering
        ? "No transactions match the current filters."
        : "No transactions yet.";

    public bool IsEditing
    {
        get => _isEditing;
        private set => SetProperty(ref _isEditing, value);
    }

    public DateTime EditDate
    {
        get => _editDate;
        set => SetProperty(ref _editDate, value);
    }

    public string EditDescription
    {
        get => _editDescription;
        set => SetProperty(ref _editDescription, value);
    }

    public string EditMerchant
    {
        get => _editMerchant;
        set => SetProperty(ref _editMerchant, value);
    }

    public string EditAmountText
    {
        get => _editAmountText;
        set => SetProperty(ref _editAmountText, value);
    }

    public Category? EditSelectedCategory
    {
        get => _editSelectedCategory;
        set => SetProperty(ref _editSelectedCategory, value);
    }

    public string ReviewFeedback
    {
        get => _reviewFeedback;
        private set
        {
            if (SetProperty(ref _reviewFeedback, value))
            {
                OnPropertyChanged(nameof(HasReviewFeedback));
            }
        }
    }

    public bool HasReviewFeedback => !string.IsNullOrWhiteSpace(ReviewFeedback);

    public void ApplyPendingNavigation()
    {
        var transactionId = _navigationState.ConsumeFocus();

        if (transactionId is null)
        {
            return;
        }

        var transaction = _workspace.Transactions.FirstOrDefault(item => item.Id == transactionId.Value);

        if (transaction is null)
        {
            ReviewFeedback = "Linked receipt transaction is no longer available.";
            return;
        }

        SelectedStatusFilter = transaction.ReviewStatus.ToString();
        SelectedCategoryFilter = AllCategories;
        SearchText = transaction.CounterpartyDisplay;
        BeginEdit(transaction);
        ReviewFeedback = $"Reviewing linked receipt draft for {transaction.CounterpartyDisplay}.";
    }

    private void RefreshFilteredTransactions()
    {
        var filtered = _workspace.Transactions.AsEnumerable();

        if (SelectedStatusFilter != AllStatuses &&
            Enum.TryParse<ReviewStatus>(SelectedStatusFilter, out var reviewStatus))
        {
            filtered = filtered.Where(transaction => transaction.ReviewStatus == reviewStatus);
        }

        if (SelectedCategoryFilter != AllCategories)
        {
            filtered = filtered.Where(transaction => ProductSpending.Groups(transaction).Any(p => p.CategoryName == SelectedCategoryFilter));
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            filtered = filtered.Where(transaction =>
                transaction.Description.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                transaction.Merchant.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                ProductSpending.Groups(transaction).Any(p => p.CategoryName.Contains(SearchText, StringComparison.OrdinalIgnoreCase)));
        }

        FilteredTransactions.Clear();

        foreach (var transaction in filtered.OrderByDescending(transaction => transaction.Date))
        {
            FilteredTransactions.Add(transaction);
        }

        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(HasFilteredTransactions));
        OnPropertyChanged(nameof(HasNoFilteredTransactions));
        OnPropertyChanged(nameof(IsFiltering));
        OnPropertyChanged(nameof(EmptyFilterMessage));
    }

    private void BeginEdit(Transaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        _editingTransactionId = transaction.Id;
        EditDate = transaction.Date.ToDateTime(TimeOnly.MinValue);
        EditDescription = transaction.Description;
        EditMerchant = transaction.Merchant;
        EditAmountText = transaction.AmountChf.ToString("0.00", CultureInfo.CurrentCulture);
        EditSelectedCategory = transaction.Category ?? Categories.FirstOrDefault();
        IsEditing = true;
        ReviewFeedback = $"Editing {transaction.Description}.";
    }

    private void SaveEdit()
    {
        if (_editingTransactionId is null)
        {
            ReviewFeedback = "Choose a transaction to edit.";
            return;
        }

        if (string.IsNullOrWhiteSpace(EditDescription))
        {
            ReviewFeedback = "Add a description before saving.";
            return;
        }

        if (string.IsNullOrWhiteSpace(EditMerchant))
        {
            ReviewFeedback = "Add a merchant before saving.";
            return;
        }

        if (EditSelectedCategory is null)
        {
            ReviewFeedback = "Choose a category before saving.";
            return;
        }

        if (!TryParseAmount(EditAmountText, out var amountChf) || amountChf <= 0)
        {
            ReviewFeedback = "Enter a positive CHF amount.";
            return;
        }

        if (_workspace.UpdateTransaction(
                _editingTransactionId.Value,
                DateOnly.FromDateTime(EditDate),
                EditDescription,
                EditMerchant,
                amountChf,
                EditSelectedCategory))
        {
            CancelEdit();
            ReviewFeedback = "Transaction updated. Category rule learned.";
        }
    }

    private void CancelEdit()
    {
        _editingTransactionId = null;
        EditDate = DateTime.Today;
        EditDescription = string.Empty;
        EditMerchant = string.Empty;
        EditAmountText = string.Empty;
        EditSelectedCategory = Categories.FirstOrDefault();
        IsEditing = false;
    }

    private void ClearFilters()
    {
        SelectedStatusFilter = AllStatuses;
        SelectedCategoryFilter = AllCategories;
        SearchText = string.Empty;
        ReviewFeedback = "Filters cleared.";
    }

    private void SetStatus(Transaction? transaction, ReviewStatus reviewStatus, string feedback)
    {
        if (transaction is null)
        {
            return;
        }

        if (_workspace.SetReviewStatus(transaction.Id, reviewStatus))
        {
            ReviewFeedback = feedback;
        }
    }

    private void Delete(Transaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        if (_workspace.DeleteTransaction(transaction.Id))
        {
            ReviewFeedback = "Transaction deleted.";

            if (_editingTransactionId == transaction.Id)
            {
                CancelEdit();
            }
        }
    }

    private static bool TryParseAmount(string value, out decimal amount)
    {
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount))
        {
            return true;
        }

        var normalized = value.Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }
}
