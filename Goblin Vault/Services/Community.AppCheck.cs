using System.Security.Cryptography;
using System.Text;
#if ANDROID
using Android.Gms.Extensions;
using Firebase.AppCheck;
using Firebase.AppCheck.PlayIntegrity;
#endif

namespace Goblin_Vault.Services;

internal sealed partial class Community
{
    private sealed class SharingUnavailable(string reason) : InvalidOperationException(reason);
    private static SharingUnavailable CheckFailed() =>
        new(L.T("Could not verify this device for sharing. Your personal vault still works."));

#if ANDROID
    internal static void InitializeAppCheck() =>
        FirebaseAppCheck.Instance.InstallAppCheckProviderFactory(PlayIntegrityAppCheckProviderFactory.Instance);
#endif

#if WINDOWS
    private string? desktopToken;
    private DateTimeOffset refreshTokenAt;

    private static CngKey DeviceKey()
    {
#if DEBUG && SHARING_DESKTOP_TEST
        return DesktopPair.OpenEphemeralKey();
#else
        const string name = "GoblinVault.Sharing.v1";
        return CngKey.Exists(name) ? CngKey.Open(name) : CngKey.Create(CngAlgorithm.ECDsaP256, name,
            new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.None, KeyUsage = CngKeyUsages.Signing });
#endif
    }

    private static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    internal string ApprovalCode()
    {
        if (uid.Length == 0 || uid != FirebaseAuthService.Instance.UserId) throw CheckFailed();
        using var key = DeviceKey();
        using var signer = new ECDsaCng(key);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        return Digest(Encoding.UTF8.GetBytes(uid + "\n" + publicKey));
    }

    private string DeviceProof(byte[] body)
    {
        using var key = DeviceKey();
        using var signer = new ECDsaCng(key);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var nonce = Guid.NewGuid().ToString("N");
        var message = Encoding.UTF8.GetBytes(string.Join("\n", "gv1", uid, time, nonce, Digest(body)));
        var signature = signer.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return string.Join(".", publicKey, time, nonce, Convert.ToBase64String(signature));
    }
#endif

    private async Task<string> AppCheckTokenAsync(string bearer)
    {
#if ANDROID
        try {
            var result = await FirebaseAppCheck.Instance.GetAppCheckToken(false)
                .AsAsync<AppCheckToken>().WaitAsync(TimeSpan.FromSeconds(20), lifetime.Token);
            if (!string.IsNullOrEmpty(result?.Token)) return result.Token;
        } catch (Exception error) when (!lifetime.IsCancellationRequested) {
#if DEBUG
            // SDK errors may contain request details. Log only known diagnostics.
            var diagnostic = new[] { "App attestation failed", "Too many attempts", "API key not valid",
                "PERMISSION_DENIED", "SERVICE_DISABLED", "CLOUD_PROJECT_NUMBER_IS_INVALID",
                "PLAY_STORE_NOT_FOUND", "API_NOT_AVAILABLE", "NETWORK_ERROR", "not initialized" }
                .FirstOrDefault(part => error.ToString().Contains(part, StringComparison.OrdinalIgnoreCase));
            global::Android.Util.Log.Warn("GVSharing", $"App Check failed ({error.GetType().Name}): {diagnostic ?? "unknown"}");
#endif
        }
        throw CheckFailed();
#elif WINDOWS
        if (desktopToken != null && DateTimeOffset.UtcNow < refreshTokenAt) return desktopToken;
        var result = await Post(new { op = "attest" }, bearer, null);
        desktopToken = result.GetProperty("token").GetString() ?? throw CheckFailed();
        refreshTokenAt = DateTimeOffset.UtcNow.AddMinutes(25);
        return desktopToken;
#else
        await Task.CompletedTask;
        throw CheckFailed();
#endif
    }
}
