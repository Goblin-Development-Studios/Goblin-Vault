using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

// Every field has its own nonce. Associated data identifies its account, record and field.
// The encrypted row digest also authenticates the field set, deletion state and revision.
internal sealed class VaultFieldCipher(byte[] key, string uid, string domain)
{
    private byte[] Context(string path, string field) =>
        JsonSerializer.SerializeToUtf8Bytes(new[] { domain, uid, path, field });

    private const int ChunkSize = 64 * 1024;

    internal JsonNode Seal(byte[] plain, string path, string field)
    {
        var bytes = new byte[28 + plain.Length];
        RandomNumberGenerator.Fill(bytes.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(bytes.AsSpan(0, 12), plain, bytes.AsSpan(28), bytes.AsSpan(12, 16), Context(path, field));
        var encoded = Convert.ToBase64String(bytes);
        if (encoded.Length <= ChunkSize) return JsonValue.Create(encoded)!;
        var chunks = new JsonArray();
        for (var i = 0; i < encoded.Length; i += ChunkSize)
            chunks.Add(encoded.Substring(i, Math.Min(ChunkSize, encoded.Length - i)));
        return chunks;
    }

    internal byte[] Open(JsonNode? value, string path, string field)
    {
        var encoded = value is JsonArray chunks ? string.Concat(chunks.Select(c => c!.GetValue<string>())) :
            (string?)value ?? throw new InvalidDataException();
        var bytes = Convert.FromBase64String(encoded);
        if (bytes.Length < 28) throw new InvalidDataException();
        var result = new byte[bytes.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(28), bytes.AsSpan(12, 16), result, Context(path, field));
        return result;
    }

}

internal sealed class RecordVault(byte[] key, string uid)
{
    private readonly VaultFieldCipher cipher = new(key, uid, "GoblinVault/records/3");
    internal const string Transactions = "transactions", Documents = "documents";
    private static readonly string[] DocumentsInV1 = ["financeProfile", "paymentBook", "savingsGoals", "savingsGoalMovements", "receiptProductNames"];
    private static string Json(JsonNode? value) => value?.ToJsonString() ?? "null";

    private static byte[] Digest(JsonObject? fields)
    {
        // Firebase may reorder sibling fields. Each encrypted JSON value preserves its bytes.
        if (fields is null) return SHA256.HashData("deleted"u8);
        var sorted = fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new[] { f.Key, Json(f.Value) });
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sorted));
    }

    private static IEnumerable<KeyValuePair<string, JsonObject>> Rows(JsonObject root)
    {
        var data = root["v1"]!.AsObject();
        foreach (var (id, record) in data[Transactions]!.AsObject())
        {
            if (!Guid.TryParse(id, out _)) throw new InvalidDataException();
            yield return new($"{Transactions}/{id}", record!.AsObject());
        }
        foreach (var name in DocumentsInV1)
            if (data.TryGetPropertyValue(name, out var value))
                yield return new($"{Documents}/{name}", name is "financeProfile" or "paymentBook"
                    ? value!.AsObject() : new JsonObject { ["Value"] = value?.DeepClone() });

        var extensions = new JsonObject();
        foreach (var (name, value) in root.Where(p => p.Key != "v1")) extensions[name] = value?.DeepClone();
        var other = new JsonObject();
        foreach (var (name, value) in data.Where(p => p.Key != Transactions && !DocumentsInV1.Contains(p.Key))) other[name] = value?.DeepClone();
        extensions["v1"] = other;
        yield return new($"{Documents}/extensions", new JsonObject { ["Value"] = extensions });
    }

    internal JsonObject Write(JsonObject? before, JsonObject after, long revision)
    {
        var oldRows = before is null ? new() : Rows(before).ToDictionary();
        var rows = Rows(after).ToDictionary();
        var patch = new JsonObject { ["head"] = revision };
        foreach (var path in oldRows.Keys.Union(rows.Keys))
        {
            oldRows.TryGetValue(path, out var old);
            rows.TryGetValue(path, out var current);
            if (JsonNode.DeepEquals(old, current)) continue;
            var fields = new JsonObject { ["_rev"] = revision,
                ["_seal"] = cipher.Seal(Digest(current), path, "_seal/" + revision.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
            if (current is not null)
                foreach (var (name, value) in current)
                {
                    if (name.StartsWith('_') || name.IndexOfAny(['/', '#', '$', '.', '[', ']']) >= 0) throw new InvalidDataException();
                    if (old != null && old.TryGetPropertyValue(name, out var previous) && Json(previous) == Json(value)) continue;
                    fields[name] = cipher.Seal(Encoding.UTF8.GetBytes(Json(value)), path, name);
                }
            if (before is null)
            {
                var parts = path.Split('/');
                var group = patch[parts[0]] ??= new JsonObject();
                group[parts[1]] = fields;
            }
            else if (old is null || current is null)
                patch[path] = fields; // Replacing the row also clears any former fields on deletion.
            else
            {
                foreach (var (name, value) in fields) patch[path + "/" + name] = value?.DeepClone();
                foreach (var name in old.Select(p => p.Key).Except(current.Select(p => p.Key))) patch[path + "/" + name] = null;
            }
        }
        return patch;
    }

    internal static JsonObject Empty() => new() { ["v1"] = new JsonObject { [Transactions] = new JsonObject() } };

    internal void Read(JsonObject root, string group, JsonObject? rows, long since, long head)
    {
        if (rows is null) return;
        var data = root["v1"]!.AsObject();
        foreach (var (id, value) in rows)
        {
            var row = value!.AsObject();
            var revision = (long?)row["_rev"] ?? throw new InvalidDataException();
            if (revision <= since || revision > head) throw new InvalidDataException();
            var path = group + "/" + id;
            var fields = new JsonObject();
            foreach (var (name, encrypted) in row.Where(p => p.Key != "_rev" && p.Key != "_seal"))
                fields[name] = JsonNode.Parse(cipher.Open(encrypted, path, name));
            var digest = cipher.Open(row["_seal"], path, "_seal/" + revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool deleted = fields.Count == 0 && CryptographicOperations.FixedTimeEquals(digest, Digest(null));
            if (!deleted && !CryptographicOperations.FixedTimeEquals(digest, Digest(fields))) throw new CryptographicException();
            if (group == Transactions)
            {
                if (!Guid.TryParse(id, out var guid) || (!deleted && (!Guid.TryParse((string?)fields["Id"], out var stored) || stored != guid)))
                    throw new InvalidDataException();
                var tx = data[Transactions]!.AsObject();
                if (deleted) tx.Remove(id); else tx[id] = fields;
            }
            else if (id == "extensions")
            {
                var extensions = fields["Value"]!.AsObject();
                foreach (var (name, _) in root.ToArray()) if (name != "v1") root.Remove(name);
                foreach (var (name, _) in data.ToArray()) if (name != Transactions && !DocumentsInV1.Contains(name)) data.Remove(name);
                foreach (var (name, item) in extensions.Where(p => p.Key != "v1")) root[name] = item?.DeepClone();
                foreach (var (name, item) in extensions["v1"]!.AsObject())
                {
                    if (name == Transactions || DocumentsInV1.Contains(name)) throw new InvalidDataException();
                    data[name] = item?.DeepClone();
                }
            }
            else if (!DocumentsInV1.Contains(id)) throw new InvalidDataException();
            else if (deleted) data.Remove(id);
            else data[id] = id is "financeProfile" or "paymentBook" ? fields : fields["Value"]?.DeepClone();
        }
    }
}
