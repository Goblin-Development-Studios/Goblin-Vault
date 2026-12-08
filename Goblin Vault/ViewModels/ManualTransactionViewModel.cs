using System.Globalization;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class ManualTransactionViewModel : ViewModelBase
{
    private readonly IFinanceWorkspaceService _workspace;
    private DateTime _selectedDate = DateTime.Today;
    private string _description = string.Empty;
    private string _merchant = string.Empty;
    private string _amountText = string.Empty;
    private Category? _selectedCategory;
    private string _feedback = string.Empty;

    public ManualTransactionViewModel()
        : this(FinanceWorkspaceService.Instance)
    {
    }

    public ManualTransactionViewModel(IFinanceWorkspaceService workspace)
    {
        _workspace = workspace;
        Categories = workspace.Categories;
        _selectedCategory = Categories.FirstOrDefault();
        SaveDraftCommand = new Command(SaveDraft);
        ResetCommand = new Command(Reset);
    }

    public IReadOnlyList<Category> Categories { get; }
    public ICommand SaveDraftCommand { get; }
    public ICommand ResetCommand { get; }

    public DateTime SelectedDate
    {
        get => _selectedDate;
        set => SetProperty(ref _selectedDate, value);
    }

    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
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

    public Category? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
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

    private void SaveDraft()
    {
        if (string.IsNullOrWhiteSpace(Description))
        {
            Feedback = "Add a description before saving.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Merchant))
        {
            Feedback = "Add a merchant before saving.";
            return;
        }

        if (SelectedCategory is null)
        {
            Feedback = "Choose a category before saving.";
            return;
        }

        if (!TryParseAmount(AmountText, out var amount) || amount <= 0)
        {
            Feedback = "Enter a positive CHF amount.";
            return;
        }

        _workspace.AddManualDraft(
            DateOnly.FromDateTime(SelectedDate),
            Description,
            Merchant,
            amount,
            SelectedCategory);

        Feedback = "Draft added to the inbox.";
        Description = string.Empty;
        Merchant = string.Empty;
        AmountText = string.Empty;
    }

    private void Reset()
    {
        SelectedDate = DateTime.Today;
        Description = string.Empty;
        Merchant = string.Empty;
        AmountText = string.Empty;
        SelectedCategory = Categories.FirstOrDefault();
        Feedback = string.Empty;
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
