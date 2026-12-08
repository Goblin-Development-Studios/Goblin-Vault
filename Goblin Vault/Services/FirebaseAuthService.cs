using System.Net.Http.Json;
using System.Text.Json;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed partial class FirebaseAuthService : IFirebaseAuthService
{
    private const string SessionKey = "goblin-vault.account-session";
    private readonly FirebaseRealtimeDatabaseSettings _settings;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Session? _session;
    private bool _restored;
    private sealed record Session(string Email, string UserId, string IdToken, string RefreshToken, DateTimeOffset ExpiresAt, bool NeedsEnrollment = false);
    internal bool NeedsEnrollment => _session?.NeedsEnrollment == true;
    public static FirebaseAuthService Instance { get; } = new(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
    public FirebaseAuthService(FirebaseRealtimeDatabaseSettings settings, HttpClient httpClient) { _settings = settings; _http = httpClient; }
    public string Email => _session?.Email ?? "";
    public string UserId => _session?.UserId ?? "";
    public bool IsSignedIn => _session is not null;
    public string LastError { get; private set; } = "";
    public string Status => LastError.Length > 0 ? LastError : IsSignedIn ? L.F($"Signed in as {Email}") : L.T("Sign in to continue.");
    public void ConfigureApiKey(string webApiKey) => _settings.WebApiKey = webApiKey;

    public async Task RestoreAsync()
    {
        if (_restored) return;
        _restored = true;
        try
        {
            var saved = await SecureStorage.Default.GetAsync(SessionKey);
            if (saved is not null) _session = JsonSerializer.Deserialize<Session>(saved);
            else
            {
                var token = await SecureStorage.Default.GetAsync("firebase.auth.refreshToken");
                var uid = Preferences.Get("firebase.auth.userId", "");
                if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(uid))
                    _session = new(Preferences.Get("firebase.auth.email", ""), uid,
                        await SecureStorage.Default.GetAsync("firebase.auth.idToken") ?? "", token, DateTimeOffset.MinValue);
            }
            if (_session is not null && (string.IsNullOrWhiteSpace(_session.UserId) || string.IsNullOrWhiteSpace(_session.RefreshToken))) _session = null;
        }
        catch { _session = null; LastError = L.T("Please sign in again on this device."); }
    }
    public bool SignUpWithEmailPassword(string email, string password) => SignInEmailAsync(email, password, true).GetAwaiter().GetResult();
    public bool SignInWithEmailPassword(string email, string password) => SignInEmailAsync(email, password, false).GetAwaiter().GetResult();
    public async Task<bool> SignInEmailAsync(string email, string password, bool create)
    {
        if (!System.Net.Mail.MailAddress.TryCreate(email.Trim(), out var address) || address.Address != email.Trim()) return Fail("Enter a valid email address.");
        if (password.Length < (create ? 6 : 1)) return Fail(create ? "Use a password with at least 6 characters." : "Enter your password.");
        return await AuthenticateAsync(create ? "accounts:signUp" : "accounts:signInWithPassword", new { email = email.Trim(), password, returnSecureToken = true }).ConfigureAwait(false);
    }
    public Task<bool> SignInGoogleAsync(string idToken) => AuthenticateAsync("accounts:signInWithIdp", new {
        postBody = "id_token=" + Uri.EscapeDataString(idToken) + "&providerId=google.com", requestUri = "http://localhost", returnSecureToken = true, returnIdpCredential = true
    });
    private async Task<bool> AuthenticateAsync(string method, object payload)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ClearChallenge();
            if (!_settings.HasWebApiKey) return Fail("Sign-in is not available in this build yet. Please contact the app developer.");
            using var response = await _http.PostAsJsonAsync(Endpoint(method), payload).ConfigureAwait(false);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var root = body.RootElement;
            if (CaptureChallenge(root)) return false;
            if (!response.IsSuccessStatusCode) return Error(root);
            if (root.TryGetProperty("needConfirmation", out var confirm) && confirm.GetBoolean()) return Fail("This email already uses another sign-in method. Sign in with that method first.");
            _session = new(Read(root, "email"), Read(root, "localId"), Read(root, "idToken"), Read(root, "refreshToken"), Expiry(root, "expiresIn"), NeedsEnrollment: true);
            if (string.IsNullOrEmpty(UserId) || string.IsNullOrEmpty(_session.RefreshToken)) { _session = null; return Fail("Sign-in could not be completed. Please try again."); }
            await SaveAsync().ConfigureAwait(false);
            return true;
        }
        catch { return Fail("Could not connect. Check your internet connection and try again."); }
        finally { _gate.Release(); }
    }
    public async Task<bool> ResetPasswordAsync(string email)
    {
        if (!System.Net.Mail.MailAddress.TryCreate(email.Trim(), out _)) return Fail("Enter a valid email address.");
        if (!_settings.HasWebApiKey) return Fail("Sign-in is not available in this build yet. Please contact the app developer.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint("accounts:sendOobCode")) { Content = JsonContent.Create(new { requestType = "PASSWORD_RESET", email = email.Trim() }) };
            request.Headers.Add("X-Firebase-Locale", L.Current.Language);
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (!response.IsSuccessStatusCode && ReadError(body.RootElement) != "EMAIL_NOT_FOUND") return Error(body.RootElement);
            LastError = ""; return true;
        }
        catch { return Fail("Could not connect. Check your internet connection and try again."); }
    }
    public bool TryGetIdToken(out string idToken) { idToken = GetIdTokenAsync().GetAwaiter().GetResult() ?? ""; return idToken.Length > 0; }
    public Task<string?> GetIdTokenAsync() => GetIdTokenAsync(false);
    private async Task<string?> GetIdTokenAsync(bool refresh)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_session is null) { Fail("Please sign in again on this device."); return null; }
            if (!refresh && _session.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return _session.IdToken;
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = _session.RefreshToken });
            using var response = await _http.PostAsync("https://securetoken.googleapis.com/v1/token?key=" + Uri.EscapeDataString(_settings.WebApiKey), content).ConfigureAwait(false);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (!response.IsSuccessStatusCode)
            {
                var code = ReadError(body.RootElement);
                if (code is "INVALID_REFRESH_TOKEN" or "TOKEN_EXPIRED" or "USER_DISABLED" or "USER_NOT_FOUND") SignOut();
                Error(body.RootElement); return null;
            }
            var root = body.RootElement;
            if (Read(root, "user_id") != UserId) { SignOut(); Fail("Please sign in again on this device."); return null; }
            _session = _session with { IdToken = Read(root, "id_token"), RefreshToken = Read(root, "refresh_token"), ExpiresAt = Expiry(root, "expires_in") };
            await SaveAsync().ConfigureAwait(false);
            return _session.IdToken;
        }
        catch { Fail("Saved on this device. Sync will resume when you are online."); return null; }
        finally { _gate.Release(); }
    }
    public void SignOut()
    {
        ClearChallenge();
        _session = null;
        foreach (var key in new[] { SessionKey, "firebase.auth.idToken", "firebase.auth.refreshToken" })
            try { SecureStorage.Default.Remove(key); } catch { }
        foreach (var key in new[] { "firebase.auth.email", "firebase.auth.userId", "firebase.auth.expiresAtUnix" }) Preferences.Remove(key);
    }
    private async Task SaveAsync()
    {
        LastError = "";
        try { await SecureStorage.Default.SetAsync(SessionKey, JsonSerializer.Serialize(_session)).ConfigureAwait(false); }
        catch { LastError = L.T("You are signed in for this session. This device could not securely remember your account."); }
    }
    private string Endpoint(string method) => "https://identitytoolkit.googleapis.com/v1/" + method + "?key=" + Uri.EscapeDataString(_settings.WebApiKey);
    private bool Fail(string message) { LastError = L.T(message); return false; }
    private bool Error(JsonElement root) => Fail(ReadError(root) switch {
        "EMAIL_EXISTS" => "That email is already registered. Try signing in.",
        "EMAIL_NOT_FOUND" or "INVALID_PASSWORD" or "INVALID_LOGIN_CREDENTIALS" => "Email or password is incorrect.",
        "INVALID_EMAIL" => "Enter a valid email address.",
        "TOO_MANY_ATTEMPTS_TRY_LATER" => "Too many attempts. Please try again later.",
        "USER_DISABLED" => "This account is disabled. Please contact support.",
        "INVALID_VERIFICATION_CODE" => "Check the current six-digit code and try again.",
        "INVALID_MFA_SESSION" or "SESSION_EXPIRED" or "MISSING_MFA_PENDING_CREDENTIAL" => "This request expired. Start again.",
        "UNVERIFIED_EMAIL" => "Verify your email address before adding an authenticator.",
        "CREDENTIAL_TOO_OLD_LOGIN_AGAIN" or "TOKEN_EXPIRED_LOGIN_AGAIN" => "Sign in again before changing your authenticator.",
        "UNSUPPORTED_FIRST_FACTOR" or "MFA_DISABLED" => "Authenticator setup is unavailable for this project.",
        "OPERATION_NOT_ALLOWED" or "CONFIGURATION_NOT_FOUND" => "This sign-in method is not available yet.",
        "INVALID_REFRESH_TOKEN" or "TOKEN_EXPIRED" or "USER_NOT_FOUND" => "Please sign in again on this device.",
        "FEDERATED_USER_ID_ALREADY_LINKED" or "NEED_CONFIRMATION" => "This email already uses another sign-in method. Sign in with that method first.",
        _ => "Sign-in could not be completed. Please try again."
    });
    private static string ReadError(JsonElement root) => root.TryGetProperty("error", out var error) ? Read(error, "message") : "";
    private static string Read(JsonElement root, string key) => root.TryGetProperty(key, out var value) ? value.ToString() : "";
    private static DateTimeOffset Expiry(JsonElement root, string key) => DateTimeOffset.UtcNow.AddSeconds(int.TryParse(Read(root, key), out var n) ? n : 3600);
}
