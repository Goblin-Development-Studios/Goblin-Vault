using Goblin_Vault.Services;
using RoundRectangle = Microsoft.Maui.Controls.Shapes.RoundRectangle;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed partial class NotificationPanel
{
    private const int PageSize = 20;
    private readonly VaultPage owner;
    private readonly Community community = Community.Current;
    private readonly VerticalStackLayout list = new() { Spacing=0, Padding=new Thickness(12,0,12,8) };
    private readonly ScrollView feed = new();
    private readonly CheckBox all = new() { AutomationId="inbox-mark-all", Color=Green };
    private readonly Label count = Text("",12,Colors.White,true);
    private readonly Border unreadBadge = new() { BackgroundColor=Green, StrokeThickness=0,
        VerticalOptions=LayoutOptions.Center, Padding=new Thickness(10,3),
        StrokeShape=new RoundRectangle { CornerRadius=14 } };
    private readonly Entry search = Entry(L.T("Search notifications"));
    private readonly Dictionary<string,Button> filters = [];
    private string selected = "";
    private int limit = PageSize;
    private InboxMessage[]? lastMessages;
    private string? lastStatus;
    private DateOnly lastDate;
    internal bool ShowingMessage { get; set; }

    internal NotificationPanel(VaultPage owner,Action dismiss)
    {
        this.owner = owner;
        AutomationId = "inbox-popup";
        var backdrop = new BoxView { Color=Color.FromArgb("#660C1E18") };
        var outside = new TapGestureRecognizer();
        outside.Tapped += (_,_) => dismiss();
        backdrop.GestureRecognizers.Add(outside);
        Children.Add(backdrop);

        var content = new Grid { RowDefinitions={new(GridLength.Auto),new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto)} };
        content.Add(Header(dismiss));
        content.Add(Categories(),0,1);
        feed.Content = list;
        feed.AutomationId = "inbox-feed";
        content.Add(feed,0,2);
        content.Add(ReadControl(),0,3);
        var panel = new Border { Content=content, BackgroundColor=Colors.White, StrokeThickness=0,
            AutomationId="inbox-sheet", StrokeShape=new RoundRectangle { CornerRadius=22 } };
        Children.Add(panel);
        SizeChanged += (_,_) => {
            var compact = DeviceInfo.Idiom == DeviceIdiom.Phone || Width < 600;
            panel.HorizontalOptions = compact ? LayoutOptions.Center : LayoutOptions.End;
            panel.VerticalOptions = compact ? LayoutOptions.Center : LayoutOptions.Start;
            panel.Margin = compact ? 0 : new Thickness(0,Math.Min(64,Height * .1),Inset(Width),0);
            panel.WidthRequest = Math.Max(1,Math.Min(476,Width - 24));
            panel.HeightRequest = Math.Max(1,Height < 480 ? Height - 16 : compact ? Height * .75 : Math.Min(660,Height * .83));
        };
#if ANDROID
        if (MainActivity.UpdatesEnabled && Platform.CurrentActivity is MainActivity main)
        {
            Loaded += (_, _) => { main.Updates.Changed += Render; Render(); };
            Unloaded += (_, _) => main.Updates.Changed -= Render;
        }
#endif
        Render();
    }

    private Grid Header(Action dismiss)
    {
        Button Icon(string id,string label,string glyph,Action press)
        {
            var b = Button("",() => { press(); return Task.CompletedTask; });
            b.AutomationId = id;
            b.ImageSource = AppIcons.Source(glyph,Pine);
            b.WidthRequest = b.MinimumHeightRequest = 44;
            b.Padding = 6;
            b.BorderWidth = 0;
            SemanticProperties.SetDescription(b,label);
            ToolTipProperties.SetText(b,label);
            return b;
        }
        var header = new Grid { Padding=new Thickness(18,10,8,6),
            ColumnDefinitions={new(GridLength.Star),new(GridLength.Auto),new(GridLength.Auto)} };
        var title = Text(L.T("Notifications"),21,Pine,true);
        title.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetHeadingLevel(title,SemanticHeadingLevel.Level1);
        header.Add(title);
        search.IsVisible = false;
        search.AutomationId = "inbox-search";
        search.ReturnType = ReturnType.Search;
        search.ClearButtonVisibility = ClearButtonVisibility.WhileEditing;
        search.TextChanged += (_,_) => Restart();
        header.Add(search);
        var toggle = Icon("inbox-find",L.T("Search notifications"),AppIcons.Search,() => {
            title.IsVisible = search.IsVisible;
            search.IsVisible = !title.IsVisible;
            if (search.IsVisible) Dispatcher.Dispatch(() => search.Focus());
            else { search.Unfocus(); search.Text = ""; }
        });
        header.Add(toggle,1);
        header.Add(Icon("inbox-close",L.T("Close"),AppIcons.Close,dismiss),2);
        return header;
    }

    private View Categories()
    {
        var strip = new HorizontalStackLayout { Spacing=6, Padding=new Thickness(16,0,16,10) };
        foreach (var (key,caption) in new[] { ("", "All"),("invites","Invites"),("activity","Activity"),("updates","Updates") }) {
            var tab = Button(L.T(caption),() => {
                if (selected != key) { selected = key; Restart(); }
                return Task.CompletedTask;
            });
            tab.AutomationId = "inbox-filter-" + (key.Length == 0 ? "all" : key);
            tab.FontSize = 13;
            tab.BorderWidth = 0;
            tab.CornerRadius = 17;
            tab.MinimumHeightRequest = 36;
            tab.Padding = new Thickness(12,5);
            filters.Add(key,tab);
            strip.Add(tab);
        }
        return new ScrollView { Orientation=ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Never,Content=strip };
    }

    private Grid ReadControl()
    {
        var row = new Grid { ColumnDefinitions={new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto)},
            BackgroundColor=Canvas, Padding=new Thickness(10,4,18,6),MinimumHeightRequest=52 };
        var label = Text(L.T("Mark all as read"),14,Green,true);
        label.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(all,label.Text);
        all.CheckedChanged += (_,e) => {
            if (e.Value && community.Messages.Any(m=>!m.Read))
                community.Read(community.Messages.Where(m=>!m.Read).Select(m=>m.Id).ToArray());
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_,_) => { if (all.IsEnabled) all.IsChecked = true; };
        label.GestureRecognizers.Add(tap);
        row.Add(all);
        row.Add(label,1);
        unreadBadge.Content = count;
        row.Add(unreadBadge,2);
        return row;
    }

    private void Restart()
    {
        limit = PageSize;
        lastMessages = null;
        Render();
        _ = feed.ScrollToAsync(0,0,false);
    }

    private bool showingUpdate;
    internal void Render()
    {
        var messages = community.Messages;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var term = search.Text?.Trim() ?? "";
        var showUpdate = false;
#if ANDROID
        showUpdate = MainActivity.UpdatesEnabled && Platform.CurrentActivity is MainActivity main &&
            main.Updates.ShowInInbox(selected, term);
#endif
        // An idle sync must not rebuild the list or move the reader's scroll position.
        if (showUpdate == showingUpdate && lastDate == today && lastStatus == community.Status &&
            lastMessages != null && lastMessages.SequenceEqual(messages)) return;
        showingUpdate = showUpdate;
        lastDate = today;
        lastStatus = community.Status;
        lastMessages = messages;
        var unread = messages.Count(m => !m.Read);
        count.Text = L.F($"{unread} unread");
        unreadBadge.IsVisible = unread > 0;
        all.IsEnabled = unread > 0;
        all.IsChecked = messages.Length > 0 && unread == 0;
        foreach (var (key,button) in filters) {
            button.TextColor = key == selected ? Colors.White : Green;
            button.BackgroundColor = key == selected ? Pine : Canvas;
        }
        var visible = messages.Where(m => (selected.Length == 0 || m.Category == selected) &&
            (term.Length == 0 || m.Heading.Contains(term,StringComparison.CurrentCultureIgnoreCase) ||
             m.Description.Contains(term,StringComparison.CurrentCultureIgnoreCase))).ToArray();
        list.Clear();
#if ANDROID
        if (showUpdate) list.Add(AndroidUpdateCard.Create(inbox: true));
#endif
        if (lastStatus != "") list.Add(Card(Text(lastStatus,14,Muted)));
        if (!showUpdate && visible.Length == 0 && (messages.Length != 0 || lastStatus == "")) {
            var empty = Text(L.T(messages.Length == 0 ? "No notifications yet." : "No matching notifications."),15,Muted);
            empty.HorizontalTextAlignment = TextAlignment.Center;
            var blank = Stack(new Image { Source=AppIcons.Source(AppIcons.Inbox,Green,30),HeightRequest=34 },empty);
            blank.Padding = new Thickness(10,32);
            list.Add(blank);
        }
        string? previous = null;
        foreach (var m in visible.Take(limit)) {
            var time = DateTimeOffset.FromUnixTimeMilliseconds(m.At).LocalDateTime;
            var age = today.DayNumber - DateOnly.FromDateTime(time).DayNumber;
            var section = L.T(age switch { <= 0 => "Today", 1 => "Yesterday", _ => "Earlier" });
            if (previous != section) {
                var group = Text(section,15,Pine,true);
                group.Margin = new Thickness(6,8,6,2);
                SemanticProperties.SetHeadingLevel(group,SemanticHeadingLevel.Level2);
                list.Add(group);
                previous = section;
            } else list.Add(new BoxView { HeightRequest=1, Color=Line, Margin=new Thickness(56,0,8,0) });
            list.Add(Row(m,age < 2 ? time.ToString("HH:mm") : When(m)));
        }
        if (visible.Length > limit) list.Add(Button(L.T("Load more"),() => {
            limit += PageSize;
            lastMessages = null;
            Render();
            return Task.CompletedTask;
        }));
    }

    private static View Badge(InboxMessage m)
    {
        var (glyph,ink,tint) = m.Category switch {
            "invites" => (AppIcons.Invitation,Green,Sage),
            "activity" => (AppIcons.Activity,Color.FromArgb("#285985"),Color.FromArgb("#E6EFF8")),
            _ => (AppIcons.Announcement,Color.FromArgb("#865B12"),Color.FromArgb("#FFF1D5"))
        };
        var badge = new Grid { WidthRequest=38, HeightRequest=38, VerticalOptions=LayoutOptions.Start };
        badge.Add(new Border { StrokeThickness=0, BackgroundColor=tint, StrokeShape=new RoundRectangle { CornerRadius=19 },
            Content=new Image { Source=AppIcons.Source(glyph,ink,20),WidthRequest=20,HeightRequest=20 } });
        if (!m.Read) badge.Add(new Border { BackgroundColor=Color.FromArgb("#E5484D"), Stroke=Colors.White, StrokeThickness=2,
            WidthRequest=12, HeightRequest=12, StrokeShape=new RoundRectangle { CornerRadius=6 },
            VerticalOptions=LayoutOptions.Start,HorizontalOptions=LayoutOptions.End });
        return badge;
    }

    private static Border? Thumbnail(InboxMessage m)
    {
        if (m.Category != "updates" || m.Thumbnail is not { Length: > 0 and <= 5464 } data) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(data); } catch (FormatException) { return null; }
        if (bytes.Length < 3 || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[2] != 0xff) return null;
        return new Border { AutomationId="inbox-picture-" + m.Id, WidthRequest=64, HeightRequest=48,
            VerticalOptions=LayoutOptions.Center, StrokeThickness=0, BackgroundColor=Canvas,
            StrokeShape=new RoundRectangle { CornerRadius=8 },
            Content=new Image { Aspect=Aspect.AspectFill, Source=ImageSource.FromStream(() => new MemoryStream(bytes)) } };
    }

    private Grid Row(InboxMessage message,string when)
    {
        var paragraph = message.Description.ReplaceLineEndings("\n").Trim();
        int end = paragraph.IndexOf("\n\n",StringComparison.Ordinal);
        if (end >= 0) paragraph = paragraph[..end];
        var preview = string.Join(" ",paragraph.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        var heading = Text(message.Heading,15,Ink,true);
        var summary = Text(preview,14,Muted);
        summary.AutomationId = "inbox-preview-" + message.Id;
        summary.IsVisible = preview.Length > 0;
        heading.LineBreakMode = summary.LineBreakMode = LineBreakMode.TailTruncation;
        heading.MaxLines = summary.MaxLines = 2;
        var caption = Text(when,12,message.Read ? Muted : Green,!message.Read);
        caption.Margin = new Thickness(0,2,0,0);
        var copy = Stack(heading,summary,caption);
        copy.Spacing = 2;
        var details = new Grid { ColumnDefinitions={new(GridLength.Auto),new(GridLength.Star)},
            Padding=new Thickness(6,12),ColumnSpacing=11,InputTransparent=true };
        details.Add(Badge(message));
        details.Add(copy,1);
        if (Thumbnail(message) is { } image) {
            details.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            details.Add(image,2);
        }

        // Keep the whole row one keyboard- and screen-reader-accessible target.
        var hit = Button("",async () => {
            ShowingMessage = true;
            try { await Open(owner,message); }
            catch { ShowingMessage = false; throw; }
        });
        hit.AutomationId = "inbox-message-" + message.Id;
        hit.BorderWidth = 0;
        hit.Padding = 0;
        hit.BackgroundColor = Colors.Transparent;
        hit.HorizontalOptions = hit.VerticalOptions = LayoutOptions.Fill;
        hit.Pressed += (_,_) => hit.BackgroundColor = Sage;
        hit.Released += (_,_) => hit.BackgroundColor = Colors.Transparent;
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_,_) => hit.BackgroundColor = Canvas;
        pointer.PointerExited += (_,_) => hit.BackgroundColor = Colors.Transparent;
        hit.GestureRecognizers.Add(pointer);
        SemanticProperties.SetDescription(hit,(message.Read ? "" : L.T("Unread") + ". ") + message.Heading + ". " + preview + " " + when);
        AutomationProperties.SetExcludedWithChildren(details,true);
        return new Grid { Children={hit,details} };
    }
}
