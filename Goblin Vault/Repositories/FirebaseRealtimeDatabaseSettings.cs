using Microsoft.Maui.Storage;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseRealtimeDatabaseSettings
{
    private const string UseRealtimeDatabaseKey = "firebase.realtimeDatabase.use";
    private const string DatabaseUrlKey = "firebase.realtimeDatabase.databaseUrl";
    private const string RootPathKey = "firebase.realtimeDatabase.rootPath";
    private const string WebApiKeyKey = "firebase.authentication.webApiKey";
    private const string UseAuthenticatedUserPathKey = "firebase.realtimeDatabase.useAuthenticatedUserPath";
    private const string DefaultDatabaseUrl = "https://goblin-vault-default-rtdb.europe-west1.firebasedatabase.app";
    private const string DefaultRootPath = "goblin-vault/v1/personal";

    public static FirebaseRealtimeDatabaseSettings Instance { get; } = new();

    private FirebaseRealtimeDatabaseSettings()
    {
    }

    public bool UseRealtimeDatabase
    {
        get => Preferences.Get(UseRealtimeDatabaseKey, false);
        set => Preferences.Set(UseRealtimeDatabaseKey, value);
    }

    public string DatabaseUrl
    {
        get => Goblin_Vault.Services.FirebaseClientConfiguration.Current.DatabaseUrl;
        set => Preferences.Set(DatabaseUrlKey, NormalizeDatabaseUrl(value));
    }

    public string RootPath
    {
        get => Preferences.Get(RootPathKey, DefaultRootPath);
        set => Preferences.Set(RootPathKey, NormalizeRootPath(value));
    }

    public string WebApiKey
    {
        get => string.IsNullOrWhiteSpace(Goblin_Vault.Services.FirebaseClientConfiguration.Current.ApiKey)
            ? Preferences.Get(WebApiKeyKey, string.Empty)
            : Goblin_Vault.Services.FirebaseClientConfiguration.Current.ApiKey;
        set => Preferences.Set(WebApiKeyKey, value.Trim());
    }

    public bool UseAuthenticatedUserPath
    {
        get => true;
        set => Preferences.Set(UseAuthenticatedUserPathKey, value);
    }

    public bool HasDatabaseUrl => !string.IsNullOrWhiteSpace(DatabaseUrl);
    public bool HasWebApiKey => !string.IsNullOrWhiteSpace(WebApiKey);
    // Signed-in workspaces publish through AccountSync's encrypted snapshot.
    public bool IsActive => UseRealtimeDatabase && HasDatabaseUrl && Goblin_Vault.Services.AccountSync.Current is null;
    public string TransactionsPath => $"{RootPath}/transactions";
    public string ClassificationRulesPath => $"{RootPath}/classificationRules";
    public string BudgetPlanPath => $"{RootPath}/budgetPlan";
    public string CloseLogPath => $"{RootPath}/closeLog";
    public string SavingsGoalsPath => $"{RootPath}/savingsGoals";
    public string SavingsGoalMovementsPath => $"{RootPath}/savingsGoalMovements";
    public string ForecastAssumptionsPath => $"{RootPath}/forecastAssumptions";
    public string ReceiptsPath => $"{RootPath}/receipts";
    public string ReceiptAttachmentsPath => $"{RootPath}/receiptAttachments";
    public string ReceiptOcrJobsPath => $"{RootPath}/receiptOcrJobs";

    public Uri? BuildTransactionsEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken);
    }

    public Uri? BuildClassificationRulesEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "classificationRules");
    }

    public Uri? BuildBudgetPlanEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "budgetPlan");
    }

    public Uri? BuildCloseLogEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "closeLog");
    }

    public Uri? BuildSavingsGoalsEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "savingsGoals");
    }

    public Uri? BuildSavingsGoalMovementsEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "savingsGoalMovements");
    }

    public Uri? BuildForecastAssumptionsEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "forecastAssumptions");
    }

    public Uri? BuildReceiptsEndpoint(string? userId = null, string? idToken = null)
    {
        return BuildEndpoint(DatabaseUrl, GetEffectiveRootPath(userId), idToken, "receipts");
    }

    public string GetEffectiveRootPath(string? userId)
    {
        return ResolveRootPath(RootPath, UseAuthenticatedUserPath, userId);
    }

    public static string ResolveRootPath(
        string rootPath,
        bool useAuthenticatedUserPath,
        string? userId)
    {
        if (useAuthenticatedUserPath && !string.IsNullOrWhiteSpace(userId))
        {
            return $"users/{userId}/goblin-vault/v1";
        }

        return NormalizeRootPath(rootPath);
    }

    public static Uri? BuildEndpoint(
        string databaseUrl,
        string rootPath,
        string? idToken = null,
        string collectionPath = "transactions")
    {
        var normalizedUrl = NormalizeDatabaseUrl(databaseUrl);

        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var baseUri))
        {
            return null;
        }

        var normalizedRootPath = NormalizeRootPath(rootPath);
        var normalizedCollectionPath = NormalizeCollectionPath(collectionPath);
        var basePath = baseUri.AbsolutePath.Trim('/');
        var path = string.IsNullOrWhiteSpace(basePath)
            ? $"{normalizedRootPath}/{normalizedCollectionPath}"
            : $"{basePath}/{normalizedRootPath}/{normalizedCollectionPath}";

        return new UriBuilder(baseUri)
        {
            Path = $"{path}.json",
            Query = string.IsNullOrWhiteSpace(idToken)
                ? string.Empty
                : $"auth={Uri.EscapeDataString(idToken)}"
        }.Uri;
    }

    public static string NormalizeDatabaseUrl(string value)
    {
        return value.Trim().TrimEnd('/');
    }

    public static string NormalizeRootPath(string value)
    {
        var path = value.Trim().Trim('/');
        return string.IsNullOrWhiteSpace(path)
            ? DefaultRootPath
            : path;
    }

    private static string NormalizeCollectionPath(string value)
    {
        var path = value.Trim().Trim('/');
        return string.IsNullOrWhiteSpace(path)
            ? "transactions"
            : path;
    }
}
