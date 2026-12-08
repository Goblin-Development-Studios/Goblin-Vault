using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

// The projection mirrors v1. Its branches are objects (including indexed lists), and its leaves
// contain JSON text so false, null, empty lists, empty maps and numbers round-trip distinctly.
internal sealed class TreeVault(byte[] key, string uid)
{
    private readonly VaultFieldCipher cipher = new(key, uid, "GoblinVault/tree/4");
    private readonly byte[] nameKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, info: Encoding.UTF8.GetBytes("GoblinVault/tree/4/names/" + uid));
    private static readonly HashSet<string> Sections = ["financeProfile", "transactions", "paymentBook", "savingsGoals", "savingsGoalMovements", "recurringExpenses", "receiptProductNames"];
    internal static string RevisionKey(long rev) => "r" + rev.ToString("D16", CultureInfo.InvariantCulture);
    private static string Index(int i) => i.ToString(CultureInfo.InvariantCulture);
    private string PrivateName(string path, string name) => "k_" + Convert.ToHexString(
        HMACSHA256.HashData(nameKey, JsonSerializer.SerializeToUtf8Bytes(new[] { path, name })));
    private static bool Public(string path, string name)
    {
        if (path.Length == 0) return Sections.Contains(name);
        if (path == "/receiptProductNames") return false;
        if (path is "/transactions" or "/savingsGoals" or "/savingsGoalMovements" or "/recurringExpenses")
            return Guid.TryParseExact(name, "N", out _) || Guid.TryParseExact(name, "D", out _);
        // The known sections contain named model properties here, not user-keyed dictionaries.
        return name.Length is > 0 and <= 128 && char.IsAsciiLetterUpper(name[0]) && name.All(char.IsAsciiLetterOrDigit);
    }

    internal JsonObject Project(JsonObject root)
    {
        var view = ProjectObject(root["v1"]!.AsObject(), "");
        var outer = new JsonObject(root.Where(p => p.Key != "v1").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        if (outer.Count > 0) view["_legacy"] = outer.ToJsonString();
        return view;
    }

    private JsonObject ProjectObject(JsonObject obj, string path)
    {
        var result = new JsonObject();
        foreach (var (name, value) in obj)
        {
            if (Public(path, name)) result[name] = ProjectValue(value, path + "/" + name);
            else result[PrivateName(path, name)] = new JsonArray(JsonValue.Create(name), value?.DeepClone()).ToJsonString();
        }
        return result;
    }

    private JsonNode ProjectValue(JsonNode? value, string path)
    {
        if (value is JsonObject { Count: > 0 } obj) return ProjectObject(obj, path);
        if (value is JsonArray { Count: > 0 } array)
        {
            var result = new JsonObject();
            for (var i = 0; i < array.Count; i++) result[Index(i)] = ProjectValue(array[i], path + "/" + Index(i));
            return result;
        }
        return JsonValue.Create(value?.ToJsonString() ?? "null")!;
    }

    internal JsonObject Restore(JsonObject view)
    {
        var outer = view["_legacy"] is { } legacy ? JsonNode.Parse((string)legacy!)!.AsObject() : new JsonObject();
        var data = new JsonObject();
        foreach (var pair in view.Where(p => p.Key != "_legacy")) RestoreProperty(data, "", pair);
        outer.Add("v1", data);
        return outer;
    }

    private void RestoreProperty(JsonObject parent, string path, KeyValuePair<string, JsonNode?> entry)
    {
        var (name, node) = entry;
        if (name.StartsWith("k_", StringComparison.Ordinal))
        {
            var pair = JsonNode.Parse((string)node!)!.AsArray();
            var original = (string)pair[0]!;
            if (pair.Count != 2 || name != PrivateName(path, original)) throw new InvalidDataException();
            parent.Add(original, pair[1]?.DeepClone());
        }
        else
        {
            if (!Public(path, name)) throw new InvalidDataException();
            parent.Add(name, RestoreValue(node!, path + "/" + name));
        }
    }

    private JsonNode? RestoreValue(JsonNode value, string path)
    {
        if (value is not JsonObject obj) return JsonNode.Parse((string)value!);
        if (obj.ContainsKey("0"))
        {
            var array = new JsonArray();
            for (var i = 0; i < obj.Count; i++) array.Add(RestoreValue(obj[Index(i)] ?? throw new InvalidDataException(), path + "/" + Index(i)));
            return array;
        }
        var result = new JsonObject();
        foreach (var pair in obj) RestoreProperty(result, path, pair);
        return result;
    }

    private JsonNode Seal(byte[] bytes, string path, string purpose)
    {
        var sealedValue = cipher.Seal(bytes, path, purpose);
        return sealedValue is JsonArray ? new JsonObject { ["_chunks"] = sealedValue } : sealedValue;
    }
    private byte[] Open(JsonNode wire, string path, string purpose)
    {
        if (wire is JsonObject obj)
        {
            if (obj.Count != 1 || obj["_chunks"] is not { } chunks) throw new InvalidDataException();
            wire = chunks is JsonObject parts ? new JsonArray(Enumerable.Range(0, parts.Count)
                .Select(i => parts[Index(i)]?.DeepClone() ?? throw new InvalidDataException()).ToArray()) : chunks;
        }
        return cipher.Open(wire, path, purpose);
    }

    private JsonNode Encrypt(JsonNode node, string path)
    {
        if (node is not JsonObject obj) return Seal(Encoding.UTF8.GetBytes((string)node!), path, "value");
        var result = new JsonObject();
        foreach (var (name, child) in obj) result[name] = Encrypt(child!, path + "/" + name);
        return result;
    }

    internal JsonNode Decrypt(JsonNode wire, string path)
    {
        if (wire is JsonValue || wire is JsonObject chunks && chunks.ContainsKey("_chunks"))
            return JsonValue.Create(Encoding.UTF8.GetString(Open(wire, path, "value")))!;
        var result = new JsonObject();
        if (wire is JsonArray list)
            for (var i = 0; i < list.Count; i++) result[Index(i)] = Decrypt(list[i]!, path + "/" + Index(i));
        else
            foreach (var (name, child) in wire.AsObject()) result[name] = Decrypt(child!, path + "/" + name);
        return result;
    }

    private static byte[] Digest(JsonObject projection)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream)) Canonical(projection, json);
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
    private static void Canonical(JsonNode node, Utf8JsonWriter json)
    {
        if (node is not JsonObject obj) { node.WriteTo(json); return; }
        json.WriteStartObject();
        foreach (var (name, child) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
        { json.WritePropertyName(name); Canonical(child!, json); }
        json.WriteEndObject();
    }
    private JsonObject State(JsonObject view, long rev) => new() {
        ["head"] = rev, ["seal"] = Seal(Digest(view), RevisionKey(rev), "state")
    };
    internal void Verify(JsonObject view, JsonObject state)
    {
        if (!CryptographicOperations.FixedTimeEquals(Digest(view), Open(state["seal"]!, RevisionKey((long)state["head"]!), "state")))
            throw new CryptographicException("Incomplete encrypted tree.");
    }

    internal void VerifyStateKey(JsonObject state)
    {
        if (Open(state["seal"]!, RevisionKey((long)state["head"]!), "state").Length != 32)
            throw new CryptographicException("Invalid encrypted tree seal.");
    }

    internal JsonObject Create(JsonObject root, long revision = 1)
    {
        var view = Project(root);
        var wire = Encrypt(view, "").AsObject();
        wire["_sync"] = new JsonObject { ["state"] = State(view, revision) };
        return wire;
    }
    internal JsonObject ReadFull(JsonObject wire)
    {
        var state = wire["_sync"]!["state"]!.AsObject();
        var view = new JsonObject();
        foreach (var (name, branch) in wire.Where(p => p.Key != "_sync")) view[name] = Decrypt(branch!, "/" + name);
        Verify(view, state);
        return Restore(view);
    }

    // Each changed path has one index entry, even after many edits. Deletions keep their
    // index entry so a device can catch up after any length of time offline.
    internal JsonObject Patch(JsonObject previous, JsonObject next, long revision)
    {
        var before = Project(previous);
        var after = Project(next);
        var patch = new JsonObject();
        void Diff(JsonNode? old, JsonNode? current, string path)
        {
            if (old is JsonObject a && current is JsonObject b)
            {
                foreach (var name in a.Select(p => p.Key).Union(b.Select(p => p.Key))) Diff(a[name], b[name], path + "/" + name);
            }
            else if (!JsonNode.DeepEquals(old, current)) patch[path[1..]] = current is null ? null : Encrypt(current, path);
        }
        Diff(before, after, "");
        foreach (var path in patch.Select(p => p.Key).ToArray())
        {
            var id = PrivateName("change-index", path);
            patch["_sync/index/" + id] = new JsonObject { ["rev"] = revision,
                ["path"] = Seal(Encoding.UTF8.GetBytes(path), id, RevisionKey(revision)) };
        }
        patch["_sync/state"] = State(after, revision);
        return patch;
    }
    internal string ChangedPath(string id, JsonNode entry, long since, long head)
    {
        var revision = (long)entry["rev"]!;
        if (revision <= since || revision > head) throw new InvalidDataException();
        var path = Encoding.UTF8.GetString(Open(entry["path"]!, id, RevisionKey(revision)));
        if (PrivateName("change-index", path) != id || path.Split('/').Any(s => s.Length == 0 ||
            !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) || path.StartsWith("_sync", StringComparison.Ordinal))
            throw new InvalidDataException();
        return path;
    }
}
