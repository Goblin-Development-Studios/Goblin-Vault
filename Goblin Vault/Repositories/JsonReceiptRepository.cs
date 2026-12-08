using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonReceiptRepository : IReceiptRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonReceiptRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonReceiptRepository>(() => new JsonReceiptRepository());

    public JsonReceiptRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "receipts.json");
    }

    public string StorePath { get; }
    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => File.Exists(StorePath);

    public IReadOnlyList<Receipt> LoadReceipts()
    {
        LastError = string.Empty;

        if (!File.Exists(StorePath))
        {
            return Array.Empty<Receipt>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            return JsonSerializer.Deserialize<List<Receipt>>(json, SerializerOptions)
                ?? new List<Receipt>();
        }
        catch (Exception ex)
        {
            LastError = $"Could not load receipts: {ex.Message}";
            return Array.Empty<Receipt>();
        }
    }

    public void SaveReceipts(IEnumerable<Receipt> receipts)
    {
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var snapshot = receipts
                .OrderByDescending(receipt => receipt.CreatedAt)
                .ThenBy(receipt => receipt.AttachmentDisplay)
                .ToArray();
            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            File.WriteAllText(StorePath, json);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save receipts: {ex.Message}";
        }
    }
}

