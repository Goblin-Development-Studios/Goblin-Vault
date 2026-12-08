using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record RemoteProfile(FinanceProfile? Profile, string ETag);
public interface IProfileRemote
{
    Task<RemoteProfile> ReadAsync();
    Task<string> WriteAsync(FinanceProfile profile, string expectedETag);
}

public sealed class ProfileSyncEngine(FinanceProfileStore store, string statePath)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public bool ApplyingCloud { get; private set; }
    public string Status { get; private set; } = L.T("Saved on this device.");
    private sealed record SyncState(string Identity, string Hash, string ETag);
    private static string Hash(FinanceProfile profile) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(profile))));

    // Explicit upload/download is reserved for first linking, conflict resolution and account changes.
    public async Task<bool> SyncAsync(string identity, IProfileRemote remote, string? explicitDirection = null)
    {
        await _gate.WaitAsync();
        try
        {
            if (store.Error.Length > 0) throw new IOException(store.Error);
            var state = File.Exists(statePath) ? JsonSerializer.Deserialize<SyncState>(File.ReadAllText(statePath)) : null;
            if (state is not null && state.Identity != identity && explicitDirection is null)
                throw new InvalidOperationException(L.T("This profile was linked to another account. Choose Upload profile or Download profile in Account & device sync before linking it."));
            var local = store.Profile;
            var localHash = Hash(local);
            var cloud = await remote.ReadAsync();
            if (!ReferenceEquals(local, store.Profile)) { Status = L.T("Newer local changes are waiting to sync."); return false; }
            if (cloud.Profile is not null && Hash(cloud.Profile) == localHash)
            { Remember(identity, localHash, cloud.ETag); Status = L.T("Profile, income history, fixed costs and categories are synced."); return true; }
            if (explicitDirection == "download")
            {
                if (cloud.Profile is null) { Status = L.T("No cloud profile yet. Local settings were kept."); return true; }
                Apply(cloud.Profile); Remember(identity, Hash(cloud.Profile), cloud.ETag);
            }
            else if (explicitDirection == "upload" || (cloud.Profile is null && state is null)
                || (state?.Identity == identity && state.Hash != localHash && state.ETag == cloud.ETag))
            {
                var tag = await remote.WriteAsync(local, cloud.ETag);
                Remember(identity, localHash, tag);
            }
            else if (state?.Identity == identity && state.Hash == localHash && cloud.Profile is not null)
            {
                Apply(cloud.Profile); Remember(identity, Hash(cloud.Profile), cloud.ETag);
            }
            else throw new InvalidOperationException(L.T("Local and cloud profiles differ. Both copies were kept. Choose the newest copy with Upload profile or Download profile in Account & device sync."));
            Status = L.T("Profile, income history, fixed costs and categories are synced.");
            return true;
        }
        catch (Exception ex) { Status = L.F($"Saved locally; sync needs attention. {ex.Message}"); return false; }
        finally { _gate.Release(); }
    }
    private void Apply(FinanceProfile profile)
    {
        ApplyingCloud = true;
        try { store.ReplaceFromCloud(profile); }
        finally { ApplyingCloud = false; }
    }
    private void Remember(string identity, string hash, string tag)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath + ".tmp", JsonSerializer.Serialize(new SyncState(identity, hash, tag)));
        File.Move(statePath + ".tmp", statePath, true);
    }
}
