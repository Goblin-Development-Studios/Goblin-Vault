using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal record RoomLink(string Id, bool Owner, string? Other, bool Accepted, string? Invite, int Version, string? Wrapped);
internal record SharedRoom(RoomLink Link, SharedStatement Source, Dictionary<string,SharedEntry?> Edits)
{
    public SharedStatement Statement { get; } = Source.Apply(Edits);
    public decimal Adjustment => Statement.Balance - Source.Balance;
}

internal sealed partial class Community
{
    internal static Community Current => AccountData.Get(() => new Community());
    private readonly string uid = AccountData.UserId;
    private readonly string generation = AccountData.Generation ?? "";
    private readonly string cachePath = Path.Combine(AccountData.DirectoryPath,"community.cache");
    private readonly SemaphoreSlim gate = new(1,1);
    private readonly CancellationTokenSource lifetime = new();
#if DEBUG && WINDOWS && SHARING_DESKTOP_TEST
    // This target is built separately with synthetic sessions and no production configuration.
    private static readonly HttpClient Http = new(new DesktopPair.Transport()) { Timeout = TimeSpan.FromSeconds(20) };
    private static string Endpoint => DesktopPair.Endpoint;
    private static bool Configured => true;
#else
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private static string Endpoint => FirebaseClientConfiguration.Current.CommunityUrl;
    private static bool Configured => Uri.TryCreate(Endpoint,UriKind.Absolute,out var uri) && uri.Scheme == Uri.UriSchemeHttps;
#endif
    private RSA? identity;
    private byte[]? key;
    private AccountSync? session;
    private bool Active => session is { Access: VaultAccess.Ready, ReopenAfterReset: false } && session == AccountSync.Current &&
        !lifetime.IsCancellationRequested && uid.Length > 0 && uid == AccountData.UserId && uid == FirebaseAuthService.Instance.UserId &&
        generation == (AccountData.Generation ?? "");
    internal string Code { get; private set; } = "";
    internal string DisplayCode => Code.Length == 0 ? Status : SharingCrypto.Format(Code);
    internal string Status { get; private set; } = Configured ? L.T("Connecting your account…") : L.T("Sharing and notifications are not configured yet.");
    internal InboxMessage[] Messages { get; private set; } = [];
    // Local release notes never enter the encrypted remote cache or push delivery.
    private readonly string historyKey = "release-reads-" + Path.GetFileName(AccountData.DirectoryPath);
    private HashSet<string>? historyReads;
    private HashSet<string> HistoryReads
    {
        get
        {
            if (historyReads != null) return historyReads;
            if (Preferences.Default.ContainsKey(historyKey))
                return historyReads = Preferences.Default.Get(historyKey, "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            // On first use, only the latest release has a red dot. Keep all skipped versions on later upgrades.
            historyReads = ReleaseHistory.Notes.Skip(1).Select(n => n.Id).ToHashSet();
            Preferences.Default.Set(historyKey, string.Join(',', historyReads));
            return historyReads;
        }
    }
    internal InboxMessage[] Inbox => ReleaseHistory.Merge(Messages, HistoryReads);
    internal RoomLink[] Links { get; private set; } = [];
    internal Dictionary<string, SharedRoom> Rooms { get; private set; } = [];
    internal event EventHandler? Changed;
    internal event EventHandler? StatementsChanged;
    private HashSet<string> pendingReads = [];
    private record Cache(string Code, InboxMessage[] Messages, RoomLink[] Links, Dictionary<string,SharedRoom> Rooms, HashSet<string> Pending);
    private string? stamp;
    private DateTimeOffset nextBackgroundCheck;
    private long projectedRevision = -1;
    private DateTime projectedDay;
    private SharedRoom? confirmedEdit;
    private record Feed(RoomLink[] Rooms, InboxMessage[] Messages,string Stamp);

    internal void Start(AccountSync sync)
    {
        session = sync;
        sync.Changed += OnSync;
        _ = RefreshAsync();
    }
    private void OnSync(object? sender, EventArgs e)
    {
        if (session?.ReopenAfterReset == true) { Stop(); return; }
        var ownerChanged = session?.ContentRevision != projectedRevision && Links.Any(l => l.Owner && l.Other != null);
        if (gate.CurrentCount != 0 && (DateTimeOffset.UtcNow >= nextBackgroundCheck || ownerChanged && Status.Length == 0))
            MainThread.BeginInvokeOnMainThread(() => _ = RefreshAsync());
    }
    internal void Stop()
    {
        if (session != null) session.Changed -= OnSync;
        lifetime.Cancel();
        confirmedEdit = null;
#if WINDOWS
        desktopToken = null;
#endif
        identity?.Dispose();
        if (key != null) CryptographicOperations.ZeroMemory(key);
        key = null; identity = null; Code = ""; Rooms.Clear(); Messages = []; Links = [];
    }
    private void EnsureActive()
    {
        if (!Configured || !Active) throw new InvalidOperationException(L.T(Configured
            ? "Unlock encrypted sync to use sharing." : "Sharing and notifications are not configured yet."));
    }

    private async Task<JsonElement> Send(object request)
    {
        EnsureActive();
        var token = await FirebaseAuthService.Instance.GetIdTokenAsync() ?? throw new InvalidOperationException(L.T("Sign in"));
        return await Post(request, token, await AppCheckTokenAsync(token));
    }

    private async Task<JsonElement> Post(object request, string token, string? checkToken)
    {
        EnsureActive();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request, JsonSerializerOptions.Web);
        using var message = new HttpRequestMessage(HttpMethod.Post,Endpoint) { Content = new ByteArrayContent(bytes) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token);
        if (checkToken != null) message.Headers.Add("X-Firebase-AppCheck",checkToken);
#if WINDOWS
        message.Headers.Add("X-GV-Proof", DeviceProof(bytes));
#endif
        using var result = await Http.SendAsync(message,lifetime.Token);
        EnsureActive();
        if (!result.IsSuccessStatusCode && result.Content.Headers.ContentType?.MediaType == "application/json")
        {
            var error = await result.Content.ReadFromJsonAsync<JsonElement>(lifetime.Token);
            EnsureActive();
            var reason = error.TryGetProperty("code",out var code) ? code.GetString() : "";
            if (reason is "unregistered" or "beta") ForgetGuestAccess();
            if (reason == "appCheck") {
#if WINDOWS
                desktopToken = null;
#endif
                throw CheckFailed();
            }
            if (reason is "paused" or "beta" or "unregistered" or "rate")
                throw new SharingUnavailable(L.T(reason switch {
                    "paused" => "Sharing is paused. Your personal vault still works.",
                    "beta" => "Sharing is limited to approved beta accounts.",
                    "unregistered" => "This PC needs approval. Copy its approval code in Settings → Account.",
                    _ => "Sharing is busy. Please try again later."
                }));
        }
        if (!result.IsSuccessStatusCode) throw new InvalidOperationException(L.T(result.StatusCode switch {
            HttpStatusCode.Conflict => "This account changed. Reopen it before saving.",
            HttpStatusCode.TooManyRequests => "Too many invitations. Try again later.",
            HttpStatusCode.Forbidden => "You no longer have access.",
            _ => "Could not sync shared accounts. Try again."
        }));
        var json = await result.Content.ReadFromJsonAsync<JsonElement>(lifetime.Token);
        EnsureActive();
        return json;
    }

