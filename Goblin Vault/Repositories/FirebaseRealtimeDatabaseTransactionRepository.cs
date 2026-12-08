using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseRealtimeDatabaseTransactionRepository : ITransactionRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseRealtimeDatabaseTransactionRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseRealtimeDatabaseTransactionRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildTransactionsEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string Status
    {
        get
        {
            if (!_settings.UseRealtimeDatabase)
            {
                return "Firebase Realtime Database disabled";
            }

            if (!_settings.HasDatabaseUrl)
            {
                return "Firebase Realtime Database needs a database URL";
            }

            if (_settings.UseAuthenticatedUserPath && !_authService.IsSignedIn)
            {
                return "Sign in to Firebase Auth before using the user-scoped database path";
            }

            return string.IsNullOrWhiteSpace(LastError)
                ? "Firebase Realtime Database ready"
                : LastError;
        }
    }

    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<Transaction>? LoadTransactions(IReadOnlyList<Category> categories)
    {
        LastError = string.Empty;

        if (!_settings.IsActive)
        {
            return null;
        }

        if (!TryBuildEndpoint(out var endpoint))
        {
            return null;
        }

        try
        {
            var response = _httpClient.GetAsync(endpoint).GetAwaiter().GetResult();
            var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase transaction load failed", response);
                return null;
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return Array.Empty<Transaction>();
            }

            return DeserializeRecords(json)
                .Select(record => record.ToTransaction(categories))
                .OrderByDescending(transaction => transaction.Date)
                .ToArray();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase transaction load failed", ex);
            return null;
        }
    }

    public void SaveTransactions(IEnumerable<Transaction> transactions)
    {
        LastError = string.Empty;

        if (!_settings.IsActive)
        {
            return;
        }

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var records = transactions
                .Select(StoredTransactionRecord.FromTransaction)
                .ToDictionary(record => record.Id.ToString("N"));
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase transaction save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase transaction save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (_settings.UseAuthenticatedUserPath)
        {
            if (!_authService.TryGetIdToken(out var requiredToken))
            {
                LastError = _authService.LastError;
                return false;
            }

            idToken = requiredToken;
            userId = _authService.UserId;
        }
        else if (_authService.IsSignedIn && _authService.TryGetIdToken(out var optionalToken))
        {
            idToken = optionalToken;
        }

        endpoint = _settings.BuildTransactionsEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private static IReadOnlyList<StoredTransactionRecord> DeserializeRecords(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<StoredTransactionRecord>>(json, SerializerOptions)
                ?? new List<StoredTransactionRecord>();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, StoredTransactionRecord>>(json, SerializerOptions)?
                .Values
                .ToArray()
                ?? Array.Empty<StoredTransactionRecord>();
        }

        return Array.Empty<StoredTransactionRecord>();
    }
}
