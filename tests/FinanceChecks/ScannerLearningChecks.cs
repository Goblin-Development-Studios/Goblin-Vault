using System.Net;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;

internal static class ScannerLearningChecks
{
    internal static void Run(string root, Action<bool,string> check)
    {
        var votes = SharedScannerModel.Votes("Juice 250m1", "Juice 250ml").Single();
        check(votes == (0,true) && SharedScannerModel.Votes("Juice 250m1","Juice 250m1").Single() == (0,false),
            "reviewed spelling and confirmed original cast opposite votes, without transmitting the spelling");
        check(!SharedScannerModel.Votes("Juice 250m1","Completely different").Any(), "an unrelated rename abstains");
        Dictionary<string,int> Week(int yes,int no) => new() { ["members"]=5, ["unitY"]=yes, ["unitN"]=no };
        check(SharedScannerModel.Fit([Week(1,0),Week(1,0),Week(1,0)])==0 && SharedScannerModel.Fit([Week(3,1)])==0,
            "repeat weeks from one person cannot trigger learning and weak agreement keeps the original");
        var shown = new[] { new SharedScannerModel.ShownProduct("Tea 25c1","Tea 25cl",2m,false,0,false) };
        var saved = new[] { new Goblin_Vault.Models.ExpenseItem { ProductName="Tea 25cl",AmountChf=2m } };
        var time = DateTimeOffset.UtcNow;
        ScanFeedback Evaluate(SharedScannerModel.ShownProduct row, bool changed = false) =>
            SharedScannerModel.Review([row], saved, changed, null, 2m, 0m, time);
        check(Evaluate(shown[0]) is { Edited:false, Yes:1 } && Evaluate(shown[0] with { Personal=true }).Yes == 0,
            "accepting displayed text counts as untouched, with private personal mappings excluded from shared votes");
        check(Evaluate(shown[0] with { Displayed="Tea 25c1" }).Edited && Evaluate(shown[0] with { Price=null }).Edited
            && Evaluate(shown[0] with { FinalIndex=-1 }).Edited && Evaluate(shown[0],true).Edited,
            "edited names, prices, replaced rows and header corrections all mark a reviewed scan once");
        check(SharedScannerModel.Review([], saved, false,null,2,0,time).Edited, "adding a missed item counts toward the correction rate");
        var mask = SharedScannerModel.Fit([Week(4,1)]);
        check(SharedScannerModel.Suggest("Juice 250m1",mask)=="Juice 250ml" && SharedScannerModel.Suggest("Plain juice",mask)=="Plain juice",
            "community agreement generalizes to a new product");
        ReceiptLineParser.SharedTotal = () => true;
        try
        {
            var lines = new[] { "Corner Shop", "Article", "Tea 2.00", "Bread 3.00", "Solde [2] CHF 5.00", "VISA CHF 5.00" };
            check(ReceiptLineParser.Parse(lines, lines[0]) is { Total: 5m, Items.Count: 2 }, "shared model recovers a supported summary shape with tender and basket evidence");
            lines[4] = "Energy bar 5.00";
            check(ReceiptLineParser.Parse(lines, lines[0]).Items.Count == 3, "learning never promotes an ordinary product on matching prices alone");
        }
        finally { ReceiptLineParser.SharedTotal = null; }
        var mem = new ReceiptProductMemory(root, "fixture");
        mem.Confirm("shop",[("Juice 250m1","Juice 250m1")], rememberOriginal:true);
        check(mem.HasSuggestion("shop","Juice 250m1") && !mem.HasSuggestion("other","Juice 250m1"),
            "a personal choice to retain the original spelling overrides a shared suggestion");
        CheckSavedChoice(root, check);
    }

