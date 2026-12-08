using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseReceiptRepository : IReceiptRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseReceiptRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseReceiptRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildReceiptsEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => _settings.IsActive;

    public IReadOnlyList<Receipt> LoadReceipts()
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return Array.Empty<Receipt>();
        }

        try
        {
            var response = _httpClient.GetAsync(endpoint).GetAwaiter().GetResult();
            var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase receipt load failed", response);
                return Array.Empty<Receipt>();
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return Array.Empty<Receipt>();
            }

            return DeserializeReceipts(json)
                .OrderByDescending(receipt => receipt.CreatedAt)
                .ThenBy(receipt => receipt.AttachmentDisplay)
                .ToArray();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase receipt load failed", ex);
            return Array.Empty<Receipt>();
        }
    }

    public void SaveReceipts(IEnumerable<Receipt> receipts)
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var records = receipts
                .OrderByDescending(receipt => receipt.CreatedAt)
                .ThenBy(receipt => receipt.AttachmentDisplay)
                .ToDictionary(receipt => receipt.Id.ToString("N"));
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase receipt save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase receipt save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (!_settings.IsActive)
        {
            LastError = "Enable Firebase Realtime Database before syncing receipts.";
            return false;
        }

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

        endpoint = _settings.BuildReceiptsEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private static IReadOnlyList<Receipt> DeserializeReceipts(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<Receipt>>(json, SerializerOptions)
                ?? new List<Receipt>();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, Receipt>>(json, SerializerOptions)?
                .Values
                .ToArray()
                ?? Array.Empty<Receipt>();
        }

        return Array.Empty<Receipt>();
    }
}
