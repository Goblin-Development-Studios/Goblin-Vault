using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface IClassificationRuleRepository
{
    string StorePath { get; }
    string LastError { get; }

    IReadOnlyList<ClassificationRule> LoadRules();
    void SaveRules(IEnumerable<ClassificationRule> rules);
}
