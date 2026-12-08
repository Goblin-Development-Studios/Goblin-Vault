using System.Net.Http.Json;
using System.Text.Json;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Repositories;

public sealed class FirebasePaymentBookRepository
{
    public static FirebasePaymentBookRepository Instance { get; } = new();
    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static async Task<Uri> Endpoint()
    {
        var settings = FirebaseRealtimeDatabaseSettings.Instance;
        var auth = FirebaseAuthService.Instance;
        if (!settings.IsActive || !auth.IsSignedIn) throw new InvalidOperationException("Sign in before syncing payment plans.");
        var token = await Task.Run(() => auth.TryGetIdToken(out var value) ? value : throw new InvalidOperationException(auth.LastError));
        return FirebaseRealtimeDatabaseSettings.BuildEndpoint(settings.DatabaseUrl,
            FirebaseRealtimeDatabaseSettings.ResolveRootPath(settings.RootPath, true, auth.UserId), token, "paymentBook")
            ?? throw new InvalidOperationException("The Firebase database URL is invalid.");
    }
    public async Task UploadAsync(PaymentBook book)
    {
        using var result = await _client.PutAsJsonAsync(await Endpoint(), book, new JsonSerializerOptions());
        if (!result.IsSuccessStatusCode) throw new IOException(FirebaseErrorFormatter.FromResponse("Payment upload failed", result));
    }
    public async Task<PaymentBook?> DownloadAsync()
    {
        using var result = await _client.GetAsync(await Endpoint());
        if (!result.IsSuccessStatusCode) throw new IOException(FirebaseErrorFormatter.FromResponse("Payment download failed", result));
        var json = await result.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(json) || json.Trim() == "null" ? null : JsonSerializer.Deserialize<PaymentBook>(json);
    }
}
