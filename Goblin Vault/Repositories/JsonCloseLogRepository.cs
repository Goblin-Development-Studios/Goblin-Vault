using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonCloseLogRepository : ICloseLogRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonCloseLogRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonCloseLogRepository>(() => new JsonCloseLogRepository());

    public JsonCloseLogRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "close-log.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<CloseLogEntry> LoadCloseLog()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<CloseLogEntry>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<CloseLogEntry>>(json, SerializerOptions)
                ?? new List<CloseLogEntry>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load close log: {ex.Message}";
            return Array.Empty<CloseLogEntry>();
        }
    }

    public void SaveCloseLog(IEnumerable<CloseLogEntry> entries)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = entries
                .OrderByDescending(entry => entry.ClosedAt)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save close log: {ex.Message}";
        }
    }
}

