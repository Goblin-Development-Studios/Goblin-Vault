using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
namespace Goblin_Vault.Views;

public sealed class AccountPage : FinancePage
{
    private Label? _status;
    private Entry? _name;
    private View? _conflict;
    private Button? _vault;
    private string _savedName = "";
    public AccountPage() => Prepare(this, L.T("Account"));
    protected override void OnAppearing()
    {
        base.OnAppearing(); Render();
        if (AccountSync.Current is { } sync) sync.Changed += Updated;
    }
    protected override void OnDisappearing() { if (AccountSync.Current is { } sync) sync.Changed -= Updated; base.OnDisappearing(); }
    private void Updated(object? sender, EventArgs e)
    {
        // Background sync must not rebuild the name field while someone types.
        if (_status is not null) _status.Text = AccountSync.Current?.Status ?? "";
        if (_vault is not null) _vault.Text = VaultAction;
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
        AddInfoHeading(body, L.T("Your account"), L.T("Sign in with this account on your phone and PC to see the same expenses and plans."));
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
            Button(L.T("Refresh"), async () => { await learning.SyncAsync(true); ShowTrend(); })));
        _conflict = Card(Text(L.T("Review changes"), 20, bold: true),
                Text(L.T("The same details changed on two devices. Choose which version to keep. A backup of this device's records is kept."), 14, Muted),
                Actions(Button(L.T("Keep this device's version"), () => Resolve("local")), Button(L.T("Use the other device's version"), () => Resolve("remote"))));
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
        if (!await DisplayAlertAsync(L.T("Resolve these changes?"), L.T("The selected version will be shared with your other devices."), L.T("Continue"), L.T("Cancel"))) return;
        await AccountSync.Current!.RefreshAsync(version); Updated(this, EventArgs.Empty);
    }
}
