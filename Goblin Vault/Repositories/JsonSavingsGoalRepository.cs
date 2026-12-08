using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonSavingsGoalRepository : ISavingsGoalRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonSavingsGoalRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonSavingsGoalRepository>(() => new JsonSavingsGoalRepository());

    public JsonSavingsGoalRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "savings-goals.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => File.Exists(StorePath);

    public IReadOnlyList<SavingsGoal> LoadSavingsGoals()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<SavingsGoal>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<SavingsGoal>>(json, SerializerOptions)
                ?? new List<SavingsGoal>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load savings goals: {ex.Message}";
            return Array.Empty<SavingsGoal>();
        }
    }

    public void SaveSavingsGoals(IEnumerable<SavingsGoal> goals)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = goals
                .OrderBy(goal => goal.DueDate ?? DateOnly.MaxValue)
                .ThenBy(goal => goal.GoalCode)
                .ThenBy(goal => goal.Name)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save savings goals: {ex.Message}";
        }
    }
}

