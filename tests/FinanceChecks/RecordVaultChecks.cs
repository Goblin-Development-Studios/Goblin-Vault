using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;

internal static class RecordVaultChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var codec = new RecordVault(key, "fixture");
        var id = Guid.NewGuid().ToString("N");
        var id2 = Guid.NewGuid().ToString("N");
        var data = RecordVault.Empty();
        var root = data["v1"]!;
        root["financeProfile"] = new JsonObject { ["Label"] = "Private fixture label" };
        root["legacy"] = new string('x', 120000);
        root["recurringExpenses"] = new JsonObject { [id] = new JsonObject { ["Merchant"] = "Private recurring shop" } };
        data["extraRoot"] = 42;
        var record = new JsonObject { ["Id"] = id, ["AmountChf"] = 4.35m, ["CategoryName"] = "Groceries", ["Description"] = null };
        root["transactions"]![id] = record;
        var second = record.DeepClone(); second["Id"] = id2; root["transactions"]![id2] = second;
        var full = codec.Write(null, data, 1);
        var rows = full["transactions"]!.AsObject();
        check((string?)rows[id]!["AmountChf"] != (string?)rows[id2]!["AmountChf"] && !full.ToJsonString().Contains("Groceries"),
            "equal expense amounts have distinct ciphertext and private names stay encrypted");
        var restored = RecordVault.Empty();
        codec.Read(restored, "documents", full["documents"]!.AsObject(), 0, 1);
        codec.Read(restored, "transactions", rows, 0, 1);
        check(JsonNode.DeepEquals(restored, data), "migration preserves nulls and unknown legacy collections");
        var updated = data.DeepClone().AsObject();
        updated["v1"]!["recurringExpenses"]![id]!["AmountChf"] = 7;
        var changes = codec.Write(data, updated, 2);
        check(!full.ToJsonString().Contains("Private recurring shop") && !changes.Any(p => p.Key.StartsWith("transactions/"))
            && restored["v1"]!["recurringExpenses"]![id]!["Merchant"]!.GetValue<string>() == "Private recurring shop",
            "record sync preserves private recurring schedules as extensions and changing an estimate does not upload logged expenses");
        void Reject(Action action, string name)
        {
            try { action(); } catch (CryptographicException) { check(true, name); return; }
            throw new Exception(name);
        }
        void RejectRow(Action<JsonNode> change, string name)
        {
            var copy = rows.DeepClone().AsObject(); change(copy[id]!);
            Reject(() => codec.Read(RecordVault.Empty(), "transactions", copy, 0, 2), name);
        }
        RejectRow(row => row["AmountChf"] = row["CategoryName"]!.DeepClone(), "ciphertext is bound to the field");
        RejectRow(row => row["AmountChf"] = rows[id2]!["AmountChf"]!.DeepClone(), "ciphertext is bound to the transaction");
        RejectRow(row => row.AsObject().Remove("CategoryName"), "removed fields fail row authentication");
        RejectRow(row => row["_rev"] = 2L, "changed revision fails row authentication");
        Reject(() => new RecordVault(key, "other").Read(RecordVault.Empty(), "transactions", rows, 0, 1), "ciphertext is bound to the account");
        var pc = record.DeepClone(); pc["AmountChf"] = 7; pc["Merchant"] = "New shop";
        var phone = record.DeepClone(); phone["AmountChf"] = 8; phone["CategoryName"] = "Dining";
        var resolved = AccountMerge.Merge(record, phone, pc, resolution: "local")!;
        check((int)resolved["AmountChf"]! == 8 && (string?)resolved["Merchant"] == "New shop" && (string?)resolved["CategoryName"] == "Dining",
            "choosing a conflicting amount preserves independent edits from both devices");
    }
}
