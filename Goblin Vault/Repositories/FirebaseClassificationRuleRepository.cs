using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseClassificationRuleRepository : IClassificationRuleRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseClassificationRuleRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseClassificationRuleRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildClassificationRulesEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<ClassificationRule> LoadRules()
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return Array.Empty<ClassificationRule>();
        }

        try
        {
            var response = _httpClient.GetAsync(endpoint).GetAwaiter().GetResult();
            var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase rule load failed", response);
                return Array.Empty<ClassificationRule>();
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return Array.Empty<ClassificationRule>();
            }

            return DeserializeRules(json)
                .OrderByDescending(rule => rule.LastApprovedAt ?? DateTimeOffset.MinValue)
                .ThenBy(rule => rule.MerchantPattern)
                .ToArray();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase rule load failed", ex);
            return Array.Empty<ClassificationRule>();
        }
    }

    public void SaveRules(IEnumerable<ClassificationRule> rules)
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var records = rules
                .OrderByDescending(rule => rule.LastApprovedAt ?? DateTimeOffset.MinValue)
                .ThenBy(rule => rule.MerchantPattern)
                .ToDictionary(rule => rule.Id.ToString("N"));
            var json = JsonSerializer.Serialize(records, SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase rule save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase rule save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (!_settings.IsActive)
        {
            LastError = "Enable Firebase Realtime Database before syncing learned rules.";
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

        endpoint = _settings.BuildClassificationRulesEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private static IReadOnlyList<ClassificationRule> DeserializeRules(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<ClassificationRule>>(json, SerializerOptions)
                ?? new List<ClassificationRule>();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, ClassificationRule>>(json, SerializerOptions)?
                .Values
                .ToArray()
                ?? Array.Empty<ClassificationRule>();
        }

        return Array.Empty<ClassificationRule>();
    }
}
