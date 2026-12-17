using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed partial class NotificationPanel : Grid
{
    private static string When(InboxMessage message)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(message.At).LocalDateTime;
        var date = L.Date(DateOnly.FromDateTime(time));
        return message.IsReleaseNote ? date : date + "  ·  " + time.ToString("HH:mm");
    }

    internal static async Task Open(VaultPage owner,InboxMessage message)
    {
        var inbox = Community.Current;
        var page = new VaultPage { Title=L.T("Notifications") };
        var body = Body();
        body.MaximumWidthRequest = 780;
        var byline = new Grid { ColumnDefinitions={new(GridLength.Auto),new(GridLength.Star)}, ColumnSpacing=12 };
        byline.Add(Badge(message with { Read=true }));
        var meta = Stack(Text(Community.CategoryTitle(message.Category),14,Green,true),Text(When(message),13,Muted));
        meta.Spacing = 1;
        byline.Add(meta,1);
        body.Add(byline);
        var title = Text(message.Heading,25,Pine,true);
        SemanticProperties.SetHeadingLevel(title,SemanticHeadingLevel.Level2);
        body.Add(title);
        if (!string.IsNullOrWhiteSpace(message.Description)) {
            var copy = Text(message.Description,16);
            copy.AutomationId = "notification-full-text";
            copy.LineHeight = 1.3;
            body.Add(copy);
        }
        if (message.Sender is { } sender)
        {
            var code = Text(SharingCrypto.Format(sender),15,Green,true);
            code.LineBreakMode = LineBreakMode.CharacterWrap;
            body.Add(Card(Text(L.T("Vault ID"),14,Muted),code));
        }
        var context = Stack();
        body.Add(context);
        void ActionsForMessage()
        {
            context.Clear();
            var link = inbox.Links.FirstOrDefault(l => l.Id == message.Room);
            if (message.Kind == "invited" && link is { Owner:false, Accepted:false } && link.Invite == message.Id)
            {
                context.Add(Text(L.T("Accept to share this account’s balance and history. Both of you can add, change or delete entries."),16));
                async Task Respond(bool accept)
                {
                    await inbox.Answer(message,accept);
                    ActionsForMessage();
                }
                context.Add(ActionGrid(Button(L.T("Decline"),() => Respond(false)),Button(L.T("Accept"),() => Respond(true),true)));
            }
            else if (message.Room is { } id && inbox.Rooms.TryGetValue(id,out var room) && room.Link.Accepted)
                context.Add(Button(L.T("Open shared account"),() => SharingView.Open(page,null,id),true));
            else if (message.Room != null)
                context.Add(Text(L.T("This invitation or connection is no longer active."),15,Muted));
        }
        ActionsForMessage();
        page.SetSurface(Scroll(body));
        await owner.Navigation.PushModalAsync(new NavigationPage(page));
        if (!message.Read) inbox.Read(message.Id);
        if (message.Pictures == 0) return;
        var pictures = Stack();
        body.Add(pictures);
        async Task Load()
        {
            pictures.Clear();
            try {
                var images = await inbox.Pictures(message.Id);
                foreach (var bytes in images)
                    pictures.Add(new Image { AutomationId="notification-image-" + pictures.Count,
                        Source=ImageSource.FromStream(() => new MemoryStream(bytes)), Aspect=Aspect.AspectFit, MaximumHeightRequest=760 });
            } catch { pictures.Add(Button(L.T("Retry loading pictures"),Load)); }
        }
        await Load();
    }
}

public sealed class NotificationSettingsPage : FinancePage
{
    private readonly Community community = Community.Current;
    private readonly Label status = Text("",14,Muted);
    private readonly Dictionary<string,Switch> toggles = [];
    private bool updating;

    public NotificationSettingsPage()
    {
        Prepare(this,L.T("Notifications"));
        var body = Body();
        body.MaximumWidthRequest = 760;
        var choices = Stack(Info(Text(L.T(Community.AlertHeading),19,bold:true),
            L.T("Turn off any alert here. Every message still arrives in the bell, and your other devices keep their own settings.")));
#if WINDOWS
        if (!DesktopAlerts.RemoteConfigured)
            choices.Add(Text(L.T("Windows shows alerts when the inbox syncs while Goblin Vault is running. Open the bell to catch up after closing the app."),14,Muted));
#endif
        foreach (var kind in Community.Categories)
        {
            var name = Community.CategoryTitle(kind);
            var toggle = new Switch { AutomationId="push-" + kind, OnColor=Green };
            toggles[kind] = toggle;
            SemanticProperties.SetDescription(toggle,name);
            var label = Text(name,16); label.VerticalOptions = LayoutOptions.Center;
            var row = new Grid { ColumnDefinitions={new(GridLength.Star),new(GridLength.Auto)}, ColumnSpacing=10, MinimumHeightRequest=48 };
            row.Add(label); row.Add(toggle,1);
            choices.Add(row);
            toggle.Toggled += async (_,e) => {
                if (updating) return;
                toggle.IsEnabled = false;
                try { await community.SetEnabled(kind,e.Value); }
                catch { status.Text = L.T("Push settings are waiting to sync."); }
                finally { toggle.IsEnabled = true; Update(null,EventArgs.Empty); }
            };
        }
        body.Add(Card(choices));
        body.Add(status);
        PageBody = Scroll(body);
    }
    protected override void OnAppearing()
    {
        base.OnAppearing();
        community.Changed += Update;
        Update(null,EventArgs.Empty);
        _ = community.RefreshAsync();
    }
    protected override void OnDisappearing()
    {
        community.Changed -= Update;
        base.OnDisappearing();
    }
    private void Update(object? sender,EventArgs e)
    {
        updating = true;
        foreach (var (kind,toggle) in toggles) toggle.IsToggled = community.Enabled(kind);
        updating = false;
        status.Text = community.Status != "" ? community.Status : community.PushStatus;
    }
}
