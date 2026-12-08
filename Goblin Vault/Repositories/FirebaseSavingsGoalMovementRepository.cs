using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseSavingsGoalMovementRepository : ISavingsGoalMovementRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseSavingsGoalMovementRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseSavingsGoalMovementRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildSavingsGoalMovementsEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string LastError { get; private set; } = string.Empty;
    public bool StoreExists => _settings.IsActive;

    public IReadOnlyList<SavingsGoalMovement> LoadMovements()
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return Array.Empty<SavingsGoalMovement>();
        }

        try
        {
            var response = _httpClient.GetAsync(endpoint).GetAwaiter().GetResult();
            var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase savings-goal movement load failed", response);
                return Array.Empty<SavingsGoalMovement>();
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return Array.Empty<SavingsGoalMovement>();
            }

            return DeserializeMovements(json)
                .OrderByDescending(movement => movement.Date)
                .ThenByDescending(movement => movement.CreatedAt)
                .ToArray();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase savings-goal movement load failed", ex);
            return Array.Empty<SavingsGoalMovement>();
        }
    }

    public void SaveMovements(IEnumerable<SavingsGoalMovement> movements)
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var records = movements
                .OrderByDescending(movement => movement.Date)
                .ThenByDescending(movement => movement.CreatedAt)
                .ToDictionary(movement => movement.Id.ToString("N"));
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase savings-goal movement save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase savings-goal movement save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (!_settings.IsActive)
        {
            LastError = "Enable Firebase Realtime Database before syncing savings-goal movements.";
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

        endpoint = _settings.BuildSavingsGoalMovementsEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private static IReadOnlyList<SavingsGoalMovement> DeserializeMovements(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<SavingsGoalMovement>>(json, SerializerOptions)
                ?? new List<SavingsGoalMovement>();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, SavingsGoalMovement>>(json, SerializerOptions)?
                .Values
                .ToArray()
                ?? Array.Empty<SavingsGoalMovement>();
        }

        return Array.Empty<SavingsGoalMovement>();
    }
}
