using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;

namespace Goblin_Vault.Services;

public sealed partial class AccountSync
{
    public static AccountSync? Current { get; private set; }
    private readonly string _uid = AccountData.UserId;
    private readonly string _folder = AccountData.DirectoryPath;
    private readonly FinanceProfileStore _profile = PersonalFinances.Instance;
    private readonly ReceiptProductMemory _receiptNames = ReceiptProductMemory.Current;
    private const string ReceiptNames = "receiptProductNames";
    private const string RecurringExpenses = "recurringExpenses";
    private readonly HttpClient _http;
    private readonly FirebaseAuthService _auth;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _applying, _stopped;
    private long _changeVersion;
    private Microsoft.Maui.Dispatching.IDispatcherTimer? _timer;
    private int _quietChecks;
    internal long ContentRevision { get; private set; }
    internal TimeSpan PollInterval => TimeSpan.FromSeconds(_quietChecks switch { 0 => 45, 1 => 90, _ => 120 });
    private void SetQuietChecks(int count)
    {
        _quietChecks = Math.Min(2,count);
        if (_timer != null && _timer.Interval != PollInterval) _timer.Interval = PollInterval;
    }
    private string StatePath => Path.Combine(_folder, "account-sync-base.json");
    public string Status { get; private set; } = L.T("Connecting your account…");
    internal AccountConflictException? CurrentConflict { get; private set; }
    private readonly Dictionary<string, (AccountConflictException Edits, string Choice)> _choices = new();
    public string ConflictDetail => CurrentConflict?.Difference ?? "";
    public bool HasConflict { get; private set; }
    public bool HasPendingChanges => !File.Exists(StatePath) || !JsonNode.DeepEquals(ReadLocal(), ReadJson(StatePath));
    public event EventHandler? Changed;
    public event EventHandler? DataChanged;
    private static readonly (string Key, string File)[] Files = [
        ("financeProfile", "finance-profile.json"), ("paymentBook", "payments.json"),
        ("transactions", "transactions.json"), ("savingsGoals", "savings-goals.json"), ("savingsGoalMovements", "savings-goal-movements.json"),
        (ReceiptNames, ReceiptProductMemory.FileName), (RecurringExpenses, RecurringExpenseStore.FileName)];

    public AccountSync(HttpClient? http = null, FirebaseAuthService? auth = null)
    {
        _http = http ?? new() { Timeout = TimeSpan.FromSeconds(20) };
        _auth = auth ?? FirebaseAuthService.Instance;
        // A fresh account starts with an empty baseline before any offline edits.
        if (!File.Exists(StatePath))
        {
            var baseline = ReadLocal();
            // Pre-sync personal corrections are local edits on the first connection.
            baseline[ReceiptNames] = new JsonObject();
            baseline[RecurringExpenses] = new JsonObject();
            WriteFile(StatePath, baseline);
        }
        PersonalFinances.Instance.Changed += LocalChanged;
        _receiptNames.Changed += LocalChanged;
        PaymentPlanService.Instance.Changed += LocalChanged;
        RecurringExpenseStore.Current.Changed += LocalChanged;
        FinanceWorkspaceService.Instance.TransactionsChanged += LocalChanged;
        SavingsGoalService.Instance.GoalsChanged += LocalChanged;
        Current = this;
    }
    public void Start(Microsoft.Maui.Dispatching.IDispatcher dispatcher)
    {
        _timer = dispatcher.CreateTimer();
        _timer.Interval = PollInterval;
        _timer.Tick += async (_, _) => {
            if (SameAccount) _ = ScannerLearning.Current.SyncAsync();
            await PollAsync();
        };
        _timer.Start();
    }
    internal Task<bool> PollAsync() => RefreshCore(null, idleCheck:true);
    private async void LocalChanged(object? sender, EventArgs args)
    {
        if (_applying || _stopped) return;
        ContentRevision++;
        SetQuietChecks(0);
        // Batch a payment's bill, expense and savings updates into one snapshot.
        var version = Interlocked.Increment(ref _changeVersion);
        await Task.Delay(500);
        if (!_stopped && version == Interlocked.Read(ref _changeVersion)) await RefreshCore(null);
    }
    public async Task StopAsync()
    {
        _stopped = true; _timer?.Stop();
        await _gate.WaitAsync(); _gate.Release();
        PersonalFinances.Instance.Changed -= LocalChanged;
        _receiptNames.Changed -= LocalChanged;
        PaymentPlanService.Instance.Changed -= LocalChanged;
        RecurringExpenseStore.Current.Changed -= LocalChanged;
        FinanceWorkspaceService.Instance.TransactionsChanged -= LocalChanged;
        SavingsGoalService.Instance.GoalsChanged -= LocalChanged;
        if (Current == this) Current = null;
        _http.Dispose();
    }
    private bool SameAccount => !_stopped && !ReopenAfterReset && _auth.IsSignedIn && _auth.UserId == _uid && AccountData.UserId == _uid;
    public Task<bool> RefreshAsync(string? resolution = null) => RefreshCore(resolution, waitForTurn: true, reviewed: CurrentConflict);
    internal Task<bool> ResolveAsync(string choice, AccountConflictException reviewed) =>
        RefreshCore(choice, waitForTurn: true, reviewed: reviewed);

