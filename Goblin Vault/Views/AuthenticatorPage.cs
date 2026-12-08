using Goblin_Vault.Services;
using QRCoder;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class AuthenticatorPage : ContentPage
{
    private readonly FirebaseAuthService auth = FirebaseAuthService.Instance;
    private readonly Func<Task> done;
    private readonly string uid;
    private bool loaded;
    private readonly Func<Task>? cancel;
    internal AuthenticatorPage(Func<Task> done, Func<Task>? cancel = null, bool replace = false)
    {
        this.done = done; this.cancel = cancel; uid = auth.UserId;
        Prepare(this, L.T("Authenticator"));
        Appearing += async (_, _) =>
        {
            if (loaded) return;
            loaded = true;
            if (replace && await auth.StartEnrollmentAsync() is { } setup) Enroll(setup);
            else await Overview();
        };
    }
    internal static Entry CodeEntry() => new() { Keyboard = Keyboard.Numeric, MaxLength = 6, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
    private async Task Overview()
    {
        var info = await auth.SecurityAsync();
        if (uid != auth.UserId)
        {
            if (!auth.IsSignedIn) await ((App)Application.Current!).SignOutAsync(Window);
            return;
        }
        var body = Body(); body.MaximumWidthRequest = 600;
        body.Add(Text(L.T("Authenticator"), 26, bold: true));
        if (info is null)
        {
            body.Add(Text(auth.LastError)); body.Add(Button(L.T("Try again"), Overview));
        }
        else if (!info.Verified)
        {
            var status = Text(L.T("Verify your email address before adding an authenticator."));
            body.Add(status);
            body.Add(Button(L.T("Send verification email"), async () => {
                status.Text = await auth.VerifyEmailAsync() ? L.T("Check your inbox, then return here.") : auth.LastError;
            }, true));
            body.Add(Button(L.T("I verified my email"), Overview));
        }
        else
        {
            foreach (var factor in info.Factors)
            {
                var row = Stack(Text(factor.Display, 16, bold: true));
                if (info.Factors.Any(f => f.Id != factor.Id && !f.IsRecoveryDevice)) row.Add(Button("Remove authenticator", async () =>
                {
                    if (!await DisplayAlertAsync(L.T("Remove authenticator"), factor.Display, L.T("Remove"), L.T("Cancel"))) return;
                    if (await auth.RemoveFactorAsync(factor.Id))
                    {
                        if (auth.IsSignedIn) await Overview();
                        else await ((App)Application.Current!).SignOutAsync(Window);
                    }
                    else await DisplayAlertAsync(L.T("Authenticator"), auth.LastError, L.T("OK"));
                }));
                body.Add(Card(row));
            }
            body.Add(Text(L.T(info.Factors.Count == 0 ? "Verify new sign-ins with Google Authenticator or another authenticator app." :
                "A second authenticator can help you sign in if you lose your phone.")));
            var status = Text("");
            body.Add(Button(L.T(info.Factors.Count == 0 ? "Set up authenticator" : "Add another authenticator"), async () => {
                var setup = await auth.StartEnrollmentAsync();
                if (setup is null) status.Text = auth.LastError;
                else if (uid == auth.UserId) Enroll(setup);
            }, true));
            if (info.Factors.Count > 0 && AccountSync.Current?.Access == VaultAccess.Ready)
            {
                if (await auth.IsRecoveryDeviceAsync(info))
                {
                    body.Add(Button("Recover sign-in", async () =>
                    {
                        var page = new DeviceRecoveryPage(auth.Email, async () =>
                        {
                            await Navigation.PopModalAsync();
                            if (await auth.StartEnrollmentAsync() is { } setup) Enroll(setup);
                            else status.Text = auth.LastError;
                        }, () => Navigation.PopModalAsync());
                        await Navigation.PushModalAsync(page);
                    }));
                }
                else body.Add(Button("Enable recovery on this device", async () =>
                {
                    if (!await DisplayAlertAsync(L.T("Enable recovery on this device"),
                        L.T("If you lose your authenticator, this device and a fresh link sent to your verified email can restore sign-in. Use a device only you control."),
                        L.T("Enable"), L.T("Cancel"))) return;
                    if (await auth.TrustForRecoveryAsync(DeviceInfo.Current.Model)) await Overview();
                    else status.Text = auth.LastError;
                }));
            }
            body.Add(status);
        }
        body.Add(cancel is null ? Button("Done", done) : Button("Back to sign in", cancel));
        Content = Scroll(body);
    }
    private void Enroll(FirebaseAuthService.Enrollment setup)
    {
        var body = Body(); body.MaximumWidthRequest = 600;
        body.Add(Text(L.T("Add an authenticator"), 26, bold: true));
        body.Add(Text(L.T("Scan this QR code in your authenticator, or open it on this phone.")));
        using var qr = QRCodeGenerator.GenerateQrCode(setup.Uri, QRCodeGenerator.ECCLevel.M);
        using var image = new PngByteQRCode(qr);
        var png = image.GetGraphic(6);
        body.Add(new Image { Source = ImageSource.FromStream(() => new MemoryStream(png)), WidthRequest = 220, HeightRequest = 220 });
        var status = Text("");
#if ANDROID
        body.Add(Button(L.T("Open authenticator"), async () => {
            try { await Launcher.Default.OpenAsync(new Uri(setup.Uri)); }
            catch { status.Text = L.T("Open your authenticator and scan the QR code or use the setup key."); }
        }));
#endif
        body.Add(Button(L.T("Copy setup key"), async () => { status.Text = await VaultCodeClipboard.CopyAsync(setup.Secret)
            ? L.T("Setup key copied.") : L.T("Use the QR code to set up your authenticator."); }));
        var name = FinanceUi.Entry("", L.T("Authenticator"));
        var otp = CodeEntry();
        body.Add(Field(L.T("Authenticator name"), name)); body.Add(Field(L.T("Six-digit code"), otp));
        body.Add(Button(L.T("Verify"), async () => {
            if (await auth.FinishEnrollmentAsync(setup, otp.Text?.Trim() ?? "", string.IsNullOrWhiteSpace(name.Text) ? L.T("Authenticator") : name.Text.Trim()))
            { otp.Text = ""; await done(); }
            else status.Text = auth.LastError;
        }, true));
        body.Add(status); body.Add(Button(L.T("Cancel"), Overview)); Content = Scroll(body);
    }
}
