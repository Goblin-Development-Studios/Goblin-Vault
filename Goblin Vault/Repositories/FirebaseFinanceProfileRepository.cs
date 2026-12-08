using System.Net.Http.Json;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebaseFinanceProfileRepository(string identity) : IProfileRemote
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(25) };
    public static string Identity => $"{FirebaseRealtimeDatabaseSettings.Instance.DatabaseUrl}|{FirebaseRealtimeDatabaseSettings.Instance.RootPath}|{FirebaseAuthService.Instance.UserId}";
    private async Task<Uri> Endpoint()
    {
        var settings = FirebaseRealtimeDatabaseSettings.Instance;
        var auth = FirebaseAuthService.Instance;
        if (!settings.IsActive || !auth.IsSignedIn) throw new InvalidOperationException("Sign in before syncing your profile.");
        var token = await Task.Run(() => auth.TryGetIdToken(out var value) ? value : throw new InvalidOperationException(auth.LastError));
        if (Identity != identity) throw new InvalidOperationException("The connected account changed. Sync again using the selected account.");
        return FirebaseRealtimeDatabaseSettings.BuildEndpoint(settings.DatabaseUrl,
            FirebaseRealtimeDatabaseSettings.ResolveRootPath(settings.RootPath, true, auth.UserId), token, "financeProfile")
            ?? throw new InvalidOperationException("The Firebase database URL is invalid.");
    }
    public async Task<string> WriteAsync(FinanceProfile profile, string expectedETag)
    {
        FinanceProfileStore.Validate(profile);
        using var request = new HttpRequestMessage(HttpMethod.Put, await Endpoint()) { Content = JsonContent.Create(profile, options: new JsonSerializerOptions()) };
        request.Headers.TryAddWithoutValidation("if-match", expectedETag);
        request.Headers.TryAddWithoutValidation("X-Firebase-ETag", "true");
        using var result = await Client.SendAsync(request);
        if (result.StatusCode == System.Net.HttpStatusCode.PreconditionFailed) throw new IOException("Another device changed the profile. Both copies were kept; refresh before choosing which copy to use.");
        if (!result.IsSuccessStatusCode) throw new IOException(FirebaseErrorFormatter.FromResponse("Profile upload failed", result));
        return result.Headers.ETag?.ToString() ?? throw new IOException("Firebase did not return a version. Refresh to confirm the upload.");
    }
    public async Task<RemoteProfile> ReadAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, await Endpoint());
        request.Headers.TryAddWithoutValidation("X-Firebase-ETag", "true");
        using var result = await Client.SendAsync(request);
        if (!result.IsSuccessStatusCode) throw new IOException(FirebaseErrorFormatter.FromResponse("Profile download failed", result));
        var tag = result.Headers.ETag?.ToString() ?? throw new IOException("Firebase did not return a profile version.");
        var json = await result.Content.ReadAsStringAsync();
        if (Identity != identity) throw new InvalidOperationException("The connected account changed. Refresh your profile again.");
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null") return new(null, tag);
        var profile = JsonSerializer.Deserialize<FinanceProfile>(json) ?? throw new InvalidDataException("Empty profile.");
        FinanceProfileStore.Validate(profile); return new(profile, tag);
    }
}
