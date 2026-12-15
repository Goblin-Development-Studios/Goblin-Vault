using System.Reflection;
using System.Text.Json;

namespace Goblin_Vault.Services;

// Public client identifiers, bundled by the developer. Never put service-account credentials here.
public sealed record FirebaseClientConfiguration
{
    public string ApiKey { get; init; } = "";
    public string CommunityUrl { get; init; } = "";
    public string AndroidAppId { get; init; } = "";
    public string MessagingSenderId { get; init; } = "";
    public string MessagingApiKey { get; init; } = "";
    public string WindowsPushObjectId { get; init; } = "";
    public string DatabaseUrl { get; init; } = "https://goblin-vault-default-rtdb.europe-west1.firebasedatabase.app";
    public string GoogleWebClientId { get; init; } = "";
    public string GoogleDesktopClientId { get; init; } = "";
    // Google requires this installed-app client value at its token endpoint. It cannot
    // be kept confidential in a desktop app; PKCE protects each authorization code.
    // This is never a Web client secret or a Firebase administrator credential.
    public string GoogleDesktopClientSecret { get; init; } = "";
    public static FirebaseClientConfiguration Current { get; } = Read();
    private static FirebaseClientConfiguration Read()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Goblin_Vault.firebase-client.json");
        return stream is null ? new() : JsonSerializer.Deserialize<FirebaseClientConfiguration>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
    }
}
