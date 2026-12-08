using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Goblin_Vault.Services;

public static class GoogleAccountSignIn
{
    public static bool IsConfigured =>
#if WINDOWS
        !string.IsNullOrWhiteSpace(FirebaseClientConfiguration.Current.GoogleDesktopClientId) &&
        !string.IsNullOrWhiteSpace(FirebaseClientConfiguration.Current.GoogleDesktopClientSecret);
#elif ANDROID
        !string.IsNullOrWhiteSpace(FirebaseClientConfiguration.Current.GoogleWebClientId);
#else
        false;
#endif
    public static async Task<string> GetIdTokenAsync()
    {
#if WINDOWS
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var cancellation = timeout.Token;
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var nonce = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/callback/";
        var clientId = FirebaseClientConfiguration.Current.GoogleDesktopClientId;
        var url = "https://accounts.google.com/o/oauth2/v2/auth?" + Query(new() {
            ["client_id"] = clientId, ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = "openid email profile",
            ["state"] = state, ["nonce"] = nonce, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["prompt"] = "select_account"
        });
        if (!await Browser.Default.OpenAsync(new Uri(url), BrowserLaunchMode.SystemPreferred)) throw new InvalidOperationException();
        string code;
        while (true)
        {
            using var connection = await listener.AcceptTcpClientAsync(cancellation);
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            var line = await reader.ReadLineAsync(cancellation) ?? "";
            if (line.Length > 8192) throw new InvalidDataException();
            var parts = line.Split(' ');
            var callback = parts.Length == 3 && parts[0] == "GET" ? new Uri(new Uri(redirect), parts[1]) : null;
            var args = callback is null ? new Dictionary<string, string>() : ParseQuery(callback.Query);
            var valid = callback?.AbsolutePath == "/callback/" && args.GetValueOrDefault("state") == state;
            var message = valid ? "You can return to Goblin Vault." : "Invalid sign-in response.";
            var body = Encoding.UTF8.GetBytes(message);
            var headers = Encoding.ASCII.GetBytes($"HTTP/1.1 {(valid ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, cancellation); await stream.WriteAsync(body, cancellation); await stream.FlushAsync(cancellation);
            if (!valid) continue;
            if (args.ContainsKey("error")) throw new OperationCanceledException();
            code = args.GetValueOrDefault("code") ?? throw new InvalidDataException(); break;
        }
        using var http = new HttpClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["client_id"] = clientId, ["client_secret"] = FirebaseClientConfiguration.Current.GoogleDesktopClientSecret,
            ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code"
        });
        using var response = await http.PostAsync("https://oauth2.googleapis.com/token", form, cancellation);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
        var token = json.RootElement.GetProperty("id_token").GetString() ?? throw new InvalidDataException();
        ValidateNonce(token, nonce);
        return token;
#elif ANDROID
        return await AndroidGoogleAccountSignIn.GetIdTokenAsync();
#else
        await Task.CompletedTask; throw new PlatformNotSupportedException();
#endif
    }
    internal static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static void ValidateNonce(string idToken, string expected)
    {
        var part = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
        part = part.PadRight((part.Length + 3) / 4 * 4, '=');
        using var payload = JsonDocument.Parse(Convert.FromBase64String(part));
        if (payload.RootElement.GetProperty("nonce").GetString() != expected) throw new InvalidDataException();
        // Firebase verifies the signature, issuer, expiry and audience when exchanging this token.
    }
    private static string Query(Dictionary<string, string> values) => string.Join("&", values.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    private static Dictionary<string, string> ParseQuery(string query) => query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");
}
