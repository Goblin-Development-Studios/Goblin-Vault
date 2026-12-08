using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

public sealed partial class AccountSync
{
    private const int BackupIterations = 600_000;
    private string PrivateEndpoint(string branch, string token, string? id = null) =>
        Endpoint(branch + "/" + Uri.EscapeDataString(_uid) + (id is null ? "" : "/" + id), token);

    private static JsonObject WrapBackup(byte[] key, string password, string uid)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var wrapping = Rfc2898DeriveBytes.Pbkdf2(password, salt, BackupIterations, HashAlgorithmName.SHA256, 32);
        try { return new() { ["version"] = 1, ["salt"] = Convert.ToBase64String(salt), ["box"] = VaultEncryption.Seal(key, wrapping, uid, "password-backup-v1") }; }
        finally { CryptographicOperations.ZeroMemory(wrapping); }
    }
    private static byte[] OpenBackup(JsonNode record, string password, string uid)
    {
        var salt = Convert.FromBase64String((string?)record["salt"] ?? "");
        if ((int?)record["version"] != 1 || salt.Length != 16) throw new InvalidDataException();
        var wrapping = Rfc2898DeriveBytes.Pbkdf2(password, salt, BackupIterations, HashAlgorithmName.SHA256, 32);
        try
        {
            var key = VaultEncryption.Open(record["box"]!, wrapping, uid, "password-backup-v1");
            if (key.Length != 32) throw new InvalidDataException();
            return key;
        }
        finally { CryptographicOperations.ZeroMemory(wrapping); }
    }

    // A first migration starts only after a verified readback of the recoverable key.
    internal async Task<bool> BackupAsync(string password, bool create)
    {
        if (password.Length > 256 || (create && password.Trim().Length < 15))
        { Status = L.T("Use a separate backup password of at least 15 characters."); return false; }
        try
        {
            var token = await _auth.GetIdTokenAsync();
            if (!SameAccount || token is null) return false;
            var url = PrivateEndpoint("vaultKeyBackups", token);
            var access = Access;
            using var get = new HttpRequestMessage(HttpMethod.Get, url);
            get.Headers.Add("X-Firebase-ETag", "true");
            using var current = await _http.SendAsync(get);
            current.EnsureSuccessStatusCode();
            var record = JsonNode.Parse(await current.Content.ReadAsStringAsync());
            byte[] key;
            if (create && (record is null || access == VaultAccess.Ready))
            {
                var stored = await LoadVaultKey();
                if (!SameAccount || (access == VaultAccess.Ready && (!stored.Active || stored.Key is null)) ||
                    (access != VaultAccess.Ready && access != VaultAccess.Setup)) return false;
                key = stored.Key ?? RandomNumberGenerator.GetBytes(32);
                var backup = await Task.Run(() => WrapBackup(key, password, _uid));
                if (!SameAccount || !current.Headers.NonValidated.TryGetValues("ETag", out var values)) return false;
                var etag = values.Single();
                if (string.IsNullOrWhiteSpace(etag) || etag == "*") return false;
                using var put = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonBody(backup) };
                put.Headers.TryAddWithoutValidation("if-match", etag);
                using var saved = await _http.SendAsync(put);
                saved.EnsureSuccessStatusCode();
                var readback = JsonNode.Parse(await _http.GetStringAsync(url)) ?? throw new InvalidDataException();
                var recovered = await Task.Run(() => OpenBackup(readback, password, _uid));
                try { if (!CryptographicOperations.FixedTimeEquals(key, recovered)) return false; }
                finally { CryptographicOperations.ZeroMemory(recovered); }
            }
            else
            {
                if (record is null) { Status = L.T("This account has no password-protected vault backup."); return false; }
                key = await Task.Run(() => OpenBackup(record, password, _uid));
            }
            try { return SameAccount && await RefreshCore(null, key, enrolling: access == VaultAccess.Setup); }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        catch (CryptographicException) { Status = L.T("That password could not unlock the vault backup."); return false; }
        catch { Status = L.T("Could not verify the online backup. Check your connection and try again."); return false; }
    }

    internal sealed record DeviceRequest(string Id, string Name, string PublicKey, long Expires)
    {
        internal string Fingerprint => string.Join(" ", Id[..16].Chunk(4).Select(c => new string(c)));
    }
    internal sealed class DeviceTransfer(RSA rsa, DeviceRequest request) : IDisposable
    {
        internal RSA PrivateKey { get; } = rsa;
        internal DeviceRequest Request { get; } = request;
        public void Dispose() => PrivateKey.Dispose();
    }
    private static StringContent JsonBody(JsonNode value) => new(value.ToJsonString(), Encoding.UTF8, "application/json");
    private string RequestId(byte[] publicKey) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes("Goblin Vault/device-transfer/v1/" + _uid + "/" + Convert.ToBase64String(publicKey))));
    private static long NowMillis => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal async Task<DeviceTransfer?> RequestDeviceAsync(string name)
    {
        var token = await _auth.GetIdTokenAsync();
        if (!SameAccount || token is null || Access != VaultAccess.Locked) return null;
        var rsa = await Task.Run(() => RSA.Create(3072));
        try
        {
            if (!SameAccount) return null;
            var pub = rsa.ExportSubjectPublicKeyInfo();
            var display = string.IsNullOrWhiteSpace(name) ? L.T("New device") : name.Trim();
            var r = new DeviceRequest(RequestId(pub), display[..Math.Min(display.Length, 80)], Convert.ToBase64String(pub), NowMillis + 600000);
            using var content = JsonBody(new JsonObject { ["name"] = r.Name, ["publicKey"] = r.PublicKey, ["expires"] = r.Expires });
            using var saved = await _http.PutAsync(PrivateEndpoint("vaultDeviceRequests", token, r.Id), content);
            if (!saved.IsSuccessStatusCode || !SameAccount) return null;
            var transfer = new DeviceTransfer(rsa, r);
            rsa = null!;
            return transfer;
        }
        finally { rsa?.Dispose(); }
    }
    internal async Task<List<DeviceRequest>> PendingDevicesAsync()
    {
        var list = new List<DeviceRequest>();
        var token = await _auth.GetIdTokenAsync();
        if (!SameAccount || token is null || Access != VaultAccess.Ready) return list;
        var query = "&orderBy=%22expires%22&startAt=" + NowMillis + "&limitToFirst=20";
        var data = JsonNode.Parse(await _http.GetStringAsync(PrivateEndpoint("vaultDeviceRequests", token) + query));
        if (!SameAccount || data is not JsonObject entries) return list;
        foreach (var (id, node) in entries)
        {
            if (node is null || node["approved"] is not null || (long?)node["expires"] is not long expires || expires <= NowMillis ||
                (string?)node["publicKey"] is not string pub || pub.Length > 1024) continue;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(pub); } catch (FormatException) { continue; }
            if (RequestId(bytes) == id) list.Add(new(id, (string?)node["name"] ?? "", pub, expires));
        }
        return list;
    }
    internal async Task<bool> ApproveDeviceAsync(DeviceRequest request)
    {
        var (key, active) = await LoadVaultKey();
        var token = await _auth.GetIdTokenAsync();
        if (!SameAccount || token is null || !active || key is null || Access != VaultAccess.Ready || request.Expires <= NowMillis) return false;
        var publicKey = Convert.FromBase64String(request.PublicKey);
        if (RequestId(publicKey) != request.Id) return false;
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(publicKey, out var consumed);
        if (consumed != publicKey.Length || rsa.KeySize != 3072) return false;
        var wrapped = Convert.ToBase64String(rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256));
        using var content = JsonBody(new JsonObject { [$"vaultDeviceRequests/{_uid}/{request.Id}/approved"] = true,
            [$"vaultDeviceApprovals/{_uid}/{request.Id}"] = wrapped });
        using var response = await _http.PatchAsync(Endpoint("", token), content);
        return response.IsSuccessStatusCode && SameAccount;
    }
    internal async Task<bool> ReceiveDeviceAsync(DeviceTransfer transfer)
    {
        var token = await _auth.GetIdTokenAsync();
        if (!SameAccount || token is null || transfer.Request.Expires <= NowMillis) return false;
        var approval = JsonNode.Parse(await _http.GetStringAsync(PrivateEndpoint("vaultDeviceApprovals", token, transfer.Request.Id)));
        if ((string?)approval is not string wrap) return false;
        var key = transfer.PrivateKey.Decrypt(Convert.FromBase64String(wrap), RSAEncryptionPadding.OaepSHA256);
        try { if (key.Length != 32 || !SameAccount || !await RefreshCore(null, key)) return false; }
        finally { CryptographicOperations.ZeroMemory(key); }
        await CancelDeviceAsync(transfer.Request.Id);
        return true;
    }
    internal async Task CancelDeviceAsync(string id)
    {
        try
        {
            var token = await _auth.GetIdTokenAsync();
            if (!SameAccount || token is null) return;
            using var content = JsonBody(new JsonObject { [$"vaultDeviceRequests/{_uid}/{id}"] = null, [$"vaultDeviceApprovals/{_uid}/{id}"] = null });
            using var deleted = await _http.PatchAsync(Endpoint("", token), content);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or ObjectDisposedException) { }
    }
}
