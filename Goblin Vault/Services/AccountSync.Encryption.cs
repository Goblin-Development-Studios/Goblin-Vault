using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed partial class AccountSync
{
    internal VaultAccess Access { get; private set; }
    private string KeySlot => "goblin-vault.v2." + _uid;
    internal async Task<byte[]> SharingKeyAsync()
    {
        var (key, active) = await LoadVaultKey();
        if (key is not null && active && SameAccount && Access == VaultAccess.Ready)
        {
            try { return HMACSHA256.HashData(key, "Goblin Vault/community/v1"u8); }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        throw new InvalidOperationException(L.T("Unlock encrypted sync to use sharing."));
    }
    private async Task<(byte[]? Key, bool Active)> LoadVaultKey()
    {
        string? value;
        try { value = await SecureStorage.Default.GetAsync(KeySlot); }
        catch (Exception) { return (null, true); } // Recovery may restore an unreadable device key, never initialize over it.
        if (value is null) return (null, false);
        if (!(value.StartsWith("A:") || value.StartsWith("P:"))) return (null, true);
        var key = new byte[32];
        if (!Convert.TryFromBase64String(value[2..], key, out var count) || count != key.Length) return (null, true);
        return (key, value.StartsWith("A:"));
    }

    private async Task StoreVaultKey(byte[] key, bool active)
    {
        if (!SameAccount) throw new OperationCanceledException();
        var encoded = (active ? "A:" : "P:") + Convert.ToBase64String(key);
        try
        {
            await SecureStorage.Default.SetAsync(KeySlot, encoded);
            if (await SecureStorage.Default.GetAsync(KeySlot) != encoded) throw new IOException();
        }
        catch (Exception ex) { throw new VaultKeyStorageException(ex); }
    }

    private sealed class VaultKeyStorageException(Exception cause) : Exception("Device key storage unavailable.", cause);

    private bool RequireVault(VaultAccess access)
    {
        Access = access;
        Status = L.T(access == VaultAccess.Setup ? "Set up encrypted sync in Account." : "Unlock encrypted sync in Account.");
        return false;
    }

    private string Endpoint(string path, string token) =>
        FirebaseRealtimeDatabaseSettings.Instance.DatabaseUrl.TrimEnd('/') + "/" + path + ".json?auth=" + Uri.EscapeDataString(token);

    private async Task<bool> RulesReady(string token)
    {
        using var response = await _http.GetAsync(Endpoint("vaultCapabilities/v2", token));
        return response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync()).Trim() == "true";
    }

    private string EncryptRoot(JsonObject root, byte[] key, bool verify)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(root);
        var box = VaultEncryption.Seal(bytes, key, _uid, "account");
        if (verify && !CryptographicOperations.FixedTimeEquals(bytes, VaultEncryption.Open(box, key, _uid, "account")))
            throw new CryptographicException();
        return new JsonObject { ["v2"] = box }.ToJsonString();
    }

    internal Task<bool> EnrollAsync(string code) => RefreshCore(null, VaultEncryption.ReadCode(code, 32), enrolling: true);

    internal async Task<bool> UnlockAsync(string code)
    {
        byte[] key;
        try { key = VaultEncryption.ReadCode(code, 32); }
        catch (FormatException) { return await RedeemLinkAsync(code); }
        return await RefreshCore(null, key);
    }

    private string LinkEndpoint(byte[] secret, string token) =>
        Endpoint($"vaultDeviceLinks/{Uri.EscapeDataString(_uid)}/{VaultEncryption.LinkId(secret, _uid)}", token);

    internal async Task<string?> CreateLinkAsync()
    {
        try
        {
            if (!SameAccount || Access != VaultAccess.Ready) return null;
            var (key, active) = await LoadVaultKey();
            var token = await _auth.GetIdTokenAsync();
            if (!active || key is null || token is null || !SameAccount) return null;
            var code = VaultEncryption.NewCode(16);
            var secret = VaultEncryption.ReadCode(code, 16);
            var record = new JsonObject {
                ["expires"] = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds(),
                ["box"] = VaultEncryption.Seal(key, VaultEncryption.LinkKey(secret, _uid), _uid, "device-link")
            };
            using var content = new StringContent(record.ToJsonString(), Encoding.UTF8, "application/json");
            using var saved = await _http.PutAsync(LinkEndpoint(secret, token), content);
            return saved.IsSuccessStatusCode && SameAccount ? code : null;
        }
        catch { return null; }
    }

    private async Task<bool> RedeemLinkAsync(string code)
    {
        try
        {
            var secret = VaultEncryption.ReadCode(code, 16);
            var token = await _auth.GetIdTokenAsync();
            if (!SameAccount || token is null) return false;
            var url = LinkEndpoint(secret, token);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("X-Firebase-ETag", "true");
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode || !response.Headers.NonValidated.TryGetValues("ETag", out var versions)) return false;
            var version = versions.Single();
            if (string.IsNullOrWhiteSpace(version) || version == "*") return false;
            var record = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            if ((long?)record?["expires"] is not long expires || expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return false;
            var key = VaultEncryption.Open(record["box"]!, VaultEncryption.LinkKey(secret, _uid), _uid, "device-link");
            if (key.Length != 32 || !SameAccount) return false;
            using var consume = new HttpRequestMessage(HttpMethod.Delete, url);
            consume.Headers.TryAddWithoutValidation("if-match", version);
            using var deleted = await _http.SendAsync(consume);
            return deleted.IsSuccessStatusCode && SameAccount && await RefreshCore(null, key);
        }
        catch { return false; }
    }
}
