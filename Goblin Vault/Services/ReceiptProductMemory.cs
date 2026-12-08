using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

// A correction applies to one account, shop and OCR spelling.
internal sealed class ReceiptProductMemory(string folder, string accountId = "")
{
    internal const string FileName = "receipt-product-names.json";
    internal static ReceiptProductMemory Current => AccountData.Get(() => new ReceiptProductMemory(AccountData.DirectoryPath, AccountData.UserId));
    private readonly string file = Path.Combine(folder, FileName);
    private Dictionary<string, string>? names;
    private const int Limit = 4096;
    internal event EventHandler? Changed;

    private string Key(string shop, string name) => LookupId(accountId, ProductSpending.Key(shop) + "\n" + ProductSpending.Key(name));

    // Old files used the normalized shop and spelling separated by a newline.
    // The account-scoped digest is a Firebase-safe lookup ID, not an encryption key.
    private static string LookupId(string uid, string pair) =>
        "p" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid + "\0" + pair)));

    internal static JsonObject FromLocalFile(JsonNode? node, string uid)
    {
        var map = new JsonObject();
        if (node is null) return map;
        foreach (var (key, value) in node.AsObject())
        {
            var id = key.Contains('\n') ? LookupId(uid, key) : key;
            if (ValidEntry(id, value)) map[id] = value!.DeepClone();
        }
        return map;
    }

    private static bool ValidEntry(string id, JsonNode? value) => id.Length == 65 && id[0] == 'p'
        && id.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEF") < 0 && value is JsonValue json
        && json.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) && text.Length <= 120;

    internal static JsonObject Merge(JsonObject baseline, JsonObject local, JsonObject remote)
    {
        // Independent edits combine. If two reviewers correct the same spelling
        // offline, the next successfully committed edit wins for that spelling only.
        var map = (JsonObject)remote.DeepClone();
        foreach (var key in local.Select(p => p.Key).Union(baseline.Select(p => p.Key)))
        {
            if (JsonNode.DeepEquals(local[key], baseline[key])) continue;
            if (local[key] is { } value) map[key] = value.DeepClone();
            else map.Remove(key);
        }
        if (map.Any(p => !ValidEntry(p.Key, p.Value))) throw new InvalidDataException("Invalid receipt name correction.");
        // Two full offline dictionaries may merge above the local capacity.
        if (map.Count > Limit)
            foreach (var key in map.Select(p => p.Key).Order(StringComparer.Ordinal).Skip(Limit).ToArray()) map.Remove(key);
        return map;
    }

    internal void Reload() => names = null;

    private Dictionary<string, string> Names()
    {
        if (names is not null) return names;
        var loaded = new Dictionary<string, string>();
        try
        {
            if (new FileInfo(file) is { Exists: true, Length: <= 8388608 })
            {
                var map = FromLocalFile(JsonNode.Parse(File.ReadAllBytes(file)), accountId);
                foreach (var (key, value) in map.Take(Limit)) loaded[key] = value!.GetValue<string>();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException)
        { Debug.WriteLine(ex.Message); }
        return names = loaded;
    }

    internal string Suggest(string shop, string name) => Names().GetValueOrDefault(Key(shop, name), name);

    internal bool HasSuggestion(string shop, string name) => Names().ContainsKey(Key(shop, name));

    internal void Confirm(string shop, IEnumerable<(string Recognized, string Reviewed)> products, bool rememberOriginal = false)
    {
        if (string.IsNullOrWhiteSpace(shop) || shop.Length > 200) return;
        var map = new Dictionary<string, string>(Names());
        var changed = false;
        foreach (var group in products.Where(p => p.Recognized.Length is > 0 and <= 160)
                     .GroupBy(p => Key(shop, p.Recognized)))
        {
            var confirmed = group.Select(p => ProductSpending.CleanName(p.Reviewed)).Distinct().ToArray();
            if (confirmed.Length != 1 || confirmed[0].Length is 0 or > 120) continue;
            var raw = group.First().Recognized;
            var name = confirmed[0];
            if (map.TryGetValue(group.Key, out var previous) ? previous == name : raw == name && !rememberOriginal) continue;
            if (raw == name && !rememberOriginal) map.Remove(group.Key);
            else
            {
                if (map.Count >= Limit && !map.ContainsKey(group.Key)) map.Remove(map.Keys.First());
                map[group.Key] = name;
            }
            changed = true;
        }
        if (!changed) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var doc = new JsonObject();
            foreach (var entry in map) doc.Add(entry.Key, entry.Value);
            File.WriteAllText(file + ".tmp", doc.ToJsonString());
            File.Move(file + ".tmp", file, overwrite: true);
            names = map;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); return; }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
