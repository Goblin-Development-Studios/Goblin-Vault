using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonForecastAssumptionRepository : IForecastAssumptionRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonForecastAssumptionRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonForecastAssumptionRepository>(() => new JsonForecastAssumptionRepository());

    public JsonForecastAssumptionRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "forecast-assumptions.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => File.Exists(StorePath);

    public IReadOnlyList<ForecastAssumption> LoadAssumptions()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<ForecastAssumption>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<ForecastAssumption>>(json, SerializerOptions)
                ?? new List<ForecastAssumption>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load forecast assumptions: {ex.Message}";
            return Array.Empty<ForecastAssumption>();
        }
    }

    public void SaveAssumptions(IEnumerable<ForecastAssumption> assumptions)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = assumptions
                .OrderBy(assumption => assumption.Driver)
                .ThenBy(assumption => assumption.AppliesFrom ?? DateOnly.MinValue)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save forecast assumptions: {ex.Message}";
        }
    }
}

