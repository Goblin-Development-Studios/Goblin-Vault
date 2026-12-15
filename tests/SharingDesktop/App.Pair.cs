using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Goblin_Vault.Views;
using Microsoft.Windows.AppNotifications;
using System.Xml.Linq;
using static Goblin_Vault.DesktopPair;

namespace Goblin_Vault;

public partial class App : Application
{
    private static bool TestAlert => Environment.GetEnvironmentVariable("GV_PAIR_DESKTOP_ALERT") == "1" &&
        Env("MODE") == "check" && Environment.GetEnvironmentVariable("GV_PAIR_SCOPE") != "live" && DesktopPair.Name == "Bob";
    public App() => InitializeComponent();
    public Task OpenAccountAsync(Window window) => Task.CompletedTask;
    public Task SignOutAsync(Window window) { CloseWindow(window); return Task.CompletedTask; }

    protected override Window CreateWindow(IActivationState? activation)
    {
        // Keep unrelated web features offline in this process. Only the loopback
        // sharing transport bypasses the proxy.
        HttpClient.DefaultProxy = new System.Net.WebProxy("http://127.0.0.1:1");
        var window = new Window(new ContentPage { Content = new ActivityIndicator { IsRunning = true } })
            { Title = $"Goblin Vault   ·   {DesktopPair.Name}   ·   Local test" };
        window.Created += async (_,_) => {
            try { await Run(window); }
            catch (Exception e) {
                Record("error",e.ToString());
                window.Page = new ContentPage { Content = new Label { Text = "Test setup failed. " + e.Message, Margin = 25 } };
                if (Env("MODE") == "check") CloseWindow(window);
            }
        };
        return window;
    }

    private static async Task Until(Func<bool> test, string step, Community? community = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (!test()) {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException(step + " " + community?.Status);
            await Task.Delay(community == null ? 150 : 1000);
            if (community != null) await community.RefreshAsync();
        }
    }

