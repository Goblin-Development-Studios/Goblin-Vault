using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface ICategoryLearningService
{
    IReadOnlyList<ClassificationRule> Rules { get; }
    int RuleCount { get; }
    string SyncStatus { get; }

    CategoryClassificationSuggestion SuggestCategory(
        string rowCategory,
        string description,
        string merchant,
        IReadOnlyList<Category> categories);

    ClassificationRule? LearnFromTransaction(Transaction transaction);
    ClassificationRule? SaveRule(
        Guid? ruleId,
        string merchantPattern,
        Category category,
        decimal? confidence = null);

    bool DeleteRule(Guid ruleId);
    bool PushRulesToCloud();
    bool PullRulesFromCloud();
}