    private static void CheckSavedChoice(string root, Action<bool,string> check)
    {
        var originalDirectory = FileSystem.AppDataDirectory;
        var originalUser = AccountData.UserId;
        var phone = Path.Combine(root, "scanner-choice-phone");
        const string user = "scanner-choice-test";
        const string cacheName = "scanner-feedback-v1.json";
        const string oldCache = """{"Enabled":true,"Pending":[],"Reports":{},"Checked":"2026-01-01T00:00:00Z"}""";
        try
        {
            FileSystem.AppDataDirectory = phone;
            AccountData.Select(user);
            var cache = Path.Combine(AccountData.DirectoryPath, cacheName);
            File.WriteAllText(cache, oldCache);
            check(ScannerLearning.Current.Enabled, "update imports an existing scanner opt-in");
            File.WriteAllText(cache, "{");
            AccountData.Select(user);
            check(ScannerLearning.Current.Enabled, "saved scanner opt-in survives an unreadable feedback cache");
            AccountData.AdoptGeneration(user, Guid.NewGuid().ToString("N"));
            AccountData.Select(user);
            check(ScannerLearning.Current.Enabled && !File.Exists(Path.Combine(AccountData.DirectoryPath, cacheName)),
                "scanner preference survives a new vault folder without carrying feedback into it");
            ScannerLearning.Current.SetEnabled(false);
            File.WriteAllText(Path.Combine(AccountData.DirectoryPath, cacheName), oldCache);
            AccountData.Select(user);
            check(!ScannerLearning.Current.Enabled, "an explicit scanner opt-out wins over an older opted-in cache");
            ScannerLearning.Current.SetEnabled(true);
            AccountData.Select("scanner-choice-other");
            check(!ScannerLearning.Current.Enabled, "another account on the phone starts with sharing off");
            var otherCache = Path.Combine(AccountData.DirectoryPath, cacheName);
            File.WriteAllText(otherCache, """{"Enabled":true,"Pending":{},"Reports":[]}""");
            AccountData.Select("scanner-choice-other");
            check(ScannerLearning.Current.Enabled, "upgrade recovers the old choice even if the pending feedback format cannot load");
            FileSystem.AppDataDirectory = Path.Combine(root, "scanner-choice-second-device");
            AccountData.Select(user);
            check(!ScannerLearning.Current.Enabled, "sharing stays off on a new device until its user opts in");
            FileSystem.AppDataDirectory = phone;
            AccountData.Select(user);
            check(ScannerLearning.Current.Enabled, "signing back into the same account restores this device's choice");
        }
        finally
        {
            FileSystem.AppDataDirectory = originalDirectory;
            AccountData.Select(originalUser);
        }
    }