    private async Task Run(Window window)
    {
        var owner = DesktopPair.Name == "Alice";
        var check = Env("MODE") == "check";
        if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window native) {
            var app = native.AppWindow;
            var screen = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(app.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
            var half = screen.Width / 2;
            app.MoveAndResize(new Windows.Graphics.RectInt32(screen.X + (owner ? 0 : half),screen.Y,half,screen.Height));
            native.Title = window.Title;
            if (check) app.Hide();
        }
        var auth = FirebaseAuthService.Instance;
        auth.UseSyntheticSession();
        AccountData.Select(auth.UserId);
        if (!AccountData.DirectoryPath.StartsWith(Folder + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Test storage must be isolated.");
        var store = PersonalFinances.Instance;
        store.SetMainAccount(new MainBankAccount(owner ? "Alice · Household" : "Bob · Personal",
            owner ? 1000m : 200m,DateOnly.FromDateTime(DateTime.Today).AddDays(-1)));
        store.SaveSpendingCycle(SpendingCycleSettings.ForIncome(IncomePattern.None));
        store.MarkGuideSeen();
        var sync = await AccountSync.LocalVault();
        AccountWorkspace.Open(window,store,() => SignOutAsync(window));
        await Until(() => window.Page is AppShell { CurrentPage: VaultPage { IsLoaded:true } },"Opening Home");
        var home = (VaultPage)((AppShell)window.Page!).CurrentPage;
        var community = Community.Current;
        Record("pc",community.ApprovalCode());
        await Until(() => File.Exists(Path.Combine(Env("RUN"),"approved")),"PC approval");
        community.Start(sync);
        window.Destroying += (_,_) => community.Stop();
        await Until(() => community.Code.Length > 0 || community.Status.Length > 0 &&
            community.Status != L.T("Connecting your account…"),"Signing in");
        if (community.Code.Length == 0) throw new InvalidOperationException(community.Status);
        if (TestAlert)
        {
            if (DesktopAlerts.RemoteConfigured || DesktopAlerts.Error() is { })
                throw new InvalidOperationException("This check requires local Windows notifications. " + DesktopAlerts.Error());
            await community.SetEnabled("updates",true);
            await community.SetEnabled("invites",true);
            if ((await Alerts()).Length != 0) throw new InvalidDataException("Replayed an old update");
        }
        Record("id",community.Code);
        if (owner) {
            await Until(() => File.Exists(Result("id","Bob")),"Waiting for Bob");
            await community.Invite(null,File.ReadAllText(Result("id","Bob")));
        } else {
            await Until(() => community.Messages.Any(m=>m.Kind=="invited"),"Waiting for invitation",community);
        }

        if (check) {
            // Only the emulator seeds a public announcement. Never publish one during a live check.
            if (!owner && Environment.GetEnvironmentVariable("GV_PAIR_SCOPE") != "live") {
                var post = community.Messages.Single(m=>m.Kind=="update");
                if (post.Thumbnail is not { Length: > 0 and <= 5464 } || post.Pictures != 1)
                    throw new InvalidDataException("Missing thumbnail or picture count");
                await NotificationPanel.Open(home,post);
                var page = (ContentPage)((NavigationPage)home.Navigation.ModalStack.Last()).CurrentPage;
                var picture = page.Content!.GetVisualTreeDescendants().OfType<Image>()
                    .Single(i=>i.AutomationId=="notification-image-0");
                await Until(()=>picture.Height > 0 && !picture.IsLoading,"Opening the full update picture");
                await home.Navigation.PopModalAsync(false);
            }
            await Exercise(community,owner,home);
            Record("passed");
            CloseWindow(window);
            return;
        }
        if (owner) await SharingView.Open(home,null);
        else {
            var bell = home.Content!.GetVisualTreeDescendants().OfType<Button>().Single(v=>v.AutomationId=="inbox-bell");
            ((IButtonController)bell).SendClicked();
        }
        Record("ready");
        var timer = Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(5);
        bool refreshing = false;
        timer.Tick += async (_,_) => {
            if (refreshing) return;
            refreshing = true;
            try { sync.SaveLocalBaseline(); await community.RefreshAsync(); }
            finally { refreshing = false; }
        };
        window.Destroying += (_,_) => timer.Stop();
        timer.Start();
    }

    private static async Task<AppNotification[]> Alerts() =>
        (await AppNotificationManager.Default.GetAllAsync()).Where(a => a.Group == "gv-inbox").ToArray();

    private static async Task CheckAlert(Community c, VaultPage home, InboxMessage invite)
    {
        for (var i=0; i<30 && (await Alerts()).Length==0; i++) await Task.Delay(100);
        var alert = (await Alerts()).Single();
        var xml = XElement.Parse(alert.Payload);
        var launch = xml.Attribute("launch")?.Value;
        if (launch != "inbox=" + invite.Id || !xml.Value.Contains(Community.CategoryTitle("invites")) ||
            alert.Payload.Contains(invite.Sender!) || alert.Payload.Contains(invite.Room!))
            throw new InvalidDataException("Invalid or unredacted Windows notification");
        await DesktopAlerts.ClearAsync();
        await c.RefreshAsync();
        if ((await Alerts()).Length != 0) throw new InvalidDataException("Repeated Windows notification");
        DesktopAlerts.Activate(launch);
        await Until(() => home.Navigation.ModalStack.LastOrDefault() is NavigationPage &&
            c.Messages.Any(m=>m.Id==invite.Id && m.Read),"Desktop notification click");
        var page = (ContentPage)((NavigationPage)home.Navigation.ModalStack.Last()).CurrentPage;
        if (page.Content!.GetVisualTreeDescendants().OfType<Label>().All(l => l.Text != invite.Description))
            throw new InvalidDataException("Desktop notification opened another message");
        await home.Navigation.PopModalAsync(false);
        await c.SetEnabled("invites",false);
    }

    private static async Task Exercise(Community c,bool owner,VaultPage home)
    {
        var date = DateOnly.FromDateTime(DateTime.Today);
        var peer = owner ? "Bob" : "Alice";
        Task Wait(string marker) => Until(() => File.Exists(Result(marker,peer)),marker);
        SharedRoom Room() => owner ? c.Owned(null)! : c.Joined.Single();
        void Expect(bool ok,string message) { if (!ok) throw new InvalidDataException(message); }
        string Row() => "a" + Guid.NewGuid().ToString("N");
        if (owner) {
            await Wait("declined");
            await c.RefreshAsync();
            Expect(c.Messages.Any(m=>m.Kind=="declined") && Room().Link.Other == null,"Decline receipt");
            await c.Invite(null,File.ReadAllText(Result("id",peer)));
            Record("reinvited");
            await Wait("offline");
            await c.RefreshAsync();
            Expect(Room().Link.Accepted && c.Messages.Any(m=>m.Kind=="accepted"),"Acceptance receipt");
            await c.Edit(Room(),Row(),new(date,"Household groceries",-50m));
            Expect(Room().Statement.Balance == 950m,"Owner entry");
            Record("groceries");
            await Wait("utilities");
            await c.RefreshAsync();
        } else {
            var invite = c.Messages.Single(m=>m.Kind=="invited");
            Expect(!c.Joined.Any() && !invite.Read && c.Links.Single().Wrapped == null,"Pending access");
            if (TestAlert) await CheckAlert(c,home,invite);
            else c.Read(invite.Id);
            await c.RefreshAsync();
            Expect(c.Messages.Single(m=>m.Id==invite.Id).Read && !c.Joined.Any(),"Read without acceptance");
            await c.Answer(invite,false);
            Expect(!c.Joined.Any() && !c.Links.Any(),"Decline");
            Record("declined");
            await Wait("reinvited");
            await c.RefreshAsync();
            var next = c.Messages.Single(m=>m.Kind=="invited" && m.Id!=invite.Id);
            Expect(!next.Read && c.Messages.Single(m=>m.Id==invite.Id).Read,"New invite has its own read state");
            if (TestAlert)
            {
                Expect((await Alerts()).Length == 0,"Muted invitation triggered a Windows alert");
                await c.SetEnabled("updates",false);
                Record("desktop-alert");
            }
            await c.Answer(next,true);
            Expect(Room().Statement.Balance == 1000m && Room().Statement.Name == "Alice · Household","Opening balance");
            DesktopPair.Offline = true;
            try {
                try {
                    await c.Edit(Room(),Row(),new(date,"Offline attempt",-99m));
                    throw new InvalidDataException("Offline write reported success");
                } catch (HttpRequestException) { }
                Record("offline");
                await Wait("groceries");
                await c.RefreshAsync();
                Expect(Room().Statement.Balance == 1000m && c.Status.Length > 0,"Offline cache");
            } finally { DesktopPair.Offline = false; }
            await c.RefreshAsync();
            Expect(Room().Statement.Balance == 950m && c.Messages.Any(m=>m.Kind=="changed"),"Reconnection");
            var fetches = DesktopPair.FetchCount;
            await c.Edit(Room(),Row(),new(date,"Utilities",-20m));
            Expect(fetches > 0 && DesktopPair.FetchCount == fetches && Room().Statement.Balance == 930m,
                "A confirmed edit does not download the statement again");
            Record("utilities");
        }
        var initial = Room();
        Expect(initial.Statement.Balance == 930m && initial.Statement.Entries.Count == 2,"Both see CHF 930");
        Expect(c.Rooms.Count == 1 && c.Owned(null) == (owner ? initial : null),"Private account isolation");
        Record("balance",initial.Link.Version.ToString());
        await Wait("balance");
        Expect(File.ReadAllText(Result("balance",peer)) == initial.Link.Version.ToString(),"Same version");
        var id = Row();
        var row = new SharedEntry(date,owner ? "Soap" : "Sponge",owner ? -1m : -2m);
        var conflict = false;
        try { await c.Edit(initial,id,row); }
        catch (InvalidOperationException e) when (e.Message == L.T("This account changed. Reopen it before saving.")) { conflict = true; }
        Record("race",conflict ? "rejected" : "saved");
        await Wait("race");
        Expect(File.ReadAllText(Result("race",peer)) == (conflict ? "saved" : "rejected"),"One stale write");
        Expect(Room().Statement.Entries.Count == 3,"Concurrent write did not overwrite the winner");
        if (conflict) await c.Edit(Room(),id,row);
        Record("retry");
        await Wait("retry");
        await c.RefreshAsync();
        Expect(Room().Statement.Balance == 927m && Room().Statement.Entries.Count == 4,"Retry kept both entries");
        Record("merged");
        await Wait("merged");
        if (owner) {
            await Wait("adjusted");
            await c.RefreshAsync();
            Expect(Room().Statement.Balance==932m,"Guest can adjust owner entry");
            await c.Edit(Room(),Room().Statement.Entries.Single(x=>x.Value.Name=="Utilities").Key,null);
            Record("removedRow");
            await Wait("deleted");
            await c.StopSharing(Room().Link);
            Expect(Room().Statement.Balance == 952m && Room().Link.Other==null,"Owner keeps edits");
            Record("revoked");
        } else {
            await c.Edit(Room(),Room().Statement.Entries.Single(x=>x.Value.Name=="Household groceries").Key,
                new(date,"Discounted groceries",-45m));
            Record("adjusted");
            await Wait("removedRow");
            await c.RefreshAsync();
            var before = Room();
            Expect(before.Statement.Balance == 952m && before.Statement.Entries.Count==3,"Owner can delete guest entry");
            Record("deleted");
            await Wait("revoked");
            await c.RefreshAsync();
            Expect(!c.Joined.Any() && !c.Rooms.Any() && c.Messages.Any(m=>m.Kind=="removed"),"Revoke clears guest view");
            try {
                await c.Edit(before,Row(),new(date,"After removal",-10m));
                throw new InvalidDataException("Edit after revocation");
            } catch (InvalidOperationException e) when (e.Message == L.T("You no longer have access.")) { }
            Expect(Community.Source(null)?.Balance==200m,"Private balance intact");
        }
    }
}
