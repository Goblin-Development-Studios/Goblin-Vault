using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;
using Goblin_Vault.Repositories;

// Runs the same sync code on Windows and Android against one loopback-only, synthetic account.
// Each launch starts a fresh client process. The disk cache and baseline survive between stages.
public static class DeviceRecordChecks
{
    private const string Project = "demo-goblin-vault";
    private static readonly Uri Emulator = new("http://127.0.0.1:19005");
    private static readonly Guid First = Guid.Parse("00000001-0000-4321-8888-000000000001");
    private static readonly Guid Second = Guid.Parse("00000002-0000-4321-8888-000000000001");
    private static readonly Guid Added = Guid.Parse("11111111-0000-4321-8888-000000000001");
    private static void Need(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static async Task<string> Run(string stage, string run)
    {
        if (!Guid.TryParseExact(run, "N", out _)) throw new ArgumentException("Requires a synthetic run identifier.");
        var uid = "record-check-" + run;
        var key = SHA256.HashData(Encoding.UTF8.GetBytes("LOCAL EMULATOR FIXTURE " + run));
        var code = Convert.ToHexString(key);
        var handler = new Traffic(Emulator, uid, VaultEmulatorChecks.Token(uid));
        using var http = new HttpClient(handler);
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, http);
        auth.ConfigureApiKey("test-client");
        Need(await auth.SignInEmailAsync("test@example.invalid", "fixture", false), "Fixture login failed");
        AccountData.Select(uid);
        var file = Path.Combine(AccountData.DirectoryPath, "transactions.json");
        JsonArray Local() => JsonNode.Parse(File.ReadAllText(file))!.AsArray();
        void Save(JsonArray items) => File.WriteAllText(file, items.ToJsonString());
        JsonObject Row(Guid id) => new() { ["Id"] = id.ToString(), ["AmountChf"] = 4.35m, ["Merchant"] = "Fixture store",
            ["CategoryName"] = "Groceries", ["Description"] = "Fixture food", ["Items"] = new JsonArray(), ["RoundingChf"] = 0 };
        JsonNode Find(JsonArray rows, Guid id) => rows.Single(r => (string?)r!["Id"] == id.ToString())!;
        using var admin = new HttpClient { BaseAddress = Emulator };
        admin.DefaultRequestHeaders.Authorization = new("Bearer", "owner");
        string Address(string path) => path + ".json?ns=" + Project + "-default-rtdb";
        async Task Set(string path, string json)
        {
            using var response = await admin.PutAsync(Address(path), new StringContent(json, Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
        }
        var remote = "users/" + uid + "/goblin-vault";
        if (stage is not ("seed" or "migrate")) await SecureStorage.Default.SetAsync("goblin-vault.v2." + uid, "A:" + Convert.ToBase64String(key));
        var sync = new AccountSync(http, auth);
        try
        {
            async Task Refresh() => Need(await sync.RefreshAsync(), "Sync failed: " + sync.Status);
            switch (stage)
            {
                case "seed":
                    await Set("vaultCapabilities/v2", "true");
                    var history = new JsonArray();
                    for (var i = 1; i <= 100; i++) history.Add(Row(Guid.Parse($"{i:x8}-0000-4321-8888-000000000001")));
                    Save(history);
                    Need(await sync.EnrollAsync(code), sync.Status);
                    Need((await admin.GetStringAsync(Address(remote + "/v2/format"))) == "2", "Missing old encrypted vault");
                    await Set("vaultCapabilities/recordSyncEnabled", "true");
                    break;
                case "migrate":
                    Need(await admin.GetStringAsync(Address(remote + "/v2/format")) == "2", "Phone must start from a v2 vault");
                    Need(await sync.UnlockAsync(code), "Migration failed: " + sync.Status);
                    Need(Local().Count == 100, "Incomplete migration");
                    Need(await admin.GetStringAsync(Address(remote + "/v2")) == "null", "Old format was retained");
                    var wire = JsonNode.Parse(await admin.GetStringAsync(Address(remote + "/v3/transactions/" + First.ToString("N"))))!;
                    Need(wire["AmountChf"]?.GetValue<string>().Length >= 40 && !wire.ToJsonString().Contains("Fixture store"), "Expected encrypted fields");
                    handler.Reset();
                    var edited = Local(); Find(edited, First)["AmountChf"] = 7.25m; Save(edited);
                    handler.Offline = true;
                    Need(!await sync.RefreshAsync() && sync.HasPendingChanges, "Offline edit was lost");
                    handler.Offline = false;
                    await Refresh();
                    Need(handler.Fields.Count == 4 && handler.Fields.Contains("transactions/" + First.ToString("N") + "/AmountChf"), "Unexpected fields uploaded");
                    break;
                case "pc-edit":
                    await Refresh();
                    var pc = Local();
                    Need(pc.Count == 100 && (decimal)Find(pc, First)["AmountChf"]! == 7.25m, "PC missed phone edit");
                    pc.Remove(Find(pc, Second)); pc.Add(Row(Added)); Save(pc);
                    handler.Reset(); await Refresh();
                    Need(handler.Fields.Count == 3, "Unexpected deletion/insertion upload");
                    break;
                case "receive":
                    await Refresh();
                    var phone = Local();
                    Need(phone.Count == 100 && phone.Any(r => (string?)r!["Id"] == Added.ToString())
                        && !phone.Any(r => (string?)r!["Id"] == Second.ToString()), "Phone missed insert/delete");
                    Need(handler.Received == 2, "Phone downloaded unrelated records");
                    Find(phone, Added)["CategoryName"] = "Household"; Save(phone);
                    await Refresh();
                    break;
                case "finish":
                    await Refresh();
                    Need((string?)Find(Local(), Added)["CategoryName"] == "Household" && handler.Received == 1, "PC missed category edit or downloaded history");
                    handler.Reset(); await Refresh();
                    Need(handler.Received == 0 && handler.Fields.Count == 0, "Idle sync downloaded history or wrote records");
                    break;
                default: throw new ArgumentException("Unknown stage");
            }
            return $"{stage} passed; {handler.Reads} reads, {handler.Received} changed records, {handler.UploadBytes} patch bytes, {handler.DownloadBytes} response bytes";
        }
        finally { await sync.StopAsync(); AccountData.Select(""); }
    }

    private sealed class Traffic(Uri local, string uid, string token) : VaultEmulatorChecks.Loopback(local, uid, token)
    {
        internal bool Offline;
        internal int Reads, Received, UploadBytes, DownloadBytes;
        internal readonly List<string> Fields = new();
        internal void Reset() { Reads = Received = UploadBytes = DownloadBytes = 0; Fields.Clear(); }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new IOException("Synthetic disconnect");
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Patch)
            {
                var body = await request.Content!.ReadAsByteArrayAsync(ct);
                Fields.AddRange(JsonNode.Parse(body)!.AsObject().Select(p => p.Key)); UploadBytes += body.Length;
            }
            var response = await base.SendAsync(request, ct);
            if (request.Method == HttpMethod.Get)
            {
                Reads++;
                var body = await response.Content.ReadAsByteArrayAsync(ct); DownloadBytes += body.Length;
                if (path.EndsWith("/transactions.json") || path.EndsWith("/documents.json"))
                    Received += JsonNode.Parse(body)?.AsObject().Count ?? 0;
            }
            return response;
        }
    }
}
