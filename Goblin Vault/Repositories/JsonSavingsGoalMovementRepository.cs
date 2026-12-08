using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonSavingsGoalMovementRepository : ISavingsGoalMovementRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonSavingsGoalMovementRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonSavingsGoalMovementRepository>(() => new JsonSavingsGoalMovementRepository());

    public JsonSavingsGoalMovementRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "savings-goal-movements.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => File.Exists(StorePath);

    public IReadOnlyList<SavingsGoalMovement> LoadMovements()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<SavingsGoalMovement>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<SavingsGoalMovement>>(json, SerializerOptions)
                ?? new List<SavingsGoalMovement>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load savings-goal movements: {ex.Message}";
            return Array.Empty<SavingsGoalMovement>();
        }
    }

    public void SaveMovements(IEnumerable<SavingsGoalMovement> movements)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = movements
                .OrderByDescending(movement => movement.Date)
                .ThenByDescending(movement => movement.CreatedAt)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save savings-goal movements: {ex.Message}";
        }
    }
}

