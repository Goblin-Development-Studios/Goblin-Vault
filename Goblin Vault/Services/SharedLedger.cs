using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal record SharedEntry(DateOnly Date, string Name, decimal Change);
internal record SharedStatement(string Name, string Currency, decimal Opening, SortedDictionary<string, SharedEntry> Entries)
{
    public decimal Balance => Opening + Entries.Values.Sum(x => x.Change);

    internal bool SameContents(SharedStatement other) =>
        Name == other.Name && Currency == other.Currency && Opening == other.Opening &&
        Entries.Count == other.Entries.Count && Entries.All(pair =>
            other.Entries.TryGetValue(pair.Key,out var row) && pair.Value == row);

    // Only the selected account leg goes into the statement. No notes, linked
    // records, receipt contents, private IDs or other account names cross the boundary.
    public static SharedStatement Project(Guid? id, string name, string currency, decimal total, IEnumerable<MoneyMovement> history)
    {
        var entries = new SortedDictionary<string, SharedEntry>(StringComparer.Ordinal);
        foreach (var e in history)
        {
            var change = e.ChangeFor(id ?? Guid.Empty);
            if (change == 0) continue;
            var label = e.Kind switch {
                MovementKind.Transfer => "Transfer", MovementKind.Received => "Money received",
                MovementKind.Reserve => "Set aside", MovementKind.Goal => "Savings goal",
                _ when e.Purchase is { } purchase && string.IsNullOrWhiteSpace(purchase.Merchant) => "Expense",
                _ => e.Name
            };
            var source = e.SourceKey ?? e.Purchase?.Id.ToString() ?? e.Receipt?.Id.ToString() ?? e.Invoice?.Id
                ?? FormattableString.Invariant($"{label}/{e.Date:yyyyMMdd}/{change}");
            var prefix = "s" + SharingCrypto.Fingerprint(Encoding.UTF8.GetBytes(e.Kind + "/" + source));
            var key = prefix;
            for (int i = 1; entries.ContainsKey(key); i++) key = prefix + "-" + i;
            entries[key] = new(e.Date, label, change);
        }
        return new(name, currency, total - entries.Values.Sum(x => x.Change), entries);
    }

    // An edit replaces an entry. A tombstone hides the individual entry through
    // later projections. If the underlying source disappears, never resurrect it.
    internal SharedStatement Apply(Dictionary<string,SharedEntry?> edits)
    {
        var rows = new SortedDictionary<string,SharedEntry>(Entries, StringComparer.Ordinal);
        foreach (var (key,entry) in edits)
        {
            if (entry is null) { rows.Remove(key); continue; }
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 200 || entry.Change is 0 or > 1000000000000m or < -1000000000000m)
                throw new InvalidDataException();
            if (Entries.ContainsKey(key) || key.StartsWith('a') && Guid.TryParseExact(key[1..],"N",out _)) rows[key] = entry;
        }
        return this with { Entries = rows };
    }

    internal IReadOnlyList<StatementLine> Activity(StatementLine opening, DateOnly through)
    {
        // Investments are already part of this statement's total. A cash-only
        // comparison starts with the original cash balance instead.
        var rows = new List<StatementLine> { opening };
        decimal running = opening.Balance;
        foreach (var entry in Entries.Values.Where(e => e.Date <= through).OrderBy(e => e.Date))
        {
            running += entry.Change;
            rows.Add(new(new(entry.Date,entry.Name,entry.Change),running));
        }
        return rows;
    }
}

internal static class SharingCrypto
{
    internal static string Fingerprint(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes)[..16]);
    internal static string Format(string code) => "GV-" + string.Join("-", code.ToUpperInvariant().Chunk(4).Select(x => new string(x)));
    internal static string Parse(string input)
    {
        var code = input.Trim();
        if (code.StartsWith("GV-", StringComparison.OrdinalIgnoreCase)) code = code[3..];
        return Convert.ToHexStringLower(VaultEncryption.ReadCode(code,16));
    }
    internal static string Room(byte[] key, Guid? account, string? generation) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key,Encoding.UTF8.GetBytes($"room/{generation}/{account:N}"))[..16]);

    internal static string Wrap(byte[] key, byte[] spki, string recipient)
    {
        if (Fingerprint(spki) != recipient) throw new CryptographicException();
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(spki,out _);
        if (rsa.KeySize != 3072) throw new CryptographicException();
        return Convert.ToBase64String(rsa.Encrypt(key,RSAEncryptionPadding.OaepSHA256));
    }
    internal static string Seal<T>(T data, byte[] key, string room, string purpose)
    {
        var box = VaultEncryption.Seal(JsonSerializer.SerializeToUtf8Bytes(data),key,room,"shared-" + purpose).ToJsonString();
        if (box.Length > 850000) throw new InvalidOperationException(L.T("This statement is too large to share."));
        return box;
    }
    internal static T Open<T>(string box, byte[] key, string room, string purpose) =>
        JsonSerializer.Deserialize<T>(VaultEncryption.Open(JsonNode.Parse(box)!,key,room,"shared-" + purpose)) ?? throw new InvalidDataException();
}