    private async Task<bool> RefreshCore(string? resolution, byte[]? supplied = null, bool enrolling = false, bool waitForTurn = false, AccountConflictException? reviewed = null, bool idleCheck = false)
    {
        if (!SameAccount) return false;
        if (supplied is not null || waitForTurn) await _gate.WaitAsync();
        else if (!await _gate.WaitAsync(0)) return false;
        try
        {
            if (!SameAccount) return false;
            if (resolution is "local" or "remote" && reviewed != null)
                _choices[reviewed.Message] = (reviewed, resolution);
            string? Choose(AccountConflictException issue) =>
                _choices.TryGetValue(issue.Message, out var selected) && issue.SameEdits(selected.Edits) ? selected.Choice : null;
            var auth = _auth;
            var token = await auth.GetIdTokenAsync();
            if (token is null) { Status = auth.LastError; return false; }
            if (!SameAccount) return false;
            var settings = FirebaseRealtimeDatabaseSettings.Instance;
            var endpoint = settings.DatabaseUrl.TrimEnd('/') + "/users/" + Uri.EscapeDataString(_uid) + "/goblin-vault.json?auth=" + Uri.EscapeDataString(token);
            var stored = await LoadVaultKey();
            var key = supplied ?? stored.Key;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var treeState = (await TreeGet("/_sync/state", token))?.AsObject();
                if (treeState is not null)
                {
                    if (key is null) return RequireVault(VaultAccess.Locked);
                    try { if (await HandleTreeReset(treeState, key, token, supplied is not null || !stored.Active)) return true; }
                    catch (CryptographicException) { return RequireVault(VaultAccess.Locked); }
                }
                var editVersion = Interlocked.Read(ref _changeVersion);
                var (local, savedBaseline, baseline) = await Task.Run(() => {
                    var saved = ReadJson(StatePath) as JsonObject ?? throw new InvalidDataException();
                    return (ReadLocal(), saved, Normalize(saved, saved["financeProfile"]!));
                });
                if (!SameAccount) return false;
                if (treeState is null && (File.Exists(TreeCachePath) || AccountData.Generation is not null)) throw new InvalidDataException("Encrypted tree unavailable.");
                var toTree = treeState is null && await MigrationFlagEnabled("treeSyncEnabled", token);
                var head = treeState is null ? await RecordHead(token) : null;
                if (!SameAccount) return false;
                RemoteRecords? records = null;
                JsonObject root;
                string? etag = null;
                bool migrate = false, toRecords = false;
                if (treeState is not null)
                {
                    if (key is null) return RequireVault(VaultAccess.Locked);
                    try { records = await ReadTree(key, token, treeState, supplied is not null || !stored.Active); }
                    catch (CryptographicException) { return RequireVault(VaultAccess.Locked); }
                    if (records is null) continue;
                    root = records.Root.DeepClone().AsObject();
                }
                else if (head.HasValue && !toTree)
                {
                    if (key is null) return RequireVault(VaultAccess.Locked);
                    try { records = await ReadRecords(key, token, head.Value, supplied is not null || !stored.Active); }
                    catch (CryptographicException) { return RequireVault(VaultAccess.Locked); }
                    if (records is null) continue;
                    root = records.Root.DeepClone().AsObject();
                }
                else
                {
                    if (!head.HasValue && File.Exists(RecordCachePath)) throw new InvalidDataException("Record vault unavailable.");
                    using var get = new HttpRequestMessage(HttpMethod.Get, endpoint);
                    get.Headers.Add("X-Firebase-ETag", "true");
                    using var response = await _http.SendAsync(get);
                    response.EnsureSuccessStatusCode();
                    if (response.Headers.NonValidated.TryGetValues("ETag", out var versions) && versions.Count == 1)
                        etag = versions.Single();
                    var json = await response.Content.ReadAsStringAsync();
                    if (!SameAccount) return false;
                    var wire = await Task.Run(() => JsonNode.Parse(json)?.AsObject() ?? new JsonObject());
                    if (wire.ContainsKey("v4") || (wire.ContainsKey("v3") && !toTree)) continue;
                    migrate = !wire.ContainsKey("v2") && !wire.ContainsKey("v3");
                    if (migrate && stored.Active) throw new InvalidDataException("Encrypted account unavailable.");
                    if (migrate && !await RulesReady(token))
                    {
                        Access = VaultAccess.Unknown;
                        Status = L.T("Encrypted sync is waiting for the server update.");
                        return false;
                    }
                    if (migrate && (key is null || (supplied is not null && !enrolling)))
                        return RequireVault(VaultAccess.Setup);
                    if (!migrate && key is null) return RequireVault(VaultAccess.Locked);
                    if (migrate)
                    {
                        if (!SameAccount) return false;
                        if (enrolling) await StoreVaultKey(key!, active: false);
                        root = wire;
                    }
                    else if (wire["v3"] is JsonObject oldTree)
                    {
                        if (wire.Count != 1 || oldTree["documents"]?["financeProfile"] is null || oldTree["documents"]?["extensions"] is null)
                            throw new InvalidDataException("Incomplete record vault.");
                        root = RecordVault.Empty();
                        var codec = new RecordVault(key!, _uid);
                        var revision = (long)oldTree["head"]!;
                        try
                        {
                            codec.Read(root, RecordVault.Documents, oldTree["documents"]!.AsObject(), 0, revision);
                            codec.Read(root, RecordVault.Transactions, oldTree["transactions"]?.AsObject(), 0, revision);
                        }
                        catch (CryptographicException) { return RequireVault(VaultAccess.Locked); }
                    }
                    else
                    {
                        if (wire.Count != 1 || wire["v2"] is null) throw new InvalidDataException();
                        try { root = await Task.Run(() => JsonNode.Parse(VaultEncryption.Open(wire["v2"]!, key!, _uid, "account"))!.AsObject()); }
                        catch (CryptographicException) { return RequireVault(VaultAccess.Locked); }
                        if (root["v1"] is not JsonObject) throw new InvalidDataException();
                        toRecords = !toTree && await CanMigrateRecords(token);
                    }
                }
                if (!migrate)
                {
                    if (!SameAccount) return false;
                    if (!stored.Active || supplied is not null) await StoreVaultKey(key!, active: true);
                    Access = VaultAccess.Ready;
                }
                var merge = await Task.Run(() => PrepareMerge(root["v1"]?.AsObject() ?? new(), local, savedBaseline, baseline, Choose));
                if (!SameAccount) return false;
                if (editVersion != Interlocked.Read(ref _changeVersion)) continue;
                // Detect file updates from other writers too before publishing or applying changes.
                if ((migrate || toTree || toRecords || merge.Upload is not null || merge.ChangedFiles.Length > 0)
                    && !await Task.Run(() => JsonNode.DeepEquals(local, ReadLocal()))) continue;
                if (!SameAccount) return false;
                if (editVersion != Interlocked.Read(ref _changeVersion)) continue;
                bool pending = false;
                bool publishing = migrate || toTree || toRecords || merge.Upload is not null;
                if (publishing)
                {
                    if (merge.Upload is not null) root["v1"] = merge.Upload;
                    if (records is not null)
                    {
                        var committed = treeState is not null ? await WriteTree(token, key!, records, root) : await WriteRecords(token, key!, records, root);
                        if (!committed) continue;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(etag) || etag == "*") throw new InvalidDataException("Missing Firebase data version.");
                        var encrypted = await Task.Run(() => toTree ? ConvertTree(root, key!) : toRecords ? ConvertRecords(root, key!) : EncryptRoot(root, key!, migrate));
                        if (!SameAccount || editVersion != Interlocked.Read(ref _changeVersion)) continue;
                        using var put = new HttpRequestMessage(HttpMethod.Put, endpoint) {
                            Content = new StringContent(encrypted, Encoding.UTF8, "application/json")
                        };
                        put.Headers.TryAddWithoutValidation("if-match", etag);
                        // Firebase echoes a conditional PUT. Let HttpClient finish reading it
                        // asynchronously before Android disposes the response on the UI thread.
                        using var saved = await _http.SendAsync(put);
                        if (saved.StatusCode == HttpStatusCode.PreconditionFailed) continue;
                        saved.EnsureSuccessStatusCode();
                        if (!SameAccount) return false;
                        if (migrate) { await StoreVaultKey(key!, active: true); Access = VaultAccess.Ready; }
                        if (toRecords) await Task.Run(() => SaveRecordCache(new(1, root), key!));
                        if (toTree) await Task.Run(() => SaveTreeCache(new(1, root), key!));
                    }
                    pending = !await Task.Run(() => JsonNode.DeepEquals(local, ReadLocal()));
                }
                if (!SameAccount) return false;
                pending |= editVersion != Interlocked.Read(ref _changeVersion);
                if (!pending && merge.ChangedFiles.Length > 0) Apply(merge.Data, merge.ChangedFiles);
                if (pending && merge.ChangedFiles.Length > 0)
                {
                    // The remote edits were not applied. A successful PUT acknowledged our
                    // previous local snapshot; keep missing remote entries eligible for download.
                    if (publishing) await Task.Run(() => WriteFile(StatePath, local));
                }
                else if (merge.WriteBaseline) await Task.Run(() => WriteFile(StatePath, merge.Data));
                if (!SameAccount) return false;
                HasConflict = false; CurrentConflict = null; _choices.Clear();
                pending |= editVersion != Interlocked.Read(ref _changeVersion);
                // Only a successful unchanged timer tick backs off. User edits,
                // explicit refreshes and foreground resumes remain immediate.
                bool changed = publishing || merge.ChangedFiles.Length > 0;
                if (changed) ContentRevision++;
                SetQuietChecks(idleCheck && !changed && !pending ? _quietChecks + 1 : 0);
                Status = pending ? L.T("Changes waiting to sync.") : L.T("All changes synced.");
                return true;
            }
            Status = L.T("Changes waiting to sync."); return false;
        }
        catch (AccountConflictException conflict)
        {
            CurrentConflict = conflict;
            HasConflict = true; Status = L.T("The same details changed on two devices. Review them in Account."); return false;
        }
        catch (VaultKeyStorageException)
        {
            Status = L.T("This device could not securely save the key. Keep your backup and try again.");
            return false;
        }
        catch
        {
            Status = L.T("Saved on this device. Sync could not finish; it will retry automatically."); return false;
        }
        finally { _gate.Release(); Changed?.Invoke(this, EventArgs.Empty); }
    }
    private sealed record SyncMerge(JsonObject Data, JsonObject? Upload, string[] ChangedFiles, bool WriteBaseline);

    private static SyncMerge PrepareMerge(JsonObject cloud, JsonObject local, JsonObject savedBaseline, JsonObject baseline, Func<AccountConflictException, string?> choose)
    {
        var remote = Normalize(cloud, baseline["financeProfile"]!);
        string? Compare(AccountConflictException issue)
        {
            if (issue.Message.StartsWith("/transactions/", StringComparison.Ordinal))
            {
                var id = issue.Message.Split('/')[2];
                var row = local["transactions"]?[id] ?? remote["transactions"]?[id];
                issue.RecordTitle = new[] { "Merchant", "Description" }.Select(k => row?[k]?.ToString()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            }
            return choose(issue);
        }
        var merged = new JsonObject();
        foreach (var (key, _) in Files)
        {
            if (key == "financeProfile")
            {
                merged[key] = MergeProfile(baseline[key]!.AsObject(), local[key]!.AsObject(), remote[key]!.AsObject(), Compare);
                continue;
            }
            merged[key] = key == ReceiptNames
                ? ReceiptProductMemory.Merge(baseline[key]!.AsObject(), local[key]!.AsObject(), remote[key]!.AsObject())
                : AccountMerge.Merge(baseline[key], local[key], remote[key], "/" + key, choose: Compare);
        }
        ResolveReserveConflicts(merged, local, remote, null, choose);
        Validate(merged);
        JsonObject? upload = null;
        bool initialize = cloud["financeProfile"] is null;
        if (initialize || !JsonNode.DeepEquals(merged, remote))
        {
            foreach (var (key, _) in Files)
            {
                if ((!initialize || cloud[key] is not null) && JsonNode.DeepEquals(remote[key], merged[key])) continue;
                cloud[key] = key is "financeProfile" or "paymentBook" && cloud[key] is not null
                    ? ApplyModelChanges(cloud[key], remote[key], merged[key])
                    : merged[key]?.DeepClone();
            }
            upload = (JsonObject)cloud.DeepClone();
        }
        var changed = Files.Where(f => !JsonNode.DeepEquals(local[f.Key], merged[f.Key])).Select(f => f.Key).ToArray();
        return new(merged, upload, changed, !JsonNode.DeepEquals(savedBaseline, merged));
    }

    // Two devices can sell the same units offline. Resolve their position and sale receipts together,
    // including when both devices leave the same number of units and a field merge would see no conflict.
    internal static JsonNode? MergeProfile(JsonObject baseline, JsonObject local, JsonObject remote,
        Func<AccountConflictException, string?> choose)
    {
        static ILookup<string, JsonNode> Sales(JsonObject profile) => (profile["HoldingSales"] as JsonArray ?? [])
            .OfType<JsonNode>().ToLookup(s => s["HoldingId"]!.ToString());
        var prior = Sales(baseline);
        var here = Sales(local);
        var there = Sales(remote);
        JsonObject? localCopy = null, remoteCopy = null;
        foreach (var id in here.Select(g => g.Key).Intersect(there.Select(g => g.Key)))
        {
            var oldIds = prior[id].Select(s => s["Id"]!.ToString()).ToHashSet();
            var localIds = here[id].Select(s => s["Id"]!.ToString()).Where(s => !oldIds.Contains(s)).ToHashSet();
            var remoteIds = there[id].Select(s => s["Id"]!.ToString()).Where(s => !oldIds.Contains(s)).ToHashSet();
            if (localIds.IsSubsetOf(remoteIds) || remoteIds.IsSubsetOf(localIds)) continue;
            static JsonObject Snapshot(IEnumerable<JsonNode> sales, JsonObject profile, string id)
            {
                var ordered = sales.OrderBy(s => s["Date"]!.ToString()).ThenBy(s => s["Id"]!.ToString()).ToArray();
                var last = ordered[^1];
                return new JsonObject {
                    ["Summary"] = $"{last["Name"]} · {last["Date"]} · {L.T("Units sold")} {last["Units"]} · {L.Currency} {last["Gross"]}",
                    ["Sales"] = new JsonArray(ordered.Select(s => s.DeepClone()).ToArray()),
                    ["Holding"] = (profile["Holdings"] as JsonArray)?.FirstOrDefault(h => h?["Id"]?.ToString() == id)?.DeepClone()
                };
            }
            var issue = new AccountConflictException("/financeProfile/HoldingSales/" + id, Snapshot(here[id], local, id), Snapshot(there[id], remote, id));
            var side = choose(issue);
            if (side is not ("local" or "remote")) throw issue;
            var selected = side == "local" ? local : remote;
            var other = side == "local" ? remoteCopy ??= remote.DeepClone().AsObject() : localCopy ??= local.DeepClone().AsObject();
            foreach (var (collection, field) in new[] { ("Holdings","Id"), ("HoldingSales","HoldingId"), ("HoldingMarks","HoldingId") })
            {
                var target = other[collection]!.AsArray();
                foreach (var row in target.Where(n => n?[field]?.ToString() == id).ToArray()) target.Remove(row);
                foreach (var row in selected[collection]!.AsArray().Where(n => n?[field]?.ToString() == id)) target.Add(row!.DeepClone());
            }
        }
        return AccountMerge.Merge(baseline, localCopy ?? local, remoteCopy ?? remote, "/financeProfile", choose: choose);
    }

    // Typed models supply defaults and ignore unknown fields. Apply only the user's edits to
    // the original JSON so saving a category also preserves fields from other client versions.
    private static JsonNode? ApplyModelChanges(JsonNode? raw, JsonNode? before, JsonNode? after)
    {
        if (JsonNode.DeepEquals(before, after)) return raw?.DeepClone();
        if (raw is JsonObject source && before is JsonObject old && after is JsonObject edited)
        {
            var result = source.DeepClone().AsObject();
            foreach (var name in old.Select(p => p.Key).Union(edited.Select(p => p.Key)))
            {
                if (!edited.ContainsKey(name)) result.Remove(name);
                else if (!JsonNode.DeepEquals(old[name], edited[name]))
                    result[name] = ApplyModelChanges(source[name], old[name], edited[name]);
            }
            return result;
        }
        if (raw is JsonArray sourceRows && before is JsonArray oldRows && after is JsonArray editedRows
            && sourceRows.Count == oldRows.Count)
        {
            // Profile and payment lists identify rows by Id, or by FromMonth for revisions.
            static string? Identity(JsonNode? row) => row is JsonObject o ? (o["Id"] ?? o["FromMonth"])?.ToString() : null;
            var originals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < oldRows.Count; i++)
                if (Identity(oldRows[i]) is { } id) originals.Add(id, i);
            var rows = new JsonArray();
            foreach (var row in editedRows)
                rows.Add(Identity(row) is { } id && originals.TryGetValue(id, out var i)
                    ? ApplyModelChanges(sourceRows[i], oldRows[i], row) : row?.DeepClone());
            return rows;
        }
        return after?.DeepClone();
    }

    private JsonObject ReadLocal()
    {
        var data = new JsonObject();
        foreach (var (key, file) in Files)
        {
            var path = Path.Combine(_folder, file);
            var node = File.Exists(path) ? ReadJson(path) : null;
            data[key] = key == ReceiptNames ? ReceiptProductMemory.FromLocalFile(node, _uid) : node;
        }
        return Normalize(data, data["financeProfile"] ?? JsonSerializer.SerializeToNode(_profile.Profile)!);
    }
    // Two devices can independently save valid contributions that together exceed the bill,
    // or one can pay while the other is still funding it. Resolve that bill and its receipts together.
    internal static void ResolveReserveConflicts(JsonObject merged, JsonObject local, JsonObject remote, string? resolution,
        Func<AccountConflictException, string?>? choose = null)
    {
        var mergedPlans = merged["paymentBook"]!["Plans"]!.AsArray();
        if (!mergedPlans.Any(p => p?["Reserve"] is JsonObject || p?["SetAsides"] is JsonArray { Count: > 0 })) return;
        var book = merged["paymentBook"]!.Deserialize<PaymentBook>()!;
        var mergedHistory = merged["paymentBook"]!["History"]!.AsArray();
        foreach (var plan in book.Plans.Where(p => p.Reserve != null || p.SetAsides.Count > 0))
        {
            var history = book.History.Where(h => h.PlanId == plan.Id).ToList();
            try { PaymentPlanService.Validate(new() { Plans = [plan], History = history }); }
            catch (InvalidDataException)
            {
                JsonNode BillAndReceipts(JsonObject tree)
                {
                    var bookNode = tree["paymentBook"]!;
                    return new JsonObject {
                        ["Plan"] = bookNode["Plans"]!.AsArray().SingleOrDefault(n => n?["Id"]?.Deserialize<Guid>() == plan.Id)?.DeepClone(),
                        ["History"] = new JsonArray(bookNode["History"]!.AsArray().Where(n => n?["PlanId"]?.Deserialize<Guid>() == plan.Id).Select(n => n?.DeepClone()).ToArray())
                    };
                }
                var issue = new AccountConflictException("/paymentBook/Plans/" + plan.Id, BillAndReceipts(local), BillAndReceipts(remote));
                var choice = (choose?.Invoke(issue) ?? resolution) switch { "local" => local, "remote" => remote, _ => throw issue };
                var chosenBook = choice["paymentBook"]!;
                bool Same(JsonNode? node, string key) => node?[key]?.Deserialize<Guid>() == plan.Id;
                var original = mergedPlans.Single(n => Same(n, "Id"));
                var selected = chosenBook["Plans"]!.AsArray().SingleOrDefault(n => Same(n, "Id"));
                if (selected != null) mergedPlans[mergedPlans.IndexOf(original)] = selected.DeepClone();
                else mergedPlans.Remove(original);
                var records = chosenBook["History"]!.AsArray().Where(n => Same(n, "PlanId")).ToArray();
                foreach (var record in mergedHistory.Where(n => Same(n, "PlanId")).ToArray()) mergedHistory.Remove(record);
                foreach (var record in records) mergedHistory.Add(record!.DeepClone());
                var expenseIds = history.Select(h => h.Id).Union(records.Select(r => r!["Id"]!.Deserialize<Guid>()));
                foreach (var id in expenseIds.Select(id => id.ToString("N")))
                {
                    if (choice["transactions"]![id] is { } expense) merged["transactions"]![id] = expense.DeepClone();
                    else merged["transactions"]!.AsObject().Remove(id);
                }
            }
        }
    }

    private static JsonObject Normalize(JsonObject data, JsonNode fallbackProfile)
    {
        var result = new JsonObject {
            ["financeProfile"] = JsonSerializer.SerializeToNode((data["financeProfile"] ?? fallbackProfile).Deserialize<FinanceProfile>()),
            [ReceiptNames] = data[ReceiptNames]?.DeepClone() ?? new JsonObject(),
            [RecurringExpenses] = data[RecurringExpenses]?.DeepClone() ?? new JsonObject(),
            ["paymentBook"] = JsonSerializer.SerializeToNode(data["paymentBook"]?.Deserialize<PaymentBook>() ?? new())
        };
        foreach (var key in new[] { "transactions", "savingsGoals", "savingsGoalMovements" })
        {
            var node = data[key];
            result[key] = node is JsonArray array ? new JsonObject(array.Select(n => new KeyValuePair<string, JsonNode?>(
                Guid.Parse(n!["Id"]!.ToString()).ToString("N"), n.DeepClone()))) : node?.DeepClone() ?? new JsonObject();
        }
        // Firebase omits empty arrays; old expenses also have no Items field.
        foreach (var (_, record) in result["transactions"]!.AsObject())
        {
            record!["Items"] ??= new JsonArray();
            record["RoundingChf"] ??= 0;
        }
        return result;
    }
    private static void Validate(JsonObject data)
    {
        FinanceProfileStore.Validate(data["financeProfile"]!.Deserialize<FinanceProfile>()!);
        PaymentPlanService.Validate(data["paymentBook"]!.Deserialize<PaymentBook>()!);
        RecurringExpenseStore.Validate(data[RecurringExpenses]!.Deserialize<Dictionary<string, RecurringExpense>>()!);
        foreach (var (_, record) in data["transactions"]!.AsObject())
        {
            var transaction = record!.Deserialize<Goblin_Vault.Repositories.StoredTransactionRecord>()!;
            ProductSpending.Validate(transaction.Items, transaction.AmountChf, transaction.ReceiptAdjustment - transaction.Fees.Total, transaction.Fees);
        }
        foreach (var key in new[] { "transactions", "savingsGoals", "savingsGoalMovements" })
        {
            if (data[key] is not JsonObject map) throw new InvalidDataException();
            foreach (var (id, record) in map)
                if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty || !Guid.TryParse(record?["Id"]?.ToString(), out var recordId) || recordId != guid) throw new InvalidDataException();
        }
    }
    private void Apply(JsonObject data, string[] changedFiles)
    {
        _applying = true;
        try
        {
            var backup = Path.Combine(_folder, "before-sync"); Directory.CreateDirectory(backup);
            foreach (var (_, file) in Files)
                if (File.Exists(Path.Combine(_folder, file))) File.Copy(Path.Combine(_folder, file), Path.Combine(backup, file), true);
            foreach (var (key, file) in Files)
            {
                if (!changedFiles.Contains(key)) continue;
                var node = data[key]!;
                if (key is "transactions" or "savingsGoals" or "savingsGoalMovements") node = new JsonArray(((JsonObject)node).Select(p => p.Value?.DeepClone()).ToArray());
                WriteFile(Path.Combine(_folder, file), node);
            }
            if (changedFiles.Contains("financeProfile"))
            {
                _profile.Reload();
                L.Apply(_profile.Profile.Region);
            }
            if (changedFiles.Contains("paymentBook")) PaymentPlanService.Instance.Reload();
            if (changedFiles.Contains(RecurringExpenses)) RecurringExpenseStore.Current.Reload();
            if (changedFiles.Contains("transactions")) FinanceWorkspaceService.Instance.ReloadTransactions();
            if (changedFiles.Contains(ReceiptNames)) _receiptNames.Reload();
            if (changedFiles.Contains("savingsGoals") || changedFiles.Contains("savingsGoalMovements"))
                ((SavingsGoalService)SavingsGoalService.Instance).Reload();
        }
        finally { _applying = false; }
        DataChanged?.Invoke(this, EventArgs.Empty);
    }
    private static void WriteFile(string path, JsonNode node)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", node.ToJsonString()); File.Move(path + ".tmp", path, true);
    }

    private static JsonNode? ReadJson(string path)
    {
        // Saves replace complete files atomically. Let them replace a file while
        // sync is reading its previous snapshot; the existing recheck detects
        // any intervening edit before applying or acknowledging the merge.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonNode.Parse(stream);
    }
}
