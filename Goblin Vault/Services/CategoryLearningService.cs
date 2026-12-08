using System.Text;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed class CategoryLearningService : ICategoryLearningService
{
    private readonly IClassificationRuleRepository _localRuleRepository;
    private readonly IClassificationRuleRepository _cloudRuleRepository;
    private readonly List<ClassificationRule> _rules;

    public static ICategoryLearningService Instance => Goblin_Vault.Services.AccountData.Get<ICategoryLearningService>(() => new CategoryLearningService(
        JsonClassificationRuleRepository.Instance,
        FirebaseClassificationRuleRepository.Instance));

    public CategoryLearningService(IClassificationRuleRepository ruleRepository)
        : this(ruleRepository, ruleRepository)
    {
    }

    public CategoryLearningService(
        IClassificationRuleRepository localRuleRepository,
        IClassificationRuleRepository cloudRuleRepository)
    {
        _localRuleRepository = localRuleRepository;
        _cloudRuleRepository = cloudRuleRepository;
        _rules = localRuleRepository.LoadRules().ToList();
    }

    public IReadOnlyList<ClassificationRule> Rules => _rules;
    public void Reload() { _rules.Clear(); _rules.AddRange(_localRuleRepository.LoadRules()); }
    public int RuleCount => _rules.Count;
    public string SyncStatus { get; private set; } = "Learned rules are saved locally.";

    public CategoryClassificationSuggestion SuggestCategory(
        string rowCategory,
        string description,
        string merchant,
        IReadOnlyList<Category> categories)
    {
        if (!string.IsNullOrWhiteSpace(rowCategory))
        {
            var exactCategory = StarterExpenseCategories.ByName(categories.Where(c => c.IsActive), rowCategory);

            if (exactCategory is not null)
            {
                return new CategoryClassificationSuggestion
                {
                    Category = exactCategory,
                    Confidence = 1m,
                    Reason = "Import category"
                };
            }
        }

        var learnedSuggestion = SuggestFromLearnedRule(description, merchant, categories);

        if (learnedSuggestion is not null)
        {
            return learnedSuggestion;
        }

        return SuggestFromKeywords(rowCategory, description, merchant, categories);
    }

    public ClassificationRule? LearnFromTransaction(Transaction transaction)
    {
        if (transaction.Category is null || transaction.Items.Any(i => i.CategoryName is not null))
        {
            return null;
        }

        var pattern = CreateMerchantPattern(transaction.Merchant, transaction.Description);

        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        var existing = _rules.FirstOrDefault(rule =>
            rule.MerchantPattern.Equals(pattern, StringComparison.Ordinal));
        var approvalCount = existing is not null &&
            (existing.CategoryId == transaction.Category.Id || StarterExpenseCategories.Names(transaction.Category).Contains(existing.CategoryName, StringComparer.OrdinalIgnoreCase))
                ? existing.ApprovalCount + 1
                : 1;
        var confidence = Math.Min(0.98m, 0.80m + approvalCount * 0.04m);
        var learnedRule = new ClassificationRule
        {
            Id = existing?.Id ?? Guid.NewGuid(),
            MerchantPattern = pattern,
            CategoryId = transaction.Category.Id,
            CategoryName = transaction.Category.Name,
            AccountId = transaction.AccountId,
            Confidence = confidence,
            LastApprovedAt = DateTimeOffset.Now,
            ApprovalCount = approvalCount,
            IsUserApproved = true
        };

        if (existing is not null)
        {
            var index = _rules.IndexOf(existing);
            _rules[index] = learnedRule;
        }
        else
        {
            _rules.Add(learnedRule);
        }

        SaveLocalRules();
        return learnedRule;
    }

    public ClassificationRule? SaveRule(
        Guid? ruleId,
        string merchantPattern,
        Category category,
        decimal? confidence = null)
    {
        var pattern = NormalizeSearchText(merchantPattern);

        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        var existing = ruleId.HasValue
            ? _rules.FirstOrDefault(rule => rule.Id == ruleId.Value)
            : _rules.FirstOrDefault(rule => rule.MerchantPattern.Equals(pattern, StringComparison.Ordinal));
        var savedRule = new ClassificationRule
        {
            Id = existing?.Id ?? Guid.NewGuid(),
            MerchantPattern = pattern,
            CategoryId = category.Id,
            CategoryName = category.Name,
            AccountId = existing?.AccountId,
            Confidence = confidence ?? Math.Max(existing?.Confidence ?? 0.95m, 0.95m),
            LastApprovedAt = DateTimeOffset.Now,
            ApprovalCount = Math.Max(existing?.ApprovalCount ?? 0, 1),
            IsUserApproved = true
        };

        if (existing is not null)
        {
            var index = _rules.IndexOf(existing);
            _rules[index] = savedRule;
        }
        else
        {
            _rules.Add(savedRule);
        }

        SaveLocalRules();
        return savedRule;
    }

    public bool DeleteRule(Guid ruleId)
    {
        var rule = _rules.FirstOrDefault(item => item.Id == ruleId);

        if (rule is null)
        {
            return false;
        }

        _rules.Remove(rule);
        SaveLocalRules();
        return true;
    }

    public bool PushRulesToCloud()
    {
        var snapshot = SortRules(_rules).ToArray();
        _cloudRuleRepository.SaveRules(snapshot);

        if (!string.IsNullOrWhiteSpace(_cloudRuleRepository.LastError))
        {
            SyncStatus = _cloudRuleRepository.LastError;
            return false;
        }

        SyncStatus = snapshot.Length == 1
            ? "1 learned rule pushed to Firebase."
            : $"{snapshot.Length} learned rules pushed to Firebase.";
        return true;
    }

    public bool PullRulesFromCloud()
    {
        var cloudRules = _cloudRuleRepository.LoadRules();

        if (!string.IsNullOrWhiteSpace(_cloudRuleRepository.LastError))
        {
            SyncStatus = _cloudRuleRepository.LastError;
            return false;
        }

        ReplaceRules(MergeRules(_rules, cloudRules));
        SaveLocalRules();

        if (!string.IsNullOrWhiteSpace(_localRuleRepository.LastError))
        {
            SyncStatus = _localRuleRepository.LastError;
            return false;
        }

        _cloudRuleRepository.SaveRules(_rules);

        if (!string.IsNullOrWhiteSpace(_cloudRuleRepository.LastError))
        {
            SyncStatus = _cloudRuleRepository.LastError;
            return false;
        }

        SyncStatus = cloudRules.Count == 0
            ? "Firebase had no learned rules; local rules were kept and pushed."
            : $"{_rules.Count} learned rules synced from Firebase.";
        return true;
    }

    private CategoryClassificationSuggestion? SuggestFromLearnedRule(
        string description,
        string merchant,
        IReadOnlyList<Category> categories)
    {
        var merchantPattern = CreateMerchantPattern(merchant, description);
        var text = NormalizeSearchText($"{merchant} {description}");
        var learnedRule = _rules
            .Where(rule => !string.IsNullOrWhiteSpace(rule.MerchantPattern))
            .Where(rule =>
                rule.MerchantPattern.Equals(merchantPattern, StringComparison.Ordinal) ||
                text.Contains(rule.MerchantPattern))
            .OrderByDescending(rule => rule.Confidence)
            .ThenByDescending(rule => rule.ApprovalCount)
            .FirstOrDefault();

        if (learnedRule is null)
        {
            return null;
        }

        var category = ResolveCategory(learnedRule, categories);

        if (category is null)
        {
            return null;
        }

        return new CategoryClassificationSuggestion
        {
            Category = category,
            Confidence = learnedRule.Confidence,
            IsLearnedRule = true,
            Reason = $"Learned from {learnedRule.ApprovalCount} approval(s)"
        };
    }

    private static CategoryClassificationSuggestion SuggestFromKeywords(
        string rowCategory,
        string description,
        string merchant,
        IReadOnlyList<Category> categories)
    {
        var text = NormalizeSearchText($"{merchant} {description} {rowCategory}");
        var rules = new (string CategoryToken, decimal Confidence, string[] Keywords)[]
        {
            ("Lebensmittel", 0.90m, new[] { "migros", "coop", "aldi", "lidl", "denner", "spar", "avec", "volg" }),
            ("Essen", 0.86m, new[] { "restaurant", "cafe", "pizza", "burger", "kebab", "mcdonald", "subway", "takeaway" }),
            ("Alkohol", 0.90m, new[] { "snus", "snushus", "tabak", "cigarette" }),
            ("Auto", 0.86m, new[] { "parking", "parkhaus", "garage", "tank", "shell", "bp", "avia", "migrol", "bussen" }),
            ("Transportmittel", 0.86m, new[] { "sbb", "zvv", "ticket", "bahn", "bus", "tram" }),
            ("Taxi", 0.92m, new[] { "uber", "bolt", "taxi" }),
            ("Gesundheit", 0.86m, new[] { "apotheke", "pharmacy", "arzt", "doctor", "zahnarzt", "clinic" }),
            ("Hygiene", 0.80m, new[] { "dm", "coiffeur", "barber", "hair", "rasur" }),
            ("Spiele", 0.92m, new[] { "steam", "playstation", "xbox", "nintendo", "game" }),
            ("Kleider", 0.86m, new[] { "zalando", "h&m", "uniqlo", "clothes", "fashion" }),
            ("Elektr", 0.84m, new[] { "digitec", "apple", "mediamarkt", "interdiscount", "electronics" }),
            ("Haushalt", 0.80m, new[] { "ikea", "jumbo", "obi", "hornbach", "haushalt" }),
            ("Sport", 0.86m, new[] { "fitness", "gym", "sport" }),
            ("Bucher", 0.82m, new[] { "book", "buch", "orell", "thalia" }),
            ("Geschenke", 0.80m, new[] { "gift", "geschenk" })
        };

        foreach (var rule in rules)
        {
            if (!rule.Keywords.Any(text.Contains))
            {
                continue;
            }

            var category = StarterExpenseCategories.ForKeyword(categories, rule.CategoryToken, NormalizeSearchText);

            if (category is not null)
            {
                return new CategoryClassificationSuggestion
                {
                    Category = category,
                    Confidence = rule.Confidence,
                    Reason = "Keyword rule"
                };
            }
        }

        return new CategoryClassificationSuggestion
        {
            Category = StarterExpenseCategories.Other(categories) ?? categories.First(),
            Confidence = 0.35m,
            Reason = "Fallback"
        };
    }

    private static Category? ResolveCategory(
        ClassificationRule rule,
        IReadOnlyList<Category> categories)
    {
        var active = categories.Where(c => c.IsActive);
        return active.FirstOrDefault(c => c.Id == rule.CategoryId) ?? StarterExpenseCategories.ByName(active, rule.CategoryName);
    }

    private static string CreateMerchantPattern(string merchant, string description)
    {
        var source = string.IsNullOrWhiteSpace(merchant)
            ? description
            : merchant;
        var normalized = NormalizeSearchText(source);

        if (normalized.Length <= 24)
        {
            return normalized;
        }

        return normalized[..24];
    }

    private static string NormalizeSearchText(string value)
    {
        var builder = new StringBuilder();

        foreach (var current in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(current))
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }

    private void SaveLocalRules()
    {
        _localRuleRepository.SaveRules(SortRules(_rules));

        SyncStatus = string.IsNullOrWhiteSpace(_localRuleRepository.LastError)
            ? "Learned rules saved locally."
            : _localRuleRepository.LastError;
    }

    private void ReplaceRules(IEnumerable<ClassificationRule> rules)
    {
        _rules.Clear();
        _rules.AddRange(SortRules(rules));
    }

    private static IReadOnlyList<ClassificationRule> MergeRules(
        IEnumerable<ClassificationRule> localRules,
        IEnumerable<ClassificationRule> cloudRules)
    {
        var merged = new Dictionary<string, ClassificationRule>(StringComparer.Ordinal);

        foreach (var rule in localRules.Concat(cloudRules))
        {
            var key = string.IsNullOrWhiteSpace(rule.MerchantPattern)
                ? rule.Id.ToString("N")
                : rule.MerchantPattern;

            if (!merged.TryGetValue(key, out var existing) ||
                IsBetterRule(rule, existing))
            {
                merged[key] = rule;
            }
        }

        return SortRules(merged.Values);
    }

    private static bool IsBetterRule(ClassificationRule candidate, ClassificationRule existing)
    {
        var candidateApproval = candidate.LastApprovedAt ?? DateTimeOffset.MinValue;
        var existingApproval = existing.LastApprovedAt ?? DateTimeOffset.MinValue;

        if (candidateApproval != existingApproval)
        {
            return candidateApproval > existingApproval;
        }

        if (candidate.ApprovalCount != existing.ApprovalCount)
        {
            return candidate.ApprovalCount > existing.ApprovalCount;
        }

        return candidate.Confidence > existing.Confidence;
    }

    private static IReadOnlyList<ClassificationRule> SortRules(IEnumerable<ClassificationRule> rules)
    {
        return rules
            .OrderByDescending(rule => rule.LastApprovedAt ?? DateTimeOffset.MinValue)
            .ThenBy(rule => rule.MerchantPattern)
            .ToArray();
    }
}

