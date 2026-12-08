using System.Net.Http;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseBudgetPlanRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly IFirebaseAuthService _authService;
    private readonly HttpClient _httpClient;

    public static FirebaseBudgetPlanRepository Instance { get; } = new(
        FirebaseRealtimeDatabaseSettings.Instance,
        FirebaseAuthService.Instance,
        new HttpClient { Timeout = TimeSpan.FromSeconds(12) });

    public FirebaseBudgetPlanRepository(
        FirebaseRealtimeDatabaseSettings settings,
        IFirebaseAuthService authService,
        HttpClient httpClient)
    {
        _settings = settings;
        _authService = authService;
        _httpClient = httpClient;
    }

    public string StorePath => _settings.BuildBudgetPlanEndpoint(_authService.UserId)?.ToString()
        ?? "Firebase Realtime Database URL not configured";

    public string LastError { get; private set; } = string.Empty;

    public MonthlyBudgetPlan? LoadPlan()
    {
        LastError = string.Empty;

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
                LastError = FirebaseErrorFormatter.FromResponse("Firebase budget load failed", response);
                return null;
            }

            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            {
                return null;
            }

            var record = JsonSerializer.Deserialize<BudgetPlanRecord>(json, SerializerOptions);
            return record?.ToPlan();
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase budget load failed", ex);
            return null;
        }
    }

    public void SavePlan(MonthlyBudgetPlan plan)
    {
        LastError = string.Empty;

        if (!TryBuildEndpoint(out var endpoint))
        {
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(BudgetPlanRecord.FromPlan(plan), SerializerOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = _httpClient.PutAsync(endpoint, content).GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
            {
                LastError = FirebaseErrorFormatter.FromResponse("Firebase budget save failed", response);
            }
        }
        catch (Exception ex)
        {
            LastError = FirebaseErrorFormatter.FromException("Firebase budget save failed", ex);
        }
    }

    private bool TryBuildEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        string? idToken = null;
        string? userId = null;

        if (!_settings.IsActive)
        {
            LastError = "Enable Firebase Realtime Database before syncing the budget plan.";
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

        endpoint = _settings.BuildBudgetPlanEndpoint(userId, idToken);

        if (endpoint is not null)
        {
            return true;
        }

        LastError = "Firebase Realtime Database URL is invalid.";
        return false;
    }

    private sealed class BudgetPlanRecord
    {
        public decimal MonthlyIncomeChf { get; init; }
        public decimal FixedCostsChf { get; init; }
        public decimal SavingsAllocationChf { get; init; }
        public decimal VariableSpendBudgetChf { get; init; }
        public bool IsConfigured { get; init; }

        public static BudgetPlanRecord FromPlan(MonthlyBudgetPlan plan)
        {
            return new BudgetPlanRecord
            {
                MonthlyIncomeChf = plan.MonthlyIncomeChf,
                FixedCostsChf = plan.FixedCostsChf,
                SavingsAllocationChf = plan.SavingsAllocationChf,
                VariableSpendBudgetChf = plan.VariableSpendBudgetChf,
                IsConfigured = plan.IsConfigured
            };
        }

        public MonthlyBudgetPlan ToPlan()
        {
            return new MonthlyBudgetPlan
            {
                MonthlyIncomeChf = MonthlyIncomeChf,
                FixedCostsChf = FixedCostsChf,
                SavingsAllocationChf = SavingsAllocationChf,
                VariableSpendBudgetChf = VariableSpendBudgetChf,
                IsConfigured = IsConfigured
            };
        }
    }
}
