using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

public sealed class AccountConflictException(string path) : Exception(path);

public static class AccountMerge
{
    // Three-way merge: untouched values follow the other device; deletion stays deleted.
    // Never silently choose between two edits to the same value.
    public static JsonNode? Merge(JsonNode? baseline, JsonNode? local, JsonNode? remote, string path = "", string? resolution = null)
    {
        if (JsonNode.DeepEquals(local, remote) || JsonNode.DeepEquals(baseline, remote)) return local?.DeepClone();
        if (JsonNode.DeepEquals(baseline, local)) return remote?.DeepClone();
        if (local is JsonObject l && remote is JsonObject r && (baseline is null || baseline is JsonObject))
        {
            var b = baseline as JsonObject;
            var result = new JsonObject();
            foreach (var key in l.Select(x => x.Key).Union(r.Select(x => x.Key)).Union(b?.Select(x => x.Key) ?? []))
            {
                var value = Merge(b?[key], l[key], r[key], path + "/" + key, resolution);
                if (value is not null) result[key] = value;
            }
            return result;
        }
        // Lists of identified items (categories, income, bills) merge independently.
        if (local is JsonArray la && remote is JsonArray ra && baseline is JsonArray ba
            && Identified(la) && Identified(ra) && Identified(ba))
        {
            var merged = (JsonObject)Merge(Index(ba), Index(la), Index(ra), path, resolution)!;
            return new JsonArray(merged.Select(p => p.Value?.DeepClone()).ToArray());
        }
        return resolution switch {
            "local" => local?.DeepClone(),
            "remote" => remote?.DeepClone(),
            _ => throw new AccountConflictException(path)
        };
    }
    private static bool Identified(JsonArray items) => items.All(n => n is JsonObject o && o["Id"] is not null)
        && items.Select(n => n!["Id"]!.ToString()).Distinct().Count() == items.Count;
    private static JsonObject Index(JsonArray items) => new(items.Select(n => new KeyValuePair<string, JsonNode?>(n!["Id"]!.ToString(), n.DeepClone())));
}
