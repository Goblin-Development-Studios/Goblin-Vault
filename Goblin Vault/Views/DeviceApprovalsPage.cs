using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class DeviceApprovalsPage : ContentPage
{
    private readonly AccountSync sync;
    private readonly VerticalStackLayout requests = Stack();
    private readonly Label status = Text("");
    public DeviceApprovalsPage(AccountSync sync)
    {
        this.sync = sync;
        Prepare(this, L.T("Device approvals"));
        var body = Body(); body.MaximumWidthRequest = 600;
        AddHeading(body, L.T("Device approvals"), L.T("Approve a request only when both screens show the same groups."));
        body.Add(requests); body.Add(status);
        body.Add(Button("Refresh", Refresh)); body.Add(Button("Done", () => Navigation.PopModalAsync()));
        Content = Scroll(body);
        Appearing += async (_, _) => await Refresh();
    }

    private async Task Refresh()
    {
        requests.Clear();
        try
        {
            var pending = await sync.PendingDevicesAsync();
            requests.Clear();
            status.Text = pending.Count == 0 ? L.T("No devices are waiting for approval.") : "";
            foreach (var request in pending)
                requests.Add(Card(Text(request.Name, 18, bold: true), Text(request.Fingerprint, 22, bold: true),
                    Button("Approve device", async () =>
                    {
                        if (!await DisplayAlertAsync(L.T("Approve device"), request.Name + "\n" + request.Fingerprint +
                            "\n\n" + L.T("Give this device access to your encrypted records?"), L.T("Approve"), L.T("Cancel"))) return;
                        try
                        {
                            bool ok = await sync.ApproveDeviceAsync(request);
                            await Refresh();
                            status.Text = L.T(ok ? "Device approved. Return to the new device and check approval." : "Could not approve. Refresh and try again.");
                        }
                        catch { status.Text = L.T("Could not approve. Refresh and try again."); }
                    }, true)));
        }
        catch { status.Text = L.T("Could not load device requests. Check your connection and try again."); }
    }
}
