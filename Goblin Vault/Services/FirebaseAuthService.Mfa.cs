using System.Net.Http.Json;
using System.Text.Json;

namespace Goblin_Vault.Services;

public sealed partial class FirebaseAuthService
{
    internal sealed record Factor(string Id, string Name)
    {
        internal bool IsRecoveryDevice => Name.StartsWith(DeviceFactorPrefix, StringComparison.Ordinal);
        internal string Display => IsRecoveryDevice ? L.T("Recovery device") + " · " + Name[DeviceFactorPrefix.Length..].Split(" · ")[0] : Name;
    }
    internal sealed record AccountSecurity(bool Verified, IReadOnlyList<Factor> Factors);
    internal sealed class Enrollment(string uid, string session, string secret, string uri)
    {
        internal string UserId { get; } = uid;
        internal string Session { get; } = session;
        internal string Secret { get; } = secret;
        internal string Uri { get; } = uri;
    }
    private string pendingCredential = "";
    internal IReadOnlyList<Factor> ChallengeFactors { get; private set; } = [];
    internal void ClearChallenge() { pendingCredential = ""; ChallengeFactors = []; }

    private static List<Factor> Factors(JsonElement account)
    {
        var result = new List<Factor>();
        if (account.TryGetProperty("mfaInfo", out var factors) && factors.ValueKind == JsonValueKind.Array)
            foreach (var item in factors.EnumerateArray())
                if (item.TryGetProperty("totpInfo", out _) && Read(item, "mfaEnrollmentId") is { Length: > 0 } id)
                    result.Add(new(id, Read(item, "displayName") is { Length: > 0 } name ? name : "Authenticator"));
        return result;
    }
    private bool CaptureChallenge(JsonElement root)
    {
        var pending = Read(root, "mfaPendingCredential");
        if (pending.Length == 0) return false;
        ChallengeFactors = Factors(root).Where(f => !f.IsRecoveryDevice).ToList();
        pendingCredential = ChallengeFactors.Count > 0 ? pending : "";
        Fail(ChallengeFactors.Count > 0 ? "Enter the code from your authenticator." : "This account requires a different second factor.");
        return true;
    }
    private async Task<JsonElement?> AuthPost(string method, object payload, bool v2 = false)
    {
        try
        {
            var url = v2 ? $"https://identitytoolkit.googleapis.com/v2/accounts/{method}?key=" + Uri.EscapeDataString(_settings.WebApiKey) : Endpoint(method);
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
            request.Headers.Add("X-Firebase-Locale", L.Current.Language);
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (response.IsSuccessStatusCode) return json.RootElement.Clone();
            Error(json.RootElement);
        }
        catch { Fail("Could not connect. Check your internet connection and try again."); }
        return null;
    }
    private async Task<JsonElement?> Lookup(string token)
    {
        var response = await AuthPost("accounts:lookup", new { idToken = token });
        if (response is { } r && r.TryGetProperty("users", out var users) && users.GetArrayLength() == 1) return users[0];
        return null;
    }
    internal async Task<AccountSecurity?> SecurityAsync()
    {
        var uid = UserId;
        var token = await GetIdTokenAsync();
        if (token is null || await Lookup(token) is not { } account || uid != UserId || Read(account, "localId") != uid) return null;
        return new(account.TryGetProperty("emailVerified", out var verified) && verified.ValueKind == JsonValueKind.True, Factors(account));
    }
    internal async Task<bool> VerifyEmailAsync()
    {
        var token = await GetIdTokenAsync();
        return token is not null && await AuthPost("accounts:sendOobCode", new { requestType = "VERIFY_EMAIL", idToken = token }) is not null;
    }
    internal async Task<Enrollment?> StartEnrollmentAsync()
    {
        var uid = UserId;
        // An address can be verified in the browser after the current ID token was issued.
        var token = await GetIdTokenAsync(refresh: true);
        if (token is null || await AuthPost("mfaEnrollment:start", new { idToken = token, totpEnrollmentInfo = new { } }, true) is not { } result ||
            uid != UserId || !result.TryGetProperty("totpSessionInfo", out var info)) return null;
        string secret = Read(info, "sharedSecretKey"), session = Read(info, "sessionInfo");
        string algorithm = Read(info, "hashingAlgorithm").Replace("-", "").ToUpperInvariant();
        // The app accepts six-digit codes and its enrolled recovery device uses this same TOTP profile.
        if (secret.Length == 0 || session.Length == 0 || algorithm != "SHA1" ||
            Read(info, "verificationCodeLength") != "6" || Read(info, "periodSec") != "30")
        {
            Fail("Authenticator setup is unavailable for this project.");
            return null;
        }
        var label = Uri.EscapeDataString("Goblin Vault") + ":" + Uri.EscapeDataString(Email);
        var uri = $"otpauth://totp/{label}?secret={Uri.EscapeDataString(secret)}&issuer=Goblin%20Vault&algorithm=SHA1&digits=6&period=30";
        return new(uid, session, secret, uri);
    }
    private bool ValidOtp(string code) => code.Length == 6 && code.All(char.IsAsciiDigit) || Fail("Enter the six-digit authenticator code.");
    private async Task<Session?> FinalizeTotp(string pending, string factor, string code)
    {
        var reply = await AuthPost("mfaSignIn:finalize", new { mfaEnrollmentId = factor, mfaPendingCredential = pending,
            totpVerificationInfo = new { verificationCode = code } }, true);
        if (reply is not { } r || Read(r, "idToken") is not { Length: > 0 } id || Read(r,"refreshToken") is not { Length: > 0 } refresh) return null;
        if (await Lookup(id) is not { } account || Read(account,"localId") is not { Length: > 0 } uid) return null;
        return new(Read(account,"email"), uid, id, refresh, Expiry(r,"expiresIn"));
    }
    internal async Task<bool> FinishChallengeAsync(string factor, string code)
    {
        await _gate.WaitAsync();
        try
        {
            var pending = pendingCredential;
            if (!ValidOtp(code) || pending.Length == 0 || !ChallengeFactors.Any(f => f.Id == factor)) return false;
            var session = await FinalizeTotp(pending, factor, code);
            if (session is null || pending != pendingCredential) return false;
            _session = session;
            ClearChallenge();
            await SaveAsync();
            return true;
        }
        finally { _gate.Release(); }
    }
    internal async Task<bool> FinishEnrollmentAsync(Enrollment enrollment, string code, string name)
        => await FinishEnrollmentAsync(enrollment, code, name, recoveryDevice: false);

