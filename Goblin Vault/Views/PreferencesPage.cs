using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
namespace Goblin_Vault.Views;

public sealed class AccountPage : FinancePage
{
    private Label? _status;
    private Entry? _name;
    private View? _conflict;
    private Label? _difference;
    private Button? _vault;
    private string _savedName = "";
    private Label? _code;
    private Button? _copy;
    public AccountPage() => Prepare(this, L.T("Account"));
    protected override void OnAppearing()
    {
        base.OnAppearing(); Render();
        Community.Current.Changed += Updated;
        if (AccountSync.Current is { } sync) sync.Changed += Updated;
    }
    protected override void OnDisappearing() { Community.Current.Changed -= Updated; if (AccountSync.Current is { } sync) sync.Changed -= Updated; base.OnDisappearing(); }
    private void Updated(object? sender, EventArgs e)
    {
        // Background sync must not rebuild the name field while someone types.
        if (_code != null) _code.Text = Community.Current.DisplayCode;
        if (_copy != null) _copy.IsEnabled = Community.Current.Code.Length > 0;
        if (_status is not null) _status.Text = AccountSync.Current?.Status ?? "";
        if (_vault is not null) _vault.Text = VaultAction;
        if (_difference is not null) _difference.Text = AccountSync.Current?.ConflictDetail ?? "";
        if (_conflict is not null) _conflict.IsVisible = AccountSync.Current?.HasConflict == true;
        if (_name is not null && _name.Text == _savedName)
        {
            _savedName = PersonalFinances.Instance.Profile.DisplayName;
            _name.Text = _savedName;
        }
    }
    private void Render()
    {
        Prepare(this, L.T("Account"));
        var auth = FirebaseAuthService.Instance;
        var body = Body();
        body.MaximumWidthRequest = 800;
        AddInfoHeading(body, L.T("Your account"), L.T("Sign in with this account on your phone and PC to see the same expenses and plans."));
        _code = Text(Community.Current.DisplayCode,15,Green,true);
        _code.LineBreakMode = LineBreakMode.CharacterWrap;
        _copy = Button(L.T("Copy Vault ID"),async () => {
            await Clipboard.Default.SetTextAsync(Community.Current.DisplayCode);
            await DisplayAlertAsync(L.T("Vault ID"),L.T("Copied to clipboard."),L.T("OK"));
        });
        _copy.IsEnabled = Community.Current.Code.Length > 0;
        _copy.AutomationId = "account-public-id";
        body.Add(Card(Info(Text(L.T("Vault ID"),17,bold:true),L.T("Give this ID to someone who wants to invite you. Only accept invitations from people you know.")),_code,_copy));
#if ANDROID
        if (MainActivity.UpdatesEnabled)
        {
#if FIREBASE_BETA
            var testerStatus = Text(L.T(FirebaseBetaUpdates.CheckStatus()), 14, Muted);
            testerStatus.AutomationId = "beta-update-status";
#endif
            var check = Button(L.T("Check for updates"), async () =>
            {
                if (Platform.CurrentActivity is MainActivity main) await main.CheckForUpdatesAsync();
#if FIREBASE_BETA
                testerStatus.Text = L.T(FirebaseBetaUpdates.CheckStatus());
#endif
            });
            check.AutomationId = MainActivity.UpdateTarget;
            body.Add(Card(Text(L.T(MainActivity.UpdateTitle), 17, bold: true),
                Text($"Goblin Vault {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})"),
#if FIREBASE_BETA
                testerStatus,
#endif
                check));
        }
#endif
#if WINDOWS
        var approval = Button(L.T("Copy PC approval code"), async () => {
            await Clipboard.Default.SetTextAsync(Community.Current.ApprovalCode());
            await DisplayAlertAsync(L.T("PC approval"), L.T("Send this code to the beta organizer to approve this PC for sharing. Use your Vault ID to invite someone."), L.T("OK"));
        });
        approval.AutomationId = "copy-pc-approval";
        body.Add(approval);
#endif
        var draft = _name?.Text;
        _savedName = PersonalFinances.Instance.Profile.DisplayName;
        _name = Entry(L.T("Your name"), draft ?? _savedName);
        body.Add(Card(Field(L.T("Display name"), _name, L.T("Your name is shared across your connected devices.")),
            Button(L.T("Save profile"), async () => {
                PersonalFinances.Instance.SaveName(_name.Text ?? "");
                _savedName = PersonalFinances.Instance.Profile.DisplayName;
                _name.Text = _savedName;
                await FinanceProfileSync.Instance.RefreshAsync();
                Updated(this, EventArgs.Empty);
            }, true)));
        _status = Text(AccountSync.Current?.Status ?? "", 14, Muted);
        _vault = Button(VaultAction, OpenVault);
        body.Add(Card(Text(auth.Email, 20, bold: true), _status, _vault));
        var security = Stack(Text(L.T("Account security"), 20, bold: true),
            Button("Authenticator", () => Navigation.PushModalAsync(new AuthenticatorPage(() => Navigation.PopModalAsync()))));
        if (AccountSync.Current is { Access: VaultAccess.Ready } ready)
            security.Add(Button("Vault backup password", () => Navigation.PushModalAsync(new VaultAccessPage(ready, _ => Navigation.PopModalAsync()))));
        body.Add(Card(security));
        var learning = ScannerLearning.Current;
        var contribute = new Switch { IsToggled = learning.Enabled, AutomationId = "share-scanner-feedback" };
        SemanticProperties.SetDescription(contribute, L.T("Help improve the scanner"));
        contribute.Toggled += async (_, e) => {
            if (learning.Enabled == e.Value) return;
            try { learning.SetEnabled(e.Value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                contribute.IsToggled = learning.Enabled;
                await DisplayAlertAsync(L.T("Could not complete this"), ex.Message, L.T("OK"));
            }
        };
        var trend = Stack();
        void ShowTrend()
        {
            trend.Clear();
            foreach (var (versionWeek, counts) in learning.QualityReports.OrderByDescending(x => x.Key))
            {
                var parts = versionWeek.Split('/');
                var weekOf = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(parts[1])).UtcDateTime);
                trend.Add(Text($"{parts[0]} · {L.Date(weekOf)}", 15, bold: true));
                trend.Add(Text(L.F($"Itemized saves without edits: {counts.GetValueOrDefault("unchanged")}/{counts.GetValueOrDefault("saved")} · abandoned: {counts.GetValueOrDefault("abandoned")} · total only: {counts.GetValueOrDefault("totalOnly")}"), 14));
                trend.Add(Text(string.Join(" · ", ScannerLearning.QualityFields.Take(7).Where(k => counts.GetValueOrDefault(k) > 0)
                    .Select(k => L.T(char.ToUpperInvariant(k[0]) + k[1..]) + " " + counts[k])), 13, Muted));
            }
            var reports = learning.Reports;
            if (reports.Count == 0) { trend.Add(Text(L.T("Waiting for enough shared reviews."), 14, Muted)); return; }
            foreach (var (week, counts) in reports.OrderByDescending(w => w.Key))
            {
                var reviewed = counts.GetValueOrDefault("reviewed");
                if (reviewed < 1) continue;
                var corrected = counts.GetValueOrDefault("edited");
                if (week == reports.Keys.Max() && reports.TryGetValue(week - SharedScannerModel.WeekMs, out var previous) &&
                    previous.GetValueOrDefault("reviewed") > 0)
                {
                    var change = 100m * corrected / reviewed - 100m * previous.GetValueOrDefault("edited") / previous["reviewed"];
                    trend.Add(Text(L.F($"{change.ToString("+0.0;-0.0;0.0", L.NumberCulture)} percentage points vs previous week"), 14, Muted));
                }
                var start = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(week).UtcDateTime);
                trend.Add(Text($"{L.Date(start)} – {L.Date(start.AddDays(6))}   {corrected}/{reviewed} ({((double)corrected / reviewed).ToString("P0", L.NumberCulture)})", 14));
            }
        }
        ShowTrend();
        body.Add(Card(Text(L.T("Shared scanner learning"), 19, bold: true),
            Field(L.T("Help improve the scanner"), contribute, L.T("This device shares counts and votes on common scanner mistakes. Your account is used to count each vote once. Feedback excludes receipt photos, text, product names, shops and prices. Switching this off clears unsent feedback.") + "\n\n" + L.T("This device remembers your choice for this account across app updates.")),
            Info(Text(L.T("Scans needing edits"), 15, bold: true), L.T("Each week shows how many saved itemized scans needed a product, price, shop, date, total or rounding correction. Weeks appear after three accounts contribute.")), trend,
            Button(L.T("Refresh"), async () => { await learning.SyncAsync(true, ExpenseItemsEditor.QualityVersion); ShowTrend(); })));
        _difference = Text(AccountSync.Current?.ConflictDetail ?? "", 15, bold: true);
        _conflict = Card(Text(L.T("Review changes"), 20, bold: true),
                Text(L.T("The same details changed on two devices. Choose which version to keep. A backup of this device's records is kept."), 14, Muted),
                _difference, Actions(Button(L.T("Keep this device's version"), () => Resolve("local")), Button(L.T("Use the other device's version"), () => Resolve("remote"))));
        _conflict.IsVisible = AccountSync.Current?.HasConflict == true;
        body.Add(_conflict);
        body.Add(Button(L.T("Sign out"), async () => {
            var sync = AccountSync.Current;
            if (sync is not null) await sync.RefreshAsync();
            if (sync?.HasPendingChanges == true && !await DisplayAlertAsync(L.T("Changes waiting to sync"),
                L.T("Some changes are only on this device. They will be kept for this account and synced when you sign in here again."), L.T("Sign out"), L.T("Cancel"))) return;
            await ((App)Application.Current!).SignOutAsync(Window);
        }));
        PageBody = Scroll(body);
    }
    private string VaultAction => L.T(AccountSync.Current?.Access == VaultAccess.Ready ? "Device approvals" : "Set up or unlock encrypted sync");
    private async Task OpenVault()
    {
        if (AccountSync.Current is not { } sync) return;
        if (sync.Access == VaultAccess.Unknown) await sync.RefreshAsync();
        if (sync.Access == VaultAccess.Ready)
        {
            await Navigation.PushModalAsync(new DeviceApprovalsPage(sync));
        }
        else if (sync.Access is VaultAccess.Setup or VaultAccess.Locked)
            await Navigation.PushModalAsync(new VaultAccessPage(sync, async _ => { await Navigation.PopModalAsync(); }));
        else await DisplayAlertAsync(L.T("Encrypted sync"), sync.Status, L.T("OK"));
    }
    private async Task Resolve(string version)
    {
        var sync = AccountSync.Current;
        if (sync?.CurrentConflict is not { } issue) return;
        if (!await DisplayAlertAsync(L.T("Resolve these changes?"), issue.Difference, L.T("Continue"), L.T("Cancel"))) return;
        await sync.ResolveAsync(version, issue);
        Updated(this, EventArgs.Empty);
    }
}
