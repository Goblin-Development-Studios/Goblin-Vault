using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

public sealed partial class AccountSync
{
    private string RecordPath => $"users/{Uri.EscapeDataString(_uid)}/goblin-vault/v3";
    private string RecordCachePath => Path.Combine(_folder, "record-sync-cache.json");
    private sealed record RemoteRecords(long Revision, JsonObject Root);
    private RemoteRecords? _remoteRecords;
    private async Task<bool> CanMigrateRecords(string token) =>
        await MigrationFlagEnabled("recordSyncEnabled", token) ||
        await MigrationFlagEnabled("recordSync/" + Uri.EscapeDataString(_uid), token);

    private async Task<bool> MigrationFlagEnabled(string name, string token)
    {
        using var response = await _http.GetAsync(Endpoint("vaultCapabilities/" + name, token));
        // Older rules do not expose this capability. Only a confirmed true enables conversion.
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return false;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync()).Trim() == "true";
    }

    private async Task<long?> RecordHead(string token)
    {
        using var response = await _http.GetAsync(Endpoint(RecordPath + "/head", token));
        response.EnsureSuccessStatusCode();
        var head = (long?)JsonNode.Parse(await response.Content.ReadAsStringAsync());
        if (head is <= 0 or > 9007199254740991L) throw new InvalidDataException();
        return head;
    }

    private RemoteRecords? LoadRecordCache(byte[] key)
    {
        if (!File.Exists(RecordCachePath)) return null;
        try
        {
            var plain = VaultEncryption.Open(ReadJson(RecordCachePath)!, key, _uid, "record-cache");
            var cache = JsonNode.Parse(plain)!.AsObject();
            return new((long)cache["revision"]!, cache["root"]!.AsObject());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; } // Rebuild the cache from the server.
    }

    private void SaveRecordCache(RemoteRecords state, byte[] key)
    {
        var content = new JsonObject { ["revision"] = state.Revision, ["root"] = state.Root.DeepClone() };
        var encrypted = VaultEncryption.Seal(Encoding.UTF8.GetBytes(content.ToJsonString()), key, _uid, "record-cache");
        WriteFile(RecordCachePath, encrypted);
        _remoteRecords = state;
    }

    private async Task<JsonObject> ReadRecordGroup(string token, string group, long since, long head)
    {
        var url = Endpoint(RecordPath + "/" + group, token) + "&orderBy=%22_rev%22&startAt=" +
            (since + 1).ToString(CultureInfo.InvariantCulture) + "&endAt=" + head.ToString(CultureInfo.InvariantCulture);
        using var response = await _http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())?.AsObject() ?? new();
    }

    // Returns null if another device committed while the two indexed queries were in flight.
    private async Task<RemoteRecords?> ReadRecords(byte[] key, string token, long head, bool verifyKey)
    {
        var cache = verifyKey ? null : (_remoteRecords ??= await Task.Run(() => LoadRecordCache(key)));
        if (cache?.Revision > head) throw new InvalidDataException("Cloud revision moved backwards.");
        if (cache?.Revision == head) return cache;

        var codec = new RecordVault(key, _uid);
        var start = cache?.Revision ?? 0;
        var groups = await Task.WhenAll(ReadRecordGroup(token, RecordVault.Documents, start, head),
            ReadRecordGroup(token, RecordVault.Transactions, start, head));
        if (await RecordHead(token) != head) return null;
        var state = await Task.Run(() =>
        {
            var root = cache?.Root.DeepClone().AsObject() ?? RecordVault.Empty();
            if (start == 0 && (!groups[0].ContainsKey("extensions") || !groups[0].ContainsKey("financeProfile")))
                throw new InvalidDataException("Incomplete encrypted vault.");
            codec.Read(root, RecordVault.Documents, groups[0], start, head);
            codec.Read(root, RecordVault.Transactions, groups[1], start, head);
            Validate(Normalize(root["v1"]!.AsObject(), root["v1"]!["financeProfile"]!));
            return new RemoteRecords(head, root);
        });
        if (!SameAccount) throw new OperationCanceledException();
        await Task.Run(() => SaveRecordCache(state, key));
        return state;
    }

    private async Task<bool> WriteRecords(string token, byte[] key, RemoteRecords previous, JsonObject next)
    {
        var revision = checked(previous.Revision + 1);
        var body = await Task.Run(() => new RecordVault(key, _uid).Write(previous.Root, next, revision).ToJsonString());
        if (!SameAccount) throw new OperationCanceledException();
        using var request = new HttpRequestMessage(HttpMethod.Patch, Endpoint(RecordPath, token) + "&print=silent")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var response = await _http.SendAsync(request);
        // An atomic multi-location PATCH is accepted only for head + 1 by the server rules.
        if (!response.IsSuccessStatusCode && await RecordHead(token) != previous.Revision) return false;
        response.EnsureSuccessStatusCode();
        if (!SameAccount) throw new OperationCanceledException();
        await Task.Run(() => SaveRecordCache(new(revision, next), key));
        return true;
    }

    private string ConvertRecords(JsonObject root, byte[] key)
    {
        var data = root["v1"]!.AsObject();
        // Older JSON snapshots can omit an empty expense map or contain the original array.
        if (data[RecordVault.Transactions] is not JsonObject)
            data[RecordVault.Transactions] = Normalize(data, data["financeProfile"]!)[RecordVault.Transactions]!.DeepClone();
        var codec = new RecordVault(key, _uid);
        var body = codec.Write(null, root, 1);
        var check = RecordVault.Empty();
        codec.Read(check, RecordVault.Documents, body[RecordVault.Documents]!.AsObject(), 0, 1);
        codec.Read(check, RecordVault.Transactions, body[RecordVault.Transactions]?.AsObject(), 0, 1);
        if (!JsonNode.DeepEquals(root, check)) throw new InvalidDataException("Migration verification failed.");
        return new JsonObject { ["v3"] = body }.ToJsonString();
    }
}