    private sealed class Loopback(Uri server) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect=false })
    {
        internal bool Offline, LoseNextReply;
        internal List<string> Writes { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Offline) throw new HttpRequestException("Test offline");
            var uri = request.RequestUri!;
            request.RequestUri = new Uri(server, uri.PathAndQuery + "&ns=demo-goblin-vault-default-rtdb");
            if (request.Method == HttpMethod.Patch) Writes.Add(await request.Content!.ReadAsStringAsync(token));
            var response = await base.SendAsync(request,token);
            if (request.Method == HttpMethod.Patch && !response.IsSuccessStatusCode)
                throw new HttpRequestException("Rejected scanner contribution: " + await response.Content.ReadAsStringAsync(token));
            if (request.Method == HttpMethod.Patch && LoseNextReply)
            { LoseNextReply=false; response.Dispose(); throw new HttpRequestException("Test lost response"); }
            return response;
        }
    }

    internal static async Task Emulator()
    {
        var host = Environment.GetEnvironmentVariable("FIREBASE_DATABASE_EMULATOR_HOST");
        if (!Uri.TryCreate("http://"+host,UriKind.Absolute,out var server) || server.Host!="127.0.0.1")
            throw new InvalidOperationException("Requires a loopback database emulator.");
        var week = SharedScannerModel.Week(DateTimeOffset.UtcNow);
        var prefix="/scannerLearning/v1/weeks/"+week;
        var handler=new Loopback(server);
        using var client=new HttpClient(handler);
        using var admin=new HttpClient { BaseAddress=server };
        admin.DefaultRequestHeaders.Authorization=new("Bearer","owner");
        var unique=Guid.NewGuid().ToString("N");
        ScannerLearning Device(int account, string device)
        {
            var uid=unique+account; AccountData.Select(uid);
            var folder = Path.Combine(AccountData.DirectoryPath, device);
            return new ScannerLearning(folder, folder + ".scanner-sharing", uid, client, "https://local.invalid",
                ()=>Task.FromResult<string?>(VaultEmulatorChecks.Token(uid)), ()=>true);
        }
        ScanFeedback Review(bool edited) => new(Guid.NewGuid().ToString("N"),week,edited,1,0);
        void Assert(bool condition,string message) { if(!condition) throw new Exception(message); Console.WriteLine("PASS " + message); }
        var first=Device(0,"phone");
        first.Record(Review(true)); await first.SyncAsync(true);
        Assert(handler.Writes.Count==0,"sharing defaults off");
        first.SetEnabled(true);
        first.Record(new("private product name",week,true,1,0)); await first.SyncAsync(true);
        Assert(handler.Writes.Count==0,"a malformed queue identifier never becomes an upload");
        handler.Offline=true;
        first.Record(Review(true)); await first.SyncAsync(true);
        first=Device(0,"phone"); handler.Offline=false; handler.LoseNextReply=true;
        await first.SyncAsync(true); await first.SyncAsync(true);
        var query=".json?ns=demo-goblin-vault-default-rtdb";
        var raw=JsonNode.Parse(await admin.GetStringAsync(prefix+"/stats"+query));
        Assert((int?)raw?["reviewed"]==1 && (int?)raw?["edited"]==1, "offline restart and lost acknowledgement count once");
        var another=Device(0,"pc"); another.SetEnabled(true); another.Record(Review(false)); await another.SyncAsync(true);
        Assert(another.Reports.Count==0,"one account across devices cannot expose a small cohort");
        for(int i=1;i<=2;i++) { var contributor=Device(i,"phone"); contributor.SetEnabled(true); contributor.Record(Review(false)); await contributor.SyncAsync(true); }
        var observer=Device(3,"pc"); await observer.SyncAsync(true);
        Assert(observer.Reports.TryGetValue(week,out var counts) && counts["reviewed"]==4 && counts["edited"]==1 && counts["unitY"]==3,
            "three accounts produce a weekly correction rate of one out of four and only three pattern votes");
        Assert(SharedScannerModel.Suggest("Water 500m1",observer.Active)=="Water 500ml","a different, opted-out account benefits from online learning");
        var previous=Device(0,"phone"); previous.Record(new(Guid.NewGuid().ToString("N"),week-SharedScannerModel.WeekMs,true,1,0)); await previous.SyncAsync(true);
        for(int i=1;i<=2;i++) { var contributor=Device(i,"phone"); contributor.Record(new(Guid.NewGuid().ToString("N"),week-SharedScannerModel.WeekMs,true,1,0)); await contributor.SyncAsync(true); }
        observer=Device(3,"pc"); await observer.SyncAsync(true);
        Assert(observer.Reports[week-SharedScannerModel.WeekMs]["edited"]==3 && observer.Reports[week]["edited"]==1,
            "late uploads appear in their review week, with corrected and untouched scans in the denominator");
        observer.SetEnabled(true); handler.Offline=true; observer.Record(Review(true)); await observer.SyncAsync(true);
        observer.SetEnabled(false); handler.Offline=false; var requests=handler.Writes.Count; await observer.SyncAsync(true);
        Assert(requests==handler.Writes.Count,"opting out discards unsent feedback");
        const string version = "0-9-23_m1_p0";
        for (int i=0; i<3; i++) {
            var device=Device(i,"quality"); device.SetEnabled(true);
            device.RecordQuality(version, i == 0 ? ["saved","price"] : i == 1 ? ["abandoned"] : ["saved","unchanged"]);
            await device.SyncAsync(true,version);
            Assert(i == 2 || device.QualityReports.Count == 0, "small app and model cohorts remain private");
        }
        observer=Device(3,"pc"); await observer.SyncAsync(true,version);
        var quality=observer.QualityReports[version+"/"+week];
        Assert(quality["saved"]==2 && quality["unchanged"]==1 && quality["abandoned"]==1 && quality["price"]==1,
            "versioned counts distinguish edits, abandoned scans and clean saves");
        using var regular=new HttpClient {BaseAddress=server};
        using var privateRead=await regular.GetAsync(prefix+"/private/"+unique+"0"+query+"&auth="+VaultEmulatorChecks.Token(unique+"3"));
        Assert(privateRead.StatusCode==HttpStatusCode.Unauthorized,"another account cannot read an individual's feedback bookkeeping");
        Assert(handler.Writes.All(s=>!s.Contains("500ml") && !s.Contains("Water") && !s.Contains("merchant",StringComparison.OrdinalIgnoreCase)), "shared requests contain counts and fixed voting codes");
    }
}
