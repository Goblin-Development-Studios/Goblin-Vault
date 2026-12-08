using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

public sealed class AccountConflictException(string path, JsonNode? local = null, JsonNode? remote = null) : Exception(path)
{
    private JsonNode? Local { get; } = local?.DeepClone();
    private JsonNode? Remote { get; } = remote?.DeepClone();
    internal bool SameEdits(AccountConflictException other) => Message == other.Message &&
        JsonNode.DeepEquals(Local, other.Local) && JsonNode.DeepEquals(Remote, other.Remote);

    private static string Display(JsonNode? value) => value switch {
        null => L.T("Removed"), JsonValue v => v.ToString(),
        JsonObject obj when obj["Summary"] is JsonValue summary => summary.ToString(),
        JsonObject obj => string.Join(" · ", obj.Where(p => p.Value is JsonValue && p.Key is not ("Id" or "UpdatedAt" or "CreatedAt")).Take(5).Select(p => $"{p.Key} {p.Value}")),
        JsonArray list => L.F($"{list.Count} entries"), _ => L.T("Changed record")
    };
    internal string? RecordTitle { get; set; }
    public string Difference
    {
        get
        {
            var fieldName = Message.Split('/').Last();
            bool money = fieldName is "AmountChf" or "Amount" or "OpeningBalance" or "Limit";
            string Value(JsonNode? node) => money && decimal.TryParse(node?.ToJsonString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) ? L.Money(value) : Display(node);
            var label = money ? L.T("Amount") : L.T(fieldName);
            return $"{(RecordTitle == null ? "" : RecordTitle + " · ")}{label}\n{L.T("This device")}: {Value(Local)}\n{L.T("Other device")}: {Value(Remote)}";
        }
    }
}

public static class AccountMerge
{
    // Three-way merge: untouched values follow the other device; deletion stays deleted.
    // Never silently choose between two edits to the same value.
    public static JsonNode? Merge(JsonNode? baseline, JsonNode? local, JsonNode? remote, string path = "", string? resolution = null,
        Func<AccountConflictException, string?>? choose = null)
    {
        if (JsonNode.DeepEquals(local, remote) || JsonNode.DeepEquals(baseline, remote)) return local?.DeepClone();
        if (JsonNode.DeepEquals(baseline, local)) return remote?.DeepClone();
        if (local is JsonObject l && remote is JsonObject r && (baseline is null || baseline is JsonObject))
        {
            var b = baseline as JsonObject;
            var result = new JsonObject();
            foreach (var key in l.Select(x => x.Key).Union(r.Select(x => x.Key)).Union(b?.Select(x => x.Key) ?? []))
            {
                var value = Merge(b?[key], l[key], r[key], path + "/" + key, resolution, choose);
                if (value is not null) result[key] = value;
            }
            return result;
        }
        // Lists of identified items (categories, income, bills) merge independently.
        if (local is JsonArray la && remote is JsonArray ra && baseline is JsonArray ba
            && Identified(la) && Identified(ra) && Identified(ba))
        {
            var merged = (JsonObject)Merge(Index(ba), Index(la), Index(ra), path, resolution, choose)!;
            return new JsonArray(merged.Select(p => p.Value?.DeepClone()).ToArray());
        }
        var issue = new AccountConflictException(path, local, remote);
        return (choose?.Invoke(issue) ?? resolution) switch {
            "local" => local?.DeepClone(),
            "remote" => remote?.DeepClone(),
            _ => throw issue
        };
    }
    private static bool Identified(JsonArray items) => items.All(n => n is JsonObject o && o["Id"] is not null)
        && items.Select(n => n!["Id"]!.ToString()).Distinct().Count() == items.Count;
    private static JsonObject Index(JsonArray items) => new(items.Select(n => new KeyValuePair<string, JsonNode?>(n!["Id"]!.ToString(), n.DeepClone())));
}
