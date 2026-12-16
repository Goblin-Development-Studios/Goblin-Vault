using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;

internal static class ReceiptModelChecks
{
    private sealed class ModelServer(byte[] bytes) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri != ReceiptModelUpdates.Url || request.Content is not null)
                throw new Exception("Unexpected receipt model request.");
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    public static async Task Run(string root, Action<bool, string> check)
    {
        var sample = new[] { "Corner Shop", "Article", "Peaches 2.00", "Bread 3.00", "Total de la vente CHF 5.00", "VISA CHF 5.00", "TVA 0.40" };
        var parsed = ReceiptLineParser.Parse(sample, sample[0]);
        check(parsed.Total == 5m && parsed.Items.Count == 2, "model recovers an unfamiliar reconciled total before tender");
        sample[3] = "Bread 4.00";
        check(ReceiptLineParser.Parse(sample, sample[0]).Total is null, "conflicting basket prevents model promotion");
        sample[3] = "Bread 3.00";
        sample[4] = "Energy bar 5.00";
        check(ReceiptLineParser.Parse(sample, sample[0]).Items.Count == 3, "an ordinary priced product survives ambiguous tender evidence");
        sample[4] = "Proteinriegel CHF 5.00";
        check(ReceiptLineParser.Parse(sample, sample[0]) is { Total: null, Items.Count: 3 },
            "currency on an ordinary product is insufficient evidence for a total");

        string[] basket = ["Denner", "M Bezeichnung Betrag", "B Trauben lose", "0.325 kg x 4.00 CHF/kg 1.30",
            "B Eistee 50cl", "2 x 1.55 CHF 3.10", "Total Waren CHF 4.40", "Kreditkarten 4.40"];
        var result = ReceiptLineParser.Parse(basket, basket[0]);
        check(result is { Total: 4.40m, Items.Count: 2 } && result.Items[0].AmountChf == 1.30m && result.Items[1].AmountChf == 3.10m,
            "Denner scale and pack extensions stay with their products before an unfamiliar checkout total");
        basket[^1] = "Kreditkarten 4.45";
        check(ReceiptLineParser.Parse(basket, basket[0]).Total is null, "Denner mismatched tender prevents promotion");

        var cache = Path.Combine(root, "model-cache");
        using var source = typeof(ReceiptLineModel).Assembly.GetManifestResourceStream("Goblin_Vault." + ReceiptLineModel.FileName)!;
        var json = JsonNode.Parse(source)!.AsObject();
        int bundled = ReceiptLineModel.Bundled.Revision;
        json["revision"] = bundled + 1;
        var newer = Encoding.UTF8.GetBytes(json.ToJsonString());
        var server = new ModelServer(newer);
        using var client = new HttpClient(server);
        var updates = new ReceiptModelUpdates(cache, client);
        check(updates.Current.Revision == bundled, "first offline run has embedded model");
        await updates.RefreshAsync();
        await updates.RefreshAsync();
        check(updates.Current.Revision == bundled + 1 && server.Requests == 1, "valid newer model installed and daily checks throttled");
        var restart = new ReceiptModelUpdates(cache, client);
        await restart.RefreshAsync();
        check(restart.Current.Revision == bundled + 1 && server.Requests == 1, "cached model and throttle survive restart");
        var marker = Path.Combine(cache, ReceiptLineModel.FileName + ".checked");
        var cached = Path.Combine(cache, ReceiptLineModel.FileName);
        json["revision"] = bundled;
        async Task TryResponse(byte[] bytes, string label)
        {
            File.Delete(marker);
            using var trial = new HttpClient(new ModelServer(bytes));
            var checkUpdate = new ReceiptModelUpdates(cache, trial);
            await checkUpdate.RefreshAsync();
            check(checkUpdate.Current.Revision == bundled + 1 && newer.SequenceEqual(File.ReadAllBytes(cached)), label);
        }
        await TryResponse(Encoding.UTF8.GetBytes(json.ToJsonString()), "older remote revision cannot roll back the cache");
        json["revision"] = bundled + 2;
        json["format"] = 999;
        await TryResponse(Encoding.UTF8.GetBytes(json.ToJsonString()), "unknown schema preserves working weights");
        await TryResponse(new byte[ReceiptLineModel.MaxBytes + 1], "oversized update preserves working weights");
        await TryResponse("not JSON"u8.ToArray(), "malformed update preserves working weights");
        File.WriteAllText(cached, "broken");
        check(new ReceiptModelUpdates(cache, client).Current.Revision == bundled, "corrupt device cache falls back to bundled model");

        var memory = new ReceiptProductMemory(root);
        memory.Confirm("Corner Shop", [("Lem0n Soda", "Lemon Soda")]);
        check(new ReceiptProductMemory(root).Suggest("Corner Shop", "Lem0n Soda") == "Lemon Soda", "saved product correction is reused offline");
        check(memory.Suggest("Other shop", "Lem0n Soda") == "Lem0n Soda"
            && new ReceiptProductMemory(Path.Combine(root, "other-account")).Suggest("Corner Shop", "Lem0n Soda") == "Lem0n Soda",
            "learned names are scoped to the shop and account");
        memory.Confirm("Corner Shop", [("Lem0n Soda", "Lem0n Soda")]);
        check(new ReceiptProductMemory(root).Suggest("Corner Shop", "Lem0n Soda") == "Lem0n Soda", "reviewer can reverse a learned correction");
    }
}