    // Only a confirmed removal of account or PC access invalidates cached guest
    // statements. Preserve the owner's edits through outages and beta pauses.
    private void ForgetGuestAccess()
    {
        var hadGuestAccounts = Rooms.Values.Any(r => !r.Link.Owner);
        identity?.Dispose();
        identity = null;
        Code = "";
        stamp = null;
        confirmedEdit = null;
        Messages = [];
        pendingReads.Clear();
        Links = Links.Where(l => l.Owner).ToArray();
        Rooms = Rooms.Where(r => r.Value.Link.Owner).ToDictionary();
        registered = null;
        Preferences.Remove(ActivePush);
#if WINDOWS
        desktopToken = null;
#endif
        Save();
        if (hadGuestAccounts) StatementsChanged?.Invoke(this,EventArgs.Empty);
        Changed?.Invoke(this,EventArgs.Empty);
    }

    private async Task Connect()
    {
        if (identity != null) return;
        if (key == null)
        {
            var local = await session!.SharingKeyAsync();
            EnsureActive();
            key = local;
            if (File.Exists(cachePath))
            {
                try {
                    var saved = SharingCrypto.Open<Cache>(File.ReadAllText(cachePath),key,uid,"cache");
                    (Code,Messages,Links,Rooms,pendingReads) = (saved.Code,saved.Messages,saved.Links,saved.Rooms,saved.Pending);
                    Changed?.Invoke(this,EventArgs.Empty);
                    StatementsChanged?.Invoke(this,EventArgs.Empty);
                } catch (Exception) { /* Rebuild an unreadable cache from the server. */ }
            }
        }
        var account = await Send(new { op="identity" });
        if (!account.TryGetProperty("secret",out _))
        {
            var pair = await Task.Run(() => {
                using var rsa = RSA.Create(3072);
                return (Public:rsa.ExportSubjectPublicKeyInfo(), Private:rsa.ExportPkcs8PrivateKey());
            });
            try {
                EnsureActive();
                account = await Send(new { op="identity", publicKey=pair.Public,
                    secret=SharingCrypto.Seal(pair.Private,key,uid,"identity") });
            } finally { CryptographicOperations.ZeroMemory(pair.Private); }
        }
        var secret = SharingCrypto.Open<byte[]>(account.GetProperty("secret").GetString()!,key,uid,"identity");
        var signer = RSA.Create();
        try {
            signer.ImportPkcs8PrivateKey(secret,out _);
            var code = SharingCrypto.Fingerprint(signer.ExportSubjectPublicKeyInfo());
            if (code != account.GetProperty("code").GetString()) throw new CryptographicException();
            Code = code;
            identity = signer;
        } catch { signer.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private void Save()
    {
        if (key == null || !Active) return;
        var data = new Cache(Code,Messages,Links,Rooms,pendingReads);
        try {
            File.WriteAllText(cachePath + ".tmp",VaultEncryption.Seal(JsonSerializer.SerializeToUtf8Bytes(data),key,uid,"shared-cache").ToJsonString());
            File.Move(cachePath + ".tmp",cachePath,true);
        } catch (IOException) { /* Local caching is optional. */ }
    }
    internal void Read(params string[] ids)
    {
        bool local = false, remote = false;
        foreach (var id in ids)
        {
            if (id.StartsWith("release-", StringComparison.Ordinal)) local |= HistoryReads.Add(id);
            else remote |= pendingReads.Add(id);
        }
        if (local) Preferences.Default.Set(historyKey, string.Join(',', HistoryReads));
        if (remote)
        {
            Messages = Messages.Select(m => pendingReads.Contains(m.Id) ? m with { Read = true } : m).ToArray();
            Save();
        }
        Changed?.Invoke(this,EventArgs.Empty);
        if (remote && Active) _ = RefreshAsync();
    }
    internal async Task<byte[][]> Pictures(string id) =>
        (await Send(new { op="post",id })).GetProperty("images").Deserialize<byte[][]>() ?? [];

    internal async Task RefreshAsync()
    {
        if (!Configured || !Active) return;
        await gate.WaitAsync();
        try {
            await Connect();
            await Pull();
            Status = "";
            await SyncDevice();
        }
        catch (SharingUnavailable e) { Status = e.Message; }
        catch (Exception) { Status = L.T("Could not sync shared accounts. Try again."); }
        finally {
            nextBackgroundCheck = DateTimeOffset.UtcNow.AddSeconds(Status.Length == 0 && Links.Length > 0 ? 120 : 300);
            gate.Release();
            if (Active) Changed?.Invoke(this,EventArgs.Empty);
        }
    }
    private async Task Pull()
    {
        foreach (var ids in pendingReads.ToArray().Chunk(200))
        {
            await Send(new { op="read",ids });
            pendingReads.ExceptWith(ids);
        }
        var response = await Send(new { op="pull",stamp });
        var unchanged = response.TryGetProperty("unchanged",out _);
        var revision = session!.ContentRevision;
        var day = DateTime.Today;
        var feed = unchanged ? new Feed(Links,Messages,stamp!) : response.Deserialize<Feed>(JsonSerializerOptions.Web)!;
        var messages = feed.Messages.OrderByDescending(m => m.At).Select(m => pendingReads.Contains(m.Id) ? m with {Read=true} : m).ToArray();
        bool dirty = !Links.SequenceEqual(feed.Rooms) || !Messages.SequenceEqual(messages);
#if WINDOWS
        if (Active) NotifyNewMessages(messages);
#endif
        Messages = messages;
        Links = feed.Rooms;
        // Drop access as soon as the membership response arrives, even if a
        // different statement is temporarily unavailable or fails authentication.
        var removed = Rooms.Keys.Where(id => !Links.Any(l => l.Id == id && (l.Owner || l.Accepted))).ToArray();
        foreach (var id in removed) Rooms.Remove(id);
        bool changed = removed.Length > 0;
        // Compare the private baseline at most once per pull, and skip disk
        // reads entirely for unchanged polls. Midnight can add dated postings.
        bool checkOwner = !unchanged || projectedRevision != revision || day != projectedDay;
        bool canProject = checkOwner && Links.Any(l => l.Owner && l.Other != null)
            && !session.HasConflict && !session.HasPendingChanges;
        try {
            foreach (var link in Links.Where(l => l.Owner || l.Accepted))
            {
                try {
                    // A concurrent edit or revocation invalidates the local copy.
                    // Only trust it after the server returns the exact next link.
                    if (confirmedEdit?.Link == link)
                    {
                        Rooms[link.Id] = confirmedEdit;
                        changed = true;
                    }
                    if (!Rooms.TryGetValue(link.Id,out var room) || room.Link != link)
                    {
                        var data = await Send(new {op="fetch", room=link.Id, link.Version});
                        var k = Unwrap(link);
                        try {
                            room = new(link, SharingCrypto.Open<SharedStatement>(data.GetProperty("base").GetString()!,k,link.Id,"base"),
                                SharingCrypto.Open<Dictionary<string,SharedEntry?>>(data.GetProperty("edits").GetString()!,k,link.Id,"edits"));
                        } finally { CryptographicOperations.ZeroMemory(k); }
                        Rooms[link.Id] = room;
                        changed = true;
                    }
                    if (canProject && link.Owner && link.Other != null && session.ContentRevision == revision &&
                        FindSource(link.Id) is { } source && !source.SameContents(room.Source))
                    {
                        var k = Unwrap(link);
                        try {
                            await Send(new { op="project",room=link.Id,link.Version,box=SharingCrypto.Seal(source,k,link.Id,"base") });
                            Rooms[link.Id] = new(link with {Version=link.Version+1},source,room.Edits);
                            changed = true;
                        } finally { CryptographicOperations.ZeroMemory(k); }
                    }
                } catch (Exception e) when (e is CryptographicException or InvalidDataException or JsonException or FormatException)
                {
                    if (Rooms.Remove(link.Id)) changed = true;
                    // A bad statement must not silence other accounts or the inbox.
                }
            }
            stamp = feed.Stamp;
            confirmedEdit = null;
            if (canProject || !Links.Any(l => l.Owner && l.Other != null))
                (projectedRevision, projectedDay) = (revision, day);
        } finally {
            if (changed || dirty) Save();
            if (changed && Active) StatementsChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    private byte[] Unwrap(RoomLink link) => identity!.Decrypt(Convert.FromBase64String(link.Wrapped!),RSAEncryptionPadding.OaepSHA256);

    private async Task Change(Func<Task> action)
    {
        EnsureActive();
        await gate.WaitAsync();
        try {
            await Connect();
            await action();
        } finally { gate.Release(); await RefreshAsync(); }
    }
    internal Task Answer(InboxMessage message,bool accept) => Change(() =>
        Send(new {op="answer",room=message.Room,invite=message.Id,accept}));
    internal Task StopSharing(RoomLink link) => Change(() =>
        Send(new {op="remove",room=link.Id,link.Invite}));

    internal Task Invite(Guid? account,string code) => Change(async () => {
        if (code == Code) throw new InvalidOperationException(L.T("Enter another person’s Vault ID."));
        var result = await Send(new { op="lookup",to=code });
        var recipient = result.GetProperty("publicKey").GetBytesFromBase64();
        if (SharingCrypto.Fingerprint(recipient) != code) throw new InvalidOperationException(L.T("Vault ID not found."));
        var room = RoomId(account);
        var prior = Rooms.GetValueOrDefault(room);
        var data = Source(account) ?? throw new InvalidOperationException(L.T("This account has been removed."));
        var k = RandomNumberGenerator.GetBytes(32);
        try {
            await Send(new { op="invite",to=code,room,version=prior?.Link.Version ?? 0,
                ownerKey=SharingCrypto.Wrap(k,identity!.ExportSubjectPublicKeyInfo(),Code),
                guestKey=SharingCrypto.Wrap(k,recipient,code),
                @base=SharingCrypto.Seal(data,k,room,"base"),
                edits=SharingCrypto.Seal(prior?.Edits ?? [],k,room,"edits") });
        } finally { CryptographicOperations.ZeroMemory(k); }
    });
    internal Task Edit(SharedRoom room,string id,SharedEntry? entry) => Change(async () => {
        var edits = new Dictionary<string,SharedEntry?>(room.Edits) { [id] = entry };
        _ = room.Source.Apply(edits);
        var k = Unwrap(room.Link);
        try {
            await Send(new { op="edit",room=room.Link.Id,room.Link.Version,box=SharingCrypto.Seal(edits,k,room.Link.Id,"edits") });
            confirmedEdit = new(room.Link with { Version=room.Link.Version+1 },room.Source,edits);
        } finally { CryptographicOperations.ZeroMemory(k); }
    });

    private string RoomId(Guid? account) => SharingCrypto.Room(key!,account,generation);
    internal bool HasSharingLink(Guid? id) => key != null && Links.Any(l => l.Owner && l.Other != null && l.Id == RoomId(id));
    internal SharedRoom? Owned(Guid? id) => key == null ? null : Rooms.GetValueOrDefault(RoomId(id)) is { Link.Owner:true } room ? room : null;
    internal IEnumerable<SharedRoom> Joined => Rooms.Values.Where(r => !r.Link.Owner && r.Link.Accepted);
    private SharedStatement? FindSource(string room)
    {
        if (RoomId(null) == room) return Source(null);
        var fund = PersonalFinances.Instance.Profile.FundAccounts.FirstOrDefault(f => RoomId(f.Id) == room);
        return fund == null ? null : Source(fund.Id);
    }
    internal static SharedStatement? Source(Guid? id)
    {
        var profile = PersonalFinances.Instance.Profile;
        var fund = profile.FundAccounts.SingleOrDefault(a => a.Id == id);
        var main = id == null ? profile.MainAccount : null;
        if (main == null && fund == null) return null;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var tx = FinanceWorkspaceService.Instance.Transactions;
        var book = PaymentPlanService.Instance.Book;
        var goals = SavingsGoalService.Instance.Movements;
        var total = fund != null ? FundBalances.Value(profile,fund,today,tx,book,goals)
            : MainAccountStatement.Build(profile,tx,book,goals,today)?.Balance;
        if (total == null) return null;
        var start = main?.OpeningDate ?? fund?.ClosingDate ?? DateOnly.MinValue;
        if (main?.IsClosingBalance == true || fund?.ClosingDate != null) start = start.AddDays(1);
        return SharedStatement.Project(id,main?.Name ?? fund!.Name,L.Currency,total.Value,
            ActivityLedger.Events(profile,tx,book,goals,start,today));
    }
}
