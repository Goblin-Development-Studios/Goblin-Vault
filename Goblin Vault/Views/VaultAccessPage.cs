using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class VaultAccessPage : ContentPage
{
    private readonly AccountSync sync;
    private readonly Func<bool, Task> finish;
    private AccountSync.DeviceTransfer? transfer;
    private readonly VerticalStackLayout body = Body();
    private readonly Label status = Text("", 14, Muted);
    private bool busy;
    private bool closed;

    public VaultAccessPage(AccountSync sync, Func<bool, Task> finish)
    {
        this.sync = sync;
        this.finish = finish;
        Prepare(this, L.T("Encrypted sync"));
        body.MaximumWidthRequest = 600;
        Content = Scroll(body);
        if (sync.Access == VaultAccess.Locked) Locked();
        else Backup(create: true);
    }

    private void Heading(string title, string hint)
    {
        body.Clear();
        status.Text = "";
        AddHeading(body, L.T(title), L.T(hint));
    }

    private void Footer()
    {
        body.Add(status);
        if (sync.Access == VaultAccess.Setup)
            body.Add(Text(L.T("If you finish later, your existing cloud records stay readable until you complete setup."), 14, Muted));
        body.Add(Button(sync.Access == VaultAccess.Ready ? "Cancel" : "Continue with local records", () => Finish(false)));
    }

    private void Backup(bool create, bool legacy = false)
    {
        bool settingUp = sync.Access == VaultAccess.Setup;
        Heading(legacy ? "Use an older recovery code" : create ? "Protect your vault backup" : "Restore your vault",
            legacy ? "Enter the recovery or device code from the older app." :
            create ? "Choose a separate backup password of at least 15 characters. Save it in your password manager. After sign-in, it opens your records if you lose all linked devices." :
            "Enter the backup password you chose for your encrypted records.");
        var password = Secret();
        var confirmation = Secret();
        body.Add(Field(L.T(legacy ? "Recovery or device code" : "Backup password"), VisibilityControls.Password(password, "vault-password")));
        if (create) body.Add(Field(L.T("Confirm backup password"), VisibilityControls.Password(confirmation, "confirm-vault-password")));
        if (settingUp) body.Add(Text(L.T("Saving your backup also encrypts the records already in your Firebase account."), 14, Muted));
        body.Add(Button(legacy || !create ? "Unlock" : settingUp ? "Save backup and continue" : "Save backup password", () => Run(async () =>
        {
            if (create && password.Text != confirmation.Text) { status.Text = L.T("Passwords do not match."); return; }
            var value = password.Text ?? "";
            bool ok = legacy ? await sync.UnlockAsync(value) : await sync.BackupAsync(value, create);
            if (ok)
            {
                password.Text = confirmation.Text = "";
                await Finish(true);
            }
            else if (settingUp && sync.Access == VaultAccess.Locked) Locked();
            else status.Text = legacy ? L.T("Could not unlock. Check the code and your connection, or request another device code.") : sync.Status;
        }), true));
        if (!create) body.Add(Button("Back", () => { Locked(); return Task.CompletedTask; }));
        Footer();
    }

    private static Entry Secret() => new() { IsPassword = true, MaxLength = 256, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };

    private void Locked()
    {
        Heading("Unlock your account", "Ask a device that already opens your records to approve this one.");
        if (transfer is { } pending)
        {
            body.Add(Card(Text(pending.Request.Name, 18, bold: true), Text(pending.Request.Fingerprint, 22, bold: true),
                Text(L.T("On your linked device, open Settings → Account → Device approvals. Check that the groups match. This request lasts ten minutes."))));
            body.Add(Button("Check approval", () => Run(async () =>
            {
                if (pending.Request.Expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                {
                    await DiscardRequest(); Locked(); status.Text = L.T("This request expired. Start again."); return;
                }
                if (await sync.ReceiveDeviceAsync(pending)) { await Finish(true); return; }
                status.Text = L.T("Waiting for approval on your linked device.");
            }), true));
            body.Add(Button("Cancel request", () => Run(async () => { await DiscardRequest(); Locked(); })));
        }
        else
        {
            body.Add(Button("Request approval", () => Run(async () =>
            {
                var request = await sync.RequestDeviceAsync(DeviceInfo.Current.Model);
                if (closed) { if (request != null) { request.Dispose(); await sync.CancelDeviceAsync(request.Request.Id); } return; }
                transfer = request;
                Locked();
                if (transfer is null)
                {
                    status.Text = L.T("Sign in with your authenticator on this device, then request approval again.");
                    body.Add(Button("Back to sign in", () => ((App)Application.Current!).SignOutAsync(Window)));
                }
            }), true));
            body.Add(Button("Use backup password", () => { Backup(create: false); return Task.CompletedTask; }));
            body.Add(Button("Use an older recovery code", () => { Backup(create: false, legacy: true); return Task.CompletedTask; }));
        }
        Footer();
    }

    private async Task Run(Func<Task> action)
    {
        if (busy || closed) return;
        busy = true; body.IsEnabled = false;
        try { await action(); }
        catch { status.Text = L.T("Could not connect. Check your internet connection and try again."); }
        finally { busy = false; body.IsEnabled = true; }
    }

    private async Task Finish(bool success)
    {
        if (closed) return;
        await DiscardRequest();
        await finish(success);
    }

    private async Task DiscardRequest()
    {
        var old = transfer;
        transfer = null;
        if (old is null) return;
        old.Dispose();
        await sync.CancelDeviceAsync(old.Request.Id);
    }

    protected override void OnAppearing() { base.OnAppearing(); closed = false; }
    protected override async void OnDisappearing()
    {
        closed = true;
        await DiscardRequest();
        base.OnDisappearing();
    }
}
