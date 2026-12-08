using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OtpNet;

namespace Goblin_Vault.Services;

public sealed partial class FirebaseAuthService
{
    private const string MailHost = "goblin-vault.firebaseapp.com";
    private const string DeviceFactorPrefix = "Goblin Vault recovery · ";
    // The factor belongs to this installation. Only Firebase receives its enrollment proof.
    private sealed record DeviceFactor(string Uid, string Name, string Secret);
    private static string DeviceSlot(string email) => "goblin-vault.recovery." +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToUpperInvariant())));

    private static async Task<DeviceFactor?> LocalFactor(string email)
    {
        try
        {
            var value = await SecureStorage.Default.GetAsync(DeviceSlot(email));
            return value is null ? null : JsonSerializer.Deserialize<DeviceFactor>(value);
        }
        catch { return null; }
    }

    internal async Task<bool> IsRecoveryDeviceAsync(AccountSecurity info) =>
        await LocalFactor(Email) is { } local && local.Uid == UserId && info.Factors.Any(f => f.Name == local.Name);

    internal async Task<bool> TrustForRecoveryAsync(string deviceName)
    {
        var uid = UserId;
        var email = Email;
        var info = await SecurityAsync();
        if (AccountSync.Current?.Access != VaultAccess.Ready || AccountData.UserId != uid || info is not { Verified: true } || info.Factors.Count == 0)
            return Fail("Unlock your records and enroll an authenticator first.");
        if (await IsRecoveryDeviceAsync(info)) return true;
        var enrollment = await StartEnrollmentAsync();
        if (enrollment is null || UserId != uid || enrollment.UserId != uid) return false;
        string label = deviceName.Trim();
        if (label.Length > 40) label = label[..40];
        var name = DeviceFactorPrefix + label + " · " + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var record = new DeviceFactor(uid, name, enrollment.Secret);
        try
        {
            // Save before finalizing so an interrupted response never strands an enrolled factor.
            await SecureStorage.Default.SetAsync(DeviceSlot(email), JsonSerializer.Serialize(record));
            if (await LocalFactor(email) != record) throw new IOException();
        }
        catch { return Fail("This device could not securely save its recovery credential."); }
        return await FinishEnrollmentAsync(enrollment, DeviceCode(record), name, recoveryDevice: true);
    }

    private static string DeviceCode(DeviceFactor record)
    {
        var seed = Base32Encoding.ToBytes(record.Secret);
        try { return new Totp(seed).ComputeTotp(); }
        finally { CryptographicOperations.ZeroMemory(seed); }
    }

    internal async Task<bool> SendRecoveryEmailAsync(string email)
    {
        var local = await LocalFactor(email);
        if (local is null || (IsSignedIn && UserId != local.Uid)) return Fail("Use a device you previously enabled for recovery.");
        return await AuthPost("accounts:sendOobCode", new { requestType = "EMAIL_SIGNIN", email = email.Trim(),
            continueUrl = "https://" + MailHost, canHandleCodeInApp = true }) is not null;
    }

    private string? EmailActionCode(string link, bool nested = false)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host != MailHost || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (!nested && uri.AbsolutePath == "/__/auth/links" && query["link"] is { } inner)
            return EmailActionCode(inner, nested: true);
        return uri.AbsolutePath == "/__/auth/action" && query["mode"] == "signIn" &&
            query["apiKey"] == _settings.WebApiKey && query["oobCode"] is { Length: > 0 and <= 2048 } code ? code : null;
    }

    internal async Task<bool> RecoverOnDeviceAsync(string email, string link)
    {
        var local = await LocalFactor(email);
        var code = EmailActionCode(link);
        if (local is null || code is null) return Fail("Use the Firebase sign-in link on your recovery device.");
        await _gate.WaitAsync();
        try
        {
            if (IsSignedIn && UserId != local.Uid) return false;
            var initial = _session;
            var first = await AuthPost("accounts:signInWithEmailLink", new { email = email.Trim(), oobCode = code });
            if (first is not { } r) return false;
            var matches = Factors(r).Where(f => f.Name == local.Name).ToList();
            if (Read(r, "mfaPendingCredential") is not { Length: > 0 } pending || matches.Count != 1)
                return Fail("This device is no longer enrolled for recovery.");
            var reply = await FinalizeTotp(pending, matches[0].Id, DeviceCode(local));
            if (reply is null || reply.UserId != local.Uid || !string.Equals(reply.Email, email.Trim(), StringComparison.OrdinalIgnoreCase) || initial != _session)
                return Fail("Recovery could not be verified for this account.");
            ClearChallenge();
            _session = reply;
            await SaveAsync();
            return true;
        }
        finally { _gate.Release(); }
    }
}
