using System.Text.Json;
using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class JsonTransactionRepository : ITransactionRepository
{
    private bool _loadFailed;
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static JsonTransactionRepository Instance => Goblin_Vault.Services.AccountData.Get<JsonTransactionRepository>(() => new JsonTransactionRepository());

    public JsonTransactionRepository()
    {
        StorePath = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "transactions.json");
    }

    public string StorePath { get; }
    public string Status => string.IsNullOrWhiteSpace(LastError)
        ? "Local JSON persistence ready"
        : LastError;
    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<Transaction>? LoadTransactions(IReadOnlyList<Category> categories)
    {
        LastError = string.Empty;
        _loadFailed = false;

        if (!File.Exists(StorePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            var records = JsonSerializer.Deserialize<List<StoredTransactionRecord>>(json, SerializerOptions);

            if (records is null)
            {
                return Array.Empty<Transaction>();
            }

            return records
                .Select(record => record.ToTransaction(categories))
                .ToArray();
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            LastError = $"Could not load transactions: {ex.Message}";
            return null;
        }
    }

    public void SaveTransactions(IEnumerable<Transaction> transactions)
    {
        if (_loadFailed) return; // Preserve an unreadable original instead of overwriting it with an empty workspace.
        LastError = string.Empty;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var records = transactions
                .Select(StoredTransactionRecord.FromTransaction)
                .ToArray();
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            File.WriteAllText(StorePath + ".tmp", json);
            File.Move(StorePath + ".tmp", StorePath, true);
        }
        catch (Exception ex)
        {
            LastError = $"Could not save transactions: {ex.Message}";
        }
    }

}

