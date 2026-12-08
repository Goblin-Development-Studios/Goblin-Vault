using System.Collections.ObjectModel;
using System.Windows.Input;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class ClassificationRulesViewModel : ViewModelBase
{
    private readonly ICategoryLearningService _categoryLearningService;
    private Guid? _editingRuleId;
    private string _merchantPattern = string.Empty;
    private Category? _selectedCategory;
    private string _feedback = string.Empty;
    private bool _isCloudSyncing;

    public ClassificationRulesViewModel()
        : this(CategoryLearningService.Instance, FinanceWorkspaceService.Instance)
    {
    }

    public ClassificationRulesViewModel(
        ICategoryLearningService categoryLearningService,
        IFinanceWorkspaceService workspace)
    {
        _categoryLearningService = categoryLearningService;
        Categories = workspace.Categories;
        _selectedCategory = Categories.FirstOrDefault();
        Rules = new ObservableCollection<ClassificationRule>();
        EditRuleCommand = new Command<ClassificationRule>(BeginEdit);
        DeleteRuleCommand = new Command<ClassificationRule>(DeleteRule);
        SaveRuleCommand = new Command(SaveRule);
        NewRuleCommand = new Command(NewRule);
        RefreshCommand = new Command(RefreshRules);
        PushRulesCommand = new Command(async () => await PushRulesToCloudAsync());
        PullRulesCommand = new Command(async () => await PullRulesFromCloudAsync());
        RefreshRules();
    }

    public IReadOnlyList<Category> Categories { get; }
    public ObservableCollection<ClassificationRule> Rules { get; }
    public ICommand EditRuleCommand { get; }
    public ICommand DeleteRuleCommand { get; }
    public ICommand SaveRuleCommand { get; }
    public ICommand NewRuleCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand PushRulesCommand { get; }
    public ICommand PullRulesCommand { get; }

    public string RuleSummary => $"{Rules.Count} learned rules";
    public string SyncStatus => _categoryLearningService.SyncStatus;
    public string EditorTitle => _editingRuleId is null ? "New Rule" : "Edit Rule";
    public bool HasRules => Rules.Count > 0;
    public bool HasNoRules => !HasRules;
    public bool CanRunCloudSync => !IsCloudSyncing;

    public string MerchantPattern
    {
        get => _merchantPattern;
        set => SetProperty(ref _merchantPattern, value);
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

    public void RefreshRules()
    {
        Rules.Clear();

        foreach (var rule in _categoryLearningService.Rules
                     .OrderByDescending(rule => rule.LastApprovedAt ?? DateTimeOffset.MinValue)
                     .ThenBy(rule => rule.MerchantPattern))
        {
            Rules.Add(rule);
        }

        OnPropertyChanged(nameof(RuleSummary));
        OnPropertyChanged(nameof(SyncStatus));
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(HasNoRules));
    }

    private void BeginEdit(ClassificationRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        _editingRuleId = rule.Id;
        MerchantPattern = rule.MerchantPattern;
        SelectedCategory = Categories.FirstOrDefault(category =>
            category.Name.Equals(rule.CategoryName, StringComparison.OrdinalIgnoreCase)) ??
            Categories.FirstOrDefault();
        Feedback = $"Editing {rule.MerchantPattern}.";
        OnPropertyChanged(nameof(EditorTitle));
    }

    private void SaveRule()
    {
        if (string.IsNullOrWhiteSpace(MerchantPattern))
        {
            Feedback = "Enter a merchant pattern.";
            return;
        }

        if (SelectedCategory is null)
        {
            Feedback = "Choose a category.";
            return;
        }

        var savedRule = _categoryLearningService.SaveRule(
            _editingRuleId,
            MerchantPattern,
            SelectedCategory);

        if (savedRule is null)
        {
            Feedback = "Rule could not be saved.";
            return;
        }

        Feedback = "Rule saved.";
        OnPropertyChanged(nameof(SyncStatus));
        _editingRuleId = null;
        MerchantPattern = string.Empty;
        SelectedCategory = Categories.FirstOrDefault();
        OnPropertyChanged(nameof(EditorTitle));
        RefreshRules();
    }

    private void DeleteRule(ClassificationRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        if (_categoryLearningService.DeleteRule(rule.Id))
        {
            Feedback = $"Deleted {rule.MerchantPattern}.";
            OnPropertyChanged(nameof(SyncStatus));

            if (_editingRuleId == rule.Id)
            {
                NewRule();
            }

            RefreshRules();
        }
    }

    private void NewRule()
    {
        _editingRuleId = null;
        MerchantPattern = string.Empty;
        SelectedCategory = Categories.FirstOrDefault();
        Feedback = string.Empty;
        OnPropertyChanged(nameof(EditorTitle));
    }

    private async Task PushRulesToCloudAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _categoryLearningService.PushRulesToCloud();
            await Task.CompletedTask;
            Feedback = _categoryLearningService.SyncStatus;
            RecordSyncSuccess("Push cloud", success);
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    private async Task PullRulesFromCloudAsync()
    {
        if (!TryBeginCloudSync())
        {
            return;
        }

        try
        {
            var success = _categoryLearningService.PullRulesFromCloud();
            await Task.CompletedTask;
            Feedback = _categoryLearningService.SyncStatus;
            RecordSyncSuccess("Pull cloud", success);
            RefreshRules();
        }
        finally
        {
            EndCloudSync();
            OnPropertyChanged(nameof(SyncStatus));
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
            SyncMetadataService.Instance.RecordSuccess("Rules", operation, _categoryLearningService.SyncStatus);
        }
    }
}
