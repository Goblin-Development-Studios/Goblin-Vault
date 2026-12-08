using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class DeviceRecoveryPage : ContentPage
{
    internal DeviceRecoveryPage(string email, Func<Task> verified, Func<Task> cancel)
    {
        var auth = FirebaseAuthService.Instance;
        Prepare(this, L.T("Recover sign-in"));
        var body = Body(); body.MaximumWidthRequest = 600;
        AddHeading(body, L.T("Recover sign-in"), L.T("Use a device you enabled for recovery before losing your authenticator."));
        var address = FinanceUi.Entry(L.T("Email"), email); address.Keyboard = Keyboard.Email;
        address.IsReadOnly = auth.IsSignedIn;
        var link = new Entry { IsPassword = true, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        var status = Text("");
        var form = Stack(Field(L.T("Email"), address));
        var confirm = Stack(Text(L.T("Copy the sign-in link from your email and paste it here on this device.")), Field(L.T("Email link"), link));
        confirm.IsVisible = false;
        form.Add(Button("Send recovery email", async () =>
        {
            form.IsEnabled = false;
            try
            {
                if (await auth.SendRecoveryEmailAsync(address.Text ?? ""))
                { confirm.IsVisible = true; address.IsReadOnly = true; status.Text = L.T("Check your inbox, then return here."); }
                else status.Text = auth.LastError;
            }
            finally { form.IsEnabled = true; }
        }));
        confirm.Add(Button("Verify and replace authenticator", async () =>
        {
            form.IsEnabled = false;
            try
            {
                if (await auth.RecoverOnDeviceAsync(address.Text ?? "", link.Text ?? ""))
                { link.Text = ""; await verified(); }
                else status.Text = auth.LastError;
            }
            finally { form.IsEnabled = true; }
        }, true));
        form.Add(confirm); form.Add(status); form.Add(Button("Cancel", cancel));
        body.Add(form); Content = Scroll(body);
    }
}
