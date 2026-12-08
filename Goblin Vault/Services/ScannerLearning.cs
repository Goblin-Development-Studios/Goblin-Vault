using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

internal sealed partial class ScannerLearning
{
    private sealed record LocalState(bool Enabled, List<ScanFeedback> Pending, Dictionary<long,Dictionary<string,int>> Reports, DateTimeOffset Checked)
    {
        public List<QualityEvent> QualityQueue { get; init; } = [];
        public Dictionary<string, Dictionary<string,int>> QualityReports { get; init; } = [];
    }
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    internal static ScannerLearning Current => AccountData.Get(() => {
        var folder = AccountData.DirectoryPath;
        var user = AccountData.UserId;
        var choiceFile = AccountData.PathFor(user, FileSystem.AppDataDirectory) + ".scanner-sharing";
        return new ScannerLearning(folder, choiceFile, user, Client, FirebaseClientConfiguration.Current.DatabaseUrl,
            () => FirebaseAuthService.Instance.GetIdTokenAsync(),
            () => FirebaseAuthService.Instance.UserId == AccountData.UserId && folder == AccountData.DirectoryPath);
    });
    private readonly string file, choiceFile, uid, endpoint;
    private readonly HttpClient http;
    private readonly Func<Task<string?>> token;
    private readonly Func<bool> signedIn;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object stateLock = new();
    private LocalState state;
    private DateTimeOffset retry;
    internal ScannerLearning(string folder, string choiceFile, string user, HttpClient http, string database, Func<Task<string?>> token, Func<bool> signedIn)
    {
        file = Path.Combine(folder, "scanner-feedback-v1.json"); uid = user; endpoint = database.TrimEnd('/') + "/scannerLearning/v1/weeks";
        this.choiceFile = choiceFile; this.http = http; this.token = token; this.signedIn = signedIn;
        state = new(false, [], [], default);
        bool? legacyChoice = null;
        try
        {
            if (File.Exists(file))
            {
                using var cache = JsonDocument.Parse(File.ReadAllBytes(file));
                var root = cache.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Enabled", out var flag) &&
                    flag.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    legacyChoice = flag.GetBoolean();
                if (root.Deserialize<LocalState>() is { Pending: not null, Reports: not null } saved)
                    state = saved;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        var enabled = ReadChoice(legacyChoice);
        state = state with { Enabled = enabled, Pending = enabled && state.Enabled ? state.Pending.Where(ValidReview).TakeLast(512).ToList() : [] };
    }

    // This decision belongs to the account on this installation, independently of vault generations and feedback formats.
    private bool ReadChoice(bool? legacy)
    {
        try { return JsonSerializer.Deserialize<bool>(File.ReadAllBytes(choiceFile)); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
        if (legacy is bool value)
        {
            try { WriteChoice(value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Retry migration from the legacy flag next launch. */ }
        }
        return legacy == true;
    }

    private void WriteChoice(bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(choiceFile)!);
        File.WriteAllText(choiceFile + ".tmp", enabled ? "true" : "false");
        File.Move(choiceFile + ".tmp", choiceFile, true);
    }

    private static bool ValidReview(ScanFeedback entry)
    {
        const int all = (1 << SharedScannerModel.Patterns) - 1;
        return entry != null && Guid.TryParseExact(entry.Id, "N", out _) && entry.Week >= 345600000 &&
            entry.Week % SharedScannerModel.WeekMs == 345600000 && ((entry.Yes | entry.No) & ~all) == 0 && (entry.Yes & entry.No) == 0;
    }

    private bool SameAccount => uid.Length > 0 && AccountData.UserId == uid && signedIn();
    internal bool Enabled { get { lock (stateLock) return state.Enabled; } }
    internal Dictionary<long,Dictionary<string,int>> Reports { get { lock (stateLock) return new(state.Reports); } }
    internal int Active { get {
        var week = SharedScannerModel.Week(DateTimeOffset.UtcNow);
        lock (stateLock) return SharedScannerModel.Fit(state.Reports.Where(w => w.Key <= week && w.Key > week - SharedScannerModel.Weeks * SharedScannerModel.WeekMs).Select(w=>w.Value));
    } }
    private void Save(LocalState value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(file + ".tmp", file, true);
        state = value;
    }
    internal void SetEnabled(bool value)
    {
        lock (stateLock)
        {
            if (state.Enabled == value) return;
            // Clear any old queue before enabling again, even after an interrupted opt-out.
            if (value && File.Exists(file)) Save(state with { Pending = [] });
            WriteChoice(value);
            state = state with { Enabled = value, Pending = [], QualityQueue = [] };
            if (!value) Save(state);
        }
    }
    internal void Record(ScanFeedback review)
    {
        lock (stateLock)
        {
            if (!state.Enabled || !SameAccount || !ValidReview(review) || state.Pending.Any(p => p.Id == review.Id)) return;
            var pending = state.Pending.Where(p => p.Week >= SharedScannerModel.Week(DateTimeOffset.UtcNow) - 7 * SharedScannerModel.WeekMs).TakeLast(511).ToList();
            pending.Add(review);
            try { Save(state with { Pending = pending }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        }
        _ = SyncAsync();
    }
    private static string WeekPath(long week) => week.ToString(CultureInfo.InvariantCulture);
    private string Url(long week, string path, string jwt) => endpoint + "/" + WeekPath(week) + path + ".json?auth=" + Uri.EscapeDataString(jwt);
    private static JsonObject Increment() => new() { [".sv"] = new JsonObject { ["increment"] = 1 } };

    internal async Task SyncAsync(bool refreshReport = false, string? qualityVersion = null)
    {
        if (!SameAccount) return;
        if (refreshReport) await gate.WaitAsync();
        else if (!await gate.WaitAsync(0)) return;
        try
        {
            var now = DateTimeOffset.UtcNow; var week = SharedScannerModel.Week(now);
            bool fetch;
            lock (stateLock) {
                fetch = refreshReport || now - state.Checked >= TimeSpan.FromHours(6) || state.Checked > now;
                if ((!fetch && state.Pending.Count == 0 && state.QualityQueue.Count == 0) || !refreshReport && now < retry) return;
            }
            var jwt = await token();
            if (string.IsNullOrEmpty(jwt) || !SameAccount) return;
            var updatedWeeks = new HashSet<long>();
            for (var sent=0; sent<32 && SameAccount; sent++)
            {
                ScanFeedback? review;
                lock (stateLock) review = state.Enabled ? state.Pending.FirstOrDefault() : null;
                if (review is null) break;
                if (review.Week >= week - 7 * SharedScannerModel.WeekMs && review.Week <= week)
                {
                    var owner = "/private/" + Uri.EscapeDataString(uid);
                    var received = await http.GetFromJsonAsync<bool?>(Url(review.Week, owner + "/seen/" + review.Id, jwt));
                    var existing = received == true ? null : await http.GetFromJsonAsync<JsonObject>(Url(review.Week, owner + "/ballot", jwt));
                    if (!SameAccount || !Enabled) return;
                    if (received != true && ((int?)existing?["count"] ?? 0) < 256)
                    {
                        var patch = new JsonObject { ["week"] = review.Week, ["last"] = review.Id, ["stats/reviewed"] = Increment(),
                            [owner[1..] + "/ballot/count"] = Increment(), [owner[1..] + "/seen/" + review.Id] = true };
                        if (existing?["count"] is null) patch["stats/members"] = Increment();
                        if (review.Edited) patch["stats/edited"] = Increment();
                        for (var i=0; i<SharedScannerModel.Patterns; i++) {
                            var key = SharedScannerModel.Keys[i]; var bit = 1 << i;
                            bool yes = (review.Yes & bit) != 0, no = (review.No & bit) != 0;
                            if (yes == no || existing?["votes"]?[key] != null) continue;
                            patch[owner[1..] + "/ballot/votes/" + key] = yes ? 1 : -1;
                            patch["stats/" + (yes ? "yes/" : "no/") + key] = Increment();
                        }
                        using var response = await http.PatchAsJsonAsync(Url(review.Week, "", jwt), patch);
                        response.EnsureSuccessStatusCode();
                        updatedWeeks.Add(review.Week);
                    }
                }
                if (!SameAccount) return;
                lock (stateLock) Save(state with { Pending = state.Pending.Where(p => p.Id != review.Id).ToList() });
            }
            if (SameAccount && (qualityVersion != null || HasQualityEvents))
                await SyncQualityAsync(jwt, week, qualityVersion);
            if ((!fetch && updatedWeeks.Count == 0) || !SameAccount) return;
            var reports = Reports.Where(p => p.Key <= week && p.Key > week - SharedScannerModel.Weeks * SharedScannerModel.WeekMs).ToDictionary();
            for (var n=0; n<SharedScannerModel.Weeks; n++)
            {
                var start = week - n * SharedScannerModel.WeekMs;
                if (!fetch && !updatedWeeks.Contains(start)) continue;
                using var response = await http.GetAsync(Url(start, "/stats", jwt));
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) continue;
                response.EnsureSuccessStatusCode();
                var stats = await response.Content.ReadFromJsonAsync<JsonObject>();
                if (stats == null || (int?)stats["members"] is not >= 3) continue;
                var counts = new Dictionary<string,int>();
                foreach (var key in new[]{"members","reviewed","edited"}) counts[key] = (int?)stats[key] ?? 0;
                foreach (var key in SharedScannerModel.Keys) {
                    counts[key+"Y"] = (int?)stats["yes"]?[key] ?? 0;
                    counts[key+"N"] = (int?)stats["no"]?[key] ?? 0;
                }
                reports[start] = counts;
            }
            if (SameAccount) lock (stateLock) Save(state with { Reports = reports, Checked = fetch ? now : state.Checked });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException or
            JsonException or InvalidOperationException or FormatException or OverflowException)
        { retry = DateTimeOffset.UtcNow.AddMinutes(2); }
        finally { gate.Release(); }
    }
}
