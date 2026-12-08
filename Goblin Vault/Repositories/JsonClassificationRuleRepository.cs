using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonClassificationRuleRepository : IClassificationRuleRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonClassificationRuleRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonClassificationRuleRepository>(() => new JsonClassificationRuleRepository());

    public JsonClassificationRuleRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "classification-rules.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<ClassificationRule> LoadRules()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<ClassificationRule>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<ClassificationRule>>(json, SerializerOptions)
                ?? new List<ClassificationRule>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load category rules: {ex.Message}";
            return Array.Empty<ClassificationRule>();
        }
    }

    public void SaveRules(IEnumerable<ClassificationRule> rules)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = rules
                .OrderByDescending(rule => rule.LastApprovedAt ?? DateTimeOffset.MinValue)
                .ThenBy(rule => rule.MerchantPattern)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save category rules: {ex.Message}";
        }
    }
}