    private async Task<bool> FinishEnrollmentAsync(Enrollment enrollment, string code, string name, bool recoveryDevice)
    {
        if (!ValidOtp(code)) return false;
        if (!recoveryDevice && name.StartsWith(DeviceFactorPrefix, StringComparison.Ordinal))
            return Fail("Choose another authenticator name.");
        var token = await GetIdTokenAsync();
        if (token is null) return false;
        await _gate.WaitAsync();
        try
        {
            if (_session is null || enrollment.UserId != UserId) return false;
            var reply = await AuthPost("mfaEnrollment:finalize", new { idToken = token, displayName = name,
                totpVerificationInfo = new { sessionInfo = enrollment.Session, verificationCode = code } }, true);
            if (reply is not { } r || enrollment.UserId != UserId || Read(r,"idToken") is not { Length: > 0 } id ||
                Read(r,"refreshToken") is not { Length: > 0 } refresh) return false;
            _session = _session! with { IdToken = id, RefreshToken = refresh, ExpiresAt = Expiry(r,"expiresIn"), NeedsEnrollment = false };
            await SaveAsync(); return true;
        }
        finally { _gate.Release(); }
    }
    internal async Task<bool> RemoveFactorAsync(string id)
    {
        var uid = UserId;
        var token = await GetIdTokenAsync();
        if (token is null) return false;
        await _gate.WaitAsync();
        try
        {
            if (_session is null || UserId != uid || await Lookup(token) is not { } account || Read(account, "localId") != uid) return false;
            var factors = Factors(account);
            if (!factors.Any(f => f.Id == id) || !factors.Any(f => f.Id != id && !f.IsRecoveryDevice)) return Fail("Add another authenticator first.");
            var reply = await AuthPost("mfaEnrollment:withdraw", new { idToken = token, mfaEnrollmentId = id }, true);
            if (reply is not { } r || UserId != uid) return false;
            if (Read(r, "idToken") is not { Length: > 0 } newId || Read(r, "refreshToken") is not { Length: > 0 } refresh)
            { SignOut(); return true; }
            _session = _session! with { IdToken = newId, RefreshToken = refresh, ExpiresAt = Expiry(r, "expiresIn") };
            await SaveAsync(); return true;
        }
        finally { _gate.Release(); }
    }
}
