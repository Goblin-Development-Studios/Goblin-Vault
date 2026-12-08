using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseForecastAssumptionRepository : IForecastAssumptionRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseForecastAssumptionRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseForecastAssumptionRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildForecastAssumptionsEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => _settings.IsActive;

    public IReadOnlyList<ForecastAssumption> LoadAssumptions()
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return Array.Empty<ForecastAssumption>();
        }

        try
        {
            var response = _httpClient.GetAsync(endpoint).GetAwaiter().GetResult();
            var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase forecast-assumption load failed", response);
                return Array.Empty<ForecastAssumption>();
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return Array.Empty<ForecastAssumption>();
            }

            return DeserializeAssumptions(json)
                .OrderBy(assumption => assumption.Driver)
                .ThenBy(assumption => assumption.AppliesFrom ?? DateOnly.MinValue)
                .ToArray();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase forecast-assumption load failed", ex);
            return Array.Empty<ForecastAssumption>();
        }
    }

    public void SaveAssumptions(IEnumerable<ForecastAssumption> assumptions)
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var records = assumptions
                .OrderBy(assumption => assumption.Driver)
                .ThenBy(assumption => assumption.AppliesFrom ?? DateOnly.MinValue)
                .ToDictionary(assumption => assumption.Id.ToString("N"));
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase forecast-assumption save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase forecast-assumption save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (!_settings.IsActive)
        {
            LastError = "Enable Firebase Realtime Database before syncing forecast assumptions.";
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

        endpoint = _settings.BuildForecastAssumptionsEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private static IReadOnlyList<ForecastAssumption> DeserializeAssumptions(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<ForecastAssumption>>(json, SerializerOptions)
                ?? new List<ForecastAssumption>();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, ForecastAssumption>>(json, SerializerOptions)?
                .Values
                .ToArray()
                ?? Array.Empty<ForecastAssumption>();
        }

        return Array.Empty<ForecastAssumption>();
    }
}
