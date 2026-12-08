using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Goblin_Vault.Services;

internal sealed partial class ScannerLearning
{
    private sealed record QualityEvent(string Id, string Version, long Week, string[] Fields);
    internal static readonly string[] QualityFields = ["shop", "date", "total", "rounding", "items", "name", "price", "unchanged", "saved", "abandoned", "totalOnly"];
    private static bool ValidVersion(string version) => Regex.IsMatch(version, @"^[0-9]{1,4}(-[0-9]{1,4}){1,3}_m[0-9]{1,8}_p[0-9]{1,2}$");
    private bool HasQualityEvents { get { lock (stateLock) return state.QualityQueue.Count > 0; } }
    internal Dictionary<string, Dictionary<string,int>> QualityReports { get { lock (stateLock) return new(state.QualityReports); } }

    internal void RecordQuality(string version, string[] fields)
    {
        if (!ValidVersion(version) || fields.Length == 0 || fields.Except(QualityFields).Any()) return;
        lock (stateLock)
        {
            if (!state.Enabled || !SameAccount) return;
            var week = SharedScannerModel.Week(DateTimeOffset.UtcNow);
            var next = state.QualityQueue.Where(e => e.Week > week - 8 * SharedScannerModel.WeekMs).TakeLast(511).ToList();
            next.Add(new(Guid.NewGuid().ToString("N"), version, week, fields.Distinct().ToArray()));
            try { Save(state with { QualityQueue = next }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        }
        _ = SyncAsync();
    }

    private async Task SyncQualityAsync(string jwt, long week, string? selectedVersion)
    {
        var versions = new HashSet<string>();
        if (selectedVersion != null && ValidVersion(selectedVersion)) versions.Add(selectedVersion);
        string UrlFor(string version, long bucket, string suffix) => endpoint[..endpoint.IndexOf("/scannerLearning/", StringComparison.Ordinal)] +
            "/scannerQuality/" + version + "/weeks/" + WeekPath(bucket) + suffix + ".json?auth=" + Uri.EscapeDataString(jwt);
        for (var n = 0; n < 32 && SameAccount && Enabled; n++)
        {
            QualityEvent? item;
            lock (stateLock) item = state.QualityQueue.FirstOrDefault();
            if (item == null) break;
            if (ValidVersion(item.Version) && item.Week <= week && item.Week > week - 8 * SharedScannerModel.WeekMs)
            {
                var ballot = "/private/" + Uri.EscapeDataString(uid);
                using var response = await http.GetAsync(UrlFor(item.Version, item.Week, ballot));
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return;
                response.EnsureSuccessStatusCode();
                var prior = await response.Content.ReadFromJsonAsync<JsonObject>();
                if ((bool?)prior?["seen"]?[item.Id] != true && ((int?)prior?["ballot"]?["count"] ?? 0) < 256)
                {
                    var prefix = ballot[1..];
                    var update = new JsonObject { ["week"] = item.Week, ["last"] = item.Id, ["stats/reviewed"] = Increment(),
                        [prefix + "/seen/" + item.Id] = true, [prefix + "/ballot/count"] = Increment() };
                    if (prior?["ballot"]?["count"] == null) update["stats/members"] = Increment();
                    foreach (var field in item.Fields) update["stats/" + field] = Increment();
                    if (!SameAccount || !Enabled) return;
                    using var written = await http.PatchAsJsonAsync(UrlFor(item.Version, item.Week, ""), update);
                    if (written.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return;
                    written.EnsureSuccessStatusCode();
                }
                versions.Add(item.Version);
            }
            if (!SameAccount) return;
            lock (stateLock) Save(state with { QualityQueue = state.QualityQueue.Where(e => e.Id != item.Id).ToList() });
        }
        var reports = QualityReports.Where(p => long.TryParse(p.Key.Split('/').Last(), out var w) && w > week - 4 * SharedScannerModel.WeekMs).ToDictionary();
        foreach (var version in versions)
        for (int n = 0; n < (selectedVersion == null ? 1 : 4); n++)
        {
            var start = week - n * SharedScannerModel.WeekMs;
            using var response = await http.GetAsync(UrlFor(version, start, "/stats"));
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) continue;
            response.EnsureSuccessStatusCode();
            var stats = await response.Content.ReadFromJsonAsync<Dictionary<string,int>>();
            if (stats?.GetValueOrDefault("members") >= 3) reports[version + "/" + WeekPath(start)] = stats;
        }
        if (SameAccount) lock (stateLock) Save(state with { QualityReports = reports });
    }
}
