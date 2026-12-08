using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed partial class AccountSync
{
    private string TreePath => $"users/{Uri.EscapeDataString(_uid)}/goblin-vault/v4";
    private string TreeCachePath => Path.Combine(_folder, "tree-sync-cache.json");
    private RemoteRecords? _treeCache;
    private int _checkReset = 1;
    internal bool ReopenAfterReset { get; private set; }
    internal void CheckResetOnOpen() => Interlocked.Exchange(ref _checkReset, 1);

    // Older apps keep syncing until a trusted device commits the new generation.
    // Every device must discard its old files before it can write to that generation.
    private async Task<bool> HandleTreeReset(JsonObject state, byte[] key, string token, bool activateKey)
    {
        var applied = (string?)state["generation"];
        if (applied is not null) AccountData.ValidGeneration(applied);
        if (Interlocked.Exchange(ref _checkReset, 0) == 0 && applied == AccountData.Generation) return false;
        try
        {
            var requested = (string?)await TreeGet("/_sync/resetRequest", token);
            if (requested is null)
            {
                if (applied is not null || AccountData.Generation is not null) throw new InvalidDataException();
                return false;
            }
            AccountData.ValidGeneration(requested);
            if (!SameAccount) throw new OperationCanceledException();
            if (applied == requested && AccountData.Generation == applied) return false;
            var codec = new TreeVault(key, _uid);
            codec.VerifyStateKey(state);
            if (applied != requested)
            {
                var profile = new FinanceProfile { Categories = StarterExpenseCategories.Create(), Region = _profile.Profile.Region };
                var clean = new JsonObject { ["v1"] = Normalize(new(), JsonSerializer.SerializeToNode(profile)!) };
                var replacement = codec.Create(clean, checked((long)state["head"]! + 1));
                replacement["_sync"]!["resetRequest"] = requested;
                replacement["_sync"]!["state"]!["generation"] = requested;
                using var response = await _http.PutAsync(Endpoint(TreePath, token) + "&print=silent", JsonBody(replacement));
                if (!response.IsSuccessStatusCode)
                {
                    // A second device may have completed the same request first.
                    var latest = await TreeGet("/_sync/state", token);
                    if ((string?)latest?["generation"] != requested) response.EnsureSuccessStatusCode();
                    codec.VerifyStateKey(latest!.AsObject());
                }
            }
            if (!SameAccount) throw new OperationCanceledException();
            if (activateKey) await StoreVaultKey(key, active: true);
            if (!SameAccount) throw new OperationCanceledException();
            AccountData.AdoptGeneration(_uid, requested);
            ReopenAfterReset = true;
            Access = VaultAccess.Ready;
            return true;
        }
        catch { CheckResetOnOpen(); throw; }
    }

    private async Task<JsonNode?> TreeGet(string path, string token, string query = "")
    {
        using var response = await _http.GetAsync(Endpoint(TreePath + path, token) + query);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync());
    }

    private RemoteRecords? LoadTreeCache(byte[] key)
    {
        if (!File.Exists(TreeCachePath)) return null;
        try
        {
            var cache = JsonNode.Parse(VaultEncryption.Open(ReadJson(TreeCachePath)!, key, _uid, "tree-cache"))!.AsObject();
            return new((long)cache["revision"]!, cache["root"]!.AsObject());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    private void SaveTreeCache(RemoteRecords state, byte[] key)
    {
        var cache = new JsonObject { ["revision"] = state.Revision, ["root"] = state.Root.DeepClone() };
        WriteFile(TreeCachePath, VaultEncryption.Seal(Encoding.UTF8.GetBytes(cache.ToJsonString()), key, _uid, "tree-cache"));
        _treeCache = state;
    }

    private async Task<RemoteRecords?> ReadTree(byte[] key, string token, JsonObject state, bool verifyKey)
    {
        var revision = (long)state["head"]!;
        if (revision is < 1 or > 9007199254740991L) throw new InvalidDataException();
        var cache = verifyKey ? null : (_treeCache ??= await Task.Run(() => LoadTreeCache(key)));
        if (cache?.Revision > revision) throw new InvalidDataException("Cloud revision moved backwards.");
        if (cache?.Revision == revision) return cache;
        var codec = new TreeVault(key, _uid);
        JsonObject? root = null;
        if (cache is not null)
        {
            var query = FormattableString.Invariant($"&orderBy=%22rev%22&startAt={cache.Revision + 1}&endAt={revision}");
            var index = (await TreeGet("/_sync/index", token, query))?.AsObject() ?? new();
            var paths = index.Select(p => codec.ChangedPath(p.Key, p.Value!, cache.Revision, revision)).ToHashSet(StringComparer.Ordinal);
            bool HasChangedParent(string path)
            {
                for (var pos = path.IndexOf('/'); pos >= 0; pos = path.IndexOf('/', pos + 1))
                    if (paths.Contains(path[..pos])) return true;
                return false;
            }
            // Read a replaced parent once, even if some of its descendants also changed.
            var view = await Task.Run(() => codec.Project(cache.Root));
            foreach (var batch in paths.Where(p => !HasChangedParent(p)).Chunk(8))
            {
                var values = await Task.WhenAll(batch.Select(p => TreeGet("/" + p, token)));
                await Task.Run(() =>
                {
                    for (var i = 0; i < batch.Length; i++)
                    {
                        var parts = batch[i].Split('/');
                        var parent = view;
                        foreach (var part in parts[..^1]) parent = parent[part]!.AsObject();
                        if (values[i] is { } wire) parent[parts[^1]] = codec.Decrypt(wire, "/" + batch[i]);
                        else parent.Remove(parts[^1]);
                    }
                });
            }
            if (!JsonNode.DeepEquals(await TreeGet("/_sync/state", token), state)) return null;
            root = await Task.Run(() => { codec.Verify(view, state); return codec.Restore(view); });
        }
        if (root is null)
        {
            var wire = (await TreeGet("", token))!.AsObject();
            if (!JsonNode.DeepEquals(wire["_sync"]?["state"], state)) return null;
            root = await Task.Run(() => codec.ReadFull(wire));
        }
        var next = new RemoteRecords(revision, root);
        Validate(Normalize(root["v1"]!.AsObject(), root["v1"]!["financeProfile"]!));
        if (!SameAccount) throw new OperationCanceledException();
        await Task.Run(() => SaveTreeCache(next, key));
        return next;
    }

    private async Task<bool> WriteTree(string token, byte[] key, RemoteRecords previous, JsonObject next)
    {
        var revision = checked(previous.Revision + 1);
        var body = await Task.Run(() => {
            var patch = new TreeVault(key, _uid).Patch(previous.Root, next, revision);
            if (AccountData.Generation is { } generation) patch["_sync/state"]!["generation"] = generation;
            return patch.ToJsonString();
        });
        if (!SameAccount) throw new OperationCanceledException();
        using var request = new HttpRequestMessage(HttpMethod.Patch, Endpoint(TreePath, token) + "&print=silent")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode && (long?)(await TreeGet("/_sync/state", token))?["head"] != previous.Revision) return false;
        response.EnsureSuccessStatusCode();
        if (!SameAccount) throw new OperationCanceledException();
        await Task.Run(() => SaveTreeCache(new(revision, next), key));
        return true;
    }

    private string ConvertTree(JsonObject root, byte[] key)
    {
        var codec = new TreeVault(key, _uid);
        var wire = codec.Create(root);
        if (!JsonNode.DeepEquals(codec.ReadFull(wire), root)) throw new InvalidDataException("Tree migration verification failed.");
        return new JsonObject { ["v4"] = wire }.ToJsonString();
    }
}
