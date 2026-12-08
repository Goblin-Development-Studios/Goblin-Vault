using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;

internal static class TreeVaultChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var codec = new TreeVault(key, "test-account");
        const string id = "00112233445566778899aabbccddeeff";
        var data = new JsonObject {
            ["v1"] = new JsonObject {
                ["financeProfile"] = JsonNode.Parse("""{"Categories":[{"Name":"Groceries","IsActive":true,"Group":null,"FormerNames":[]}],"Shops":[{"Name":"Test shop"}],"Region":{"Currency":"CHF"}}"""),
                ["transactions"] = new JsonObject { [id] = JsonNode.Parse("""{"AmountChf":4.35,"Items":[{"ProductName":"Coffee","AmountChf":4.35}]}""") },
                ["paymentBook"] = JsonNode.Parse("""{"History":[],"Plans":[{"Name":"Rent"}]}"""),
                ["receiptProductNames"] = new JsonObject { ["private-lookup"] = "Private correction" },
                ["import data by person"] = new JsonObject { ["private user key"] = 42 },
                ["recurringExpenses"] = new JsonObject()
            }, ["old export"] = new string('x', 70000)
        };
        var wire = codec.Create(data);
        var cats = wire["financeProfile"]!["Categories"]!["0"]!;
        check(cats["IsActive"] is JsonValue && cats["Name"]!.GetValue<string>() != "Groceries"
            && wire["transactions"]![id]!["Items"]!["0"]!["AmountChf"] is JsonValue
            && wire["paymentBook"]!["Plans"]!["0"]!["Name"] is JsonValue, "v4 keeps the nested v1 group, record and field paths");
        var json = wire.ToJsonString();
        check(new[] { "Groceries", "Coffee", "Private correction", "private-lookup", "private user key", "import data by person", "Test shop" }
            .All(s => !json.Contains(s)) && JsonNode.DeepEquals(codec.ReadFull(wire), data),
            "v4 restores typed values, empty containers and private legacy keys with encrypted values on the wire");
        // REST may serialize a dense numeric collection as a JSON array, even though child writes use numeric keys.
        wire["financeProfile"]!["Categories"] = new JsonArray(cats.DeepClone());
        check(JsonNode.DeepEquals(codec.ReadFull(wire), data), "v4 reads Firebase numeric maps and arrays identically");
        var next = data.DeepClone().AsObject();
        next["v1"]!["financeProfile"]!["Categories"]![0]!["Name"] = "Food";
        var patch = codec.Patch(data, next, 2);
        const string name = "financeProfile/Categories/0/Name";
        var index = patch.Single(p => p.Key.StartsWith("_sync/index/"));
        check(patch.Count == 3 && patch[name] is JsonValue && codec.ChangedPath(index.Key.Split('/')[2], index.Value!, 1, 2) == name,
            "a category rename uploads one encrypted leaf plus sync metadata and requests only that leaf on other devices");
        next["v1"]!["transactions"]![id]!["Items"]![0]!["ProductName"] = "Tea";
        check(codec.Patch(data, next, 2).ContainsKey("transactions/" + id + "/Items/0/ProductName"), "receipt item edits also transfer individual fields");
        var altered = wire.DeepClone().AsObject();
        altered["financeProfile"]!["Categories"]![0]!["Name"] = cats["IsActive"]!.DeepClone();
        bool Rejects(TreeVault reader, JsonObject tree)
        { try { reader.ReadFull(tree); return false; } catch (CryptographicException) { return true; } }
        check(Rejects(codec, altered) && Rejects(new TreeVault(key, "another-account"), wire), "v4 binds encrypted values to the account and full field path");
        altered = wire.DeepClone().AsObject();
        altered["financeProfile"]!.AsObject().Remove("Shops");
        check(Rejects(codec, altered), "an omitted branch fails whole-tree integrity verification");
    }
}
