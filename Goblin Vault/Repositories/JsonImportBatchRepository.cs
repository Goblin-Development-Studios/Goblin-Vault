using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonImportBatchRepository : IImportBatchRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonImportBatchRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonImportBatchRepository>(() => new JsonImportBatchRepository());

    public JsonImportBatchRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "import-history.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<ImportBatch> LoadImportBatches()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<ImportBatch>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<ImportBatch>>(json, SerializerOptions)
                ?? new List<ImportBatch>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load import history: {ex.Message}";
            return Array.Empty<ImportBatch>();
        }
    }

    public void SaveImportBatches(IEnumerable<ImportBatch> importBatches)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = importBatches.ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save import history: {ex.Message}";
        }
    }
}

