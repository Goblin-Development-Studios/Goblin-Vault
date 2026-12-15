using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class AccountPresentation
{
    internal static readonly (string Name, string Hex)[] ColorsByName = [
        ("Forest", "#17634C"), ("Ocean", "#235D9F"), ("Violet", "#6E469A"), ("Rose", "#A33964"),
        ("Amber", "#8B581B"), ("Teal", "#0F6B73"), ("Slate", "#475569"),
        ("Coral", "#AE4229"), ("Indigo", "#414AA7"), ("Olive", "#626B1C") ];
    internal static readonly (string Name, string Glyph)[] Icons = [
        ("Bank", AppIcons.Bank), ("Wallet", AppIcons.Income), ("Piggy bank", AppIcons.Savings),
        ("Investment", "\ue60c"), ("Bitcoin", "\ue05b"), ("Card", "\ue0aa"), ("Travel", "\ue1de"), ("Home", AppIcons.Home),
        ("Briefcase", "\ue062"), ("Coffee", "\ue096"), ("Coins", "\ue097"), ("Gift", "\ue0e1"),
        ("Globe", "\ue0e8"), ("Shopping cart", "\ue15c"), ("Target", "\ue180"), ("Laptop", "\ue1cd"),
        ("Bike", "\ue1d2"), ("Car", "\ue1d5"), ("Ticket", "\ue20f"), ("Education", "\ue234"),
        ("Gem", "\ue242"), ("Building", "\ue290"), ("Fuel", "\ue2af"), ("Leaf", "\ue2de"),
        ("Pizza", "\ue354"), ("Health", "\ue36e"), ("Fitness", "\ue3a1"), ("Pets", "\ue4f5") ];

    internal static AccountAppearance Default(bool main, bool investment) => main ? new("Forest", "Bank") :
        investment ? new("Violet", "Investment") : new("Ocean", "Piggy bank");

    private static AccountAppearance Available(AccountAppearance preferred, IEnumerable<string> used)
    {
        var counts = used.ToLookup(c => c);
        if (!counts.Contains(preferred.Color)) return preferred;
        var next = ColorsByName.MinBy(c => counts[c.Name].Count());
        return preferred with { Color = next.Name };
    }

    // Use profile order, never the balance-sorted chart order. Stored colours
    // always win, including two colours deliberately set to the same value.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FinanceProfile, Dictionary<Guid,AccountAppearance>> palettes = new();
    private static Dictionary<Guid,AccountAppearance> Palette(FinanceProfile profile) => palettes.GetValue(profile, p => {
        var colors = new Dictionary<Guid,AccountAppearance> { [Guid.Empty] = p.MainAccount?.Appearance ?? Default(true,false) };
        foreach (var fund in p.FundAccounts)
            if (fund.Appearance != null) colors[fund.Id] = fund.Appearance;
        foreach (var fund in p.FundAccounts.Where(a => a.Appearance == null))
            colors[fund.Id] = Available(Default(fund.Spending,fund.Investment),colors.Values.Select(a => a.Color));
        return colors;
    });

    internal static AccountAppearance Look(FinanceProfile profile, Guid? id) =>
        Palette(profile).GetValueOrDefault(id ?? Guid.Empty) ?? new("Slate","Wallet");

    internal static Dictionary<string,AccountAppearance> JoinedLooks(FinanceProfile profile, IEnumerable<SharedRoom> joined)
    {
        var styles = profile.SharedAccountStyles ?? [];
        var result = new Dictionary<string,AccountAppearance>();
        var rooms = joined.OrderBy(r => r.Link.Id,StringComparer.Ordinal).ToArray();
        foreach (var room in rooms)
            if (styles.FirstOrDefault(s => s.Id.ToString("N") == room.Link.Id) is { } saved)
                result[room.Link.Id] = saved.Appearance;
        foreach (var room in rooms.Where(r => !result.ContainsKey(r.Link.Id)))
            result[room.Link.Id] = Available(new("Teal","Wallet"),Palette(profile).Values.Concat(result.Values).Select(a => a.Color));
        return result;
    }

    internal static AccountAppearance Suggest(FinanceProfile profile, AccountAppearance preferred) =>
        Available(preferred,Palette(profile).Values.Concat(JoinedLooks(profile,Community.Current.Joined).Values).Select(a => a.Color));

    internal static bool Shared(Guid? account) => Community.Current.Owned(account)?.Link.Accepted == true;
    internal static View WithGroup(Label name, Color color, bool shared, string? id = null)
    {
        if (!shared) return name;
        var line = new Grid { ColumnDefinitions = { new(16), new(GridLength.Star) }, ColumnSpacing = 5 };
        var group = new Image { Source = AppIcons.Source(AppIcons.Group,color,16), HeightRequest = 16, WidthRequest = 16,
            VerticalOptions = LayoutOptions.Center, AutomationId = id };
        SemanticProperties.SetDescription(group,L.T("Shared account"));
        line.Add(group);
        line.Add(name,1);
        return line;
    }

    internal static Border Balance(AccountAppearance look, params View[] content)
    {
        var card = BalanceCard(content);
        var tint = Tint(look);
        card.Stroke = tint;
        card.Background = new LinearGradientBrush {
            StartPoint = new Point(0,0), EndPoint = new Point(1,1),
            GradientStops = { new GradientStop(Color.FromRgb(tint.Red*.65f,tint.Green*.65f,tint.Blue*.65f),0), new GradientStop(tint,1) }
        };
        return card;
    }

    internal static string Name(FinanceProfile profile, Guid? id) => id == null ? profile.MainAccount?.Name ?? L.T("Main bank account")
        : profile.FundAccounts.FirstOrDefault(f => f.Id == id)?.Name ?? L.T("Unknown account");

    internal static Label Names(FinanceProfile profile, IEnumerable<Guid?> accounts, string separator, int size, bool bold = false)
    {
        var heading = Text("",size,bold:bold);
        var direction = new FormattedString();
        foreach (var id in accounts)
        {
            if (direction.Spans.Count > 0) direction.Spans.Add(new Span { Text=separator, TextColor=Muted });
            direction.Spans.Add(new Span { Text=Name(profile,id), TextColor=Tint(Look(profile,id)) });
        }
        heading.FormattedText = direction;
        return heading;
    }

    internal static void ColorPicker(Picker picker, IReadOnlyList<Guid?> ids, FinanceProfile profile, bool hasAll = false)
    {
        void Update() => picker.TextColor = picker.SelectedIndex >= (hasAll ? 1 : 0) && picker.SelectedIndex < ids.Count
            ? Tint(Look(profile,ids[picker.SelectedIndex])) : Ink;
        picker.SelectedIndexChanged += (_,_) => Update();
        Update();
    }

    internal static Color Tint(AccountAppearance look) =>
        Color.FromArgb(ColorsByName.FirstOrDefault(c => c.Name == look.Color).Hex ?? ColorsByName[0].Hex);

    internal static FontImageSource Icon(AccountAppearance look) =>
        AppIcons.Source(Icons.FirstOrDefault(i => i.Name == look.Icon).Glyph ?? AppIcons.Bank, Tint(look), 23);

    // Keep a single keyboard and touch target for the whole row. The visible
    // labels can then wrap independently without squeezing the monetary value.
    internal static Grid BalanceRow(Button button, string name, decimal balance, AccountAppearance look,
        bool shared = false, string? currency = null)
    {
        var tint = Tint(look);
        button.Text = name;
        button.TextColor = Colors.Transparent;
        button.BorderWidth = 0;
        button.BackgroundColor = tint.WithAlpha(.08f);
        var amount = currency == null ? L.Money(balance) : $"{currency} {L.Number(balance)}";
        SemanticProperties.SetDescription(button, $"{name} · {amount}" + (shared ? " · " + L.T("Shared account") : ""));
        var content = new Grid { InputTransparent = true, Padding = new Thickness(12, 9), ColumnSpacing = 9,
            ColumnDefinitions = { new(24), new(GridLength.Star), new(16) } };
        var label = WithGroup(Text(name,15,tint,true),tint,shared,button.AutomationId + "-group");
        var value = Text(amount, 15, balance < 0 ? Colors.DarkRed : Ink, true);
        var detail = WithActions(label, value, 260);
        detail.RowSpacing = 2;
        content.Add(new Image { Source = Icon(look), HeightRequest = 22, WidthRequest = 22 });
        content.Add(detail, 1);
        content.Add(new Image { Source = AppIcons.Source(AppIcons.Next, tint, 16), HeightRequest = 16, WidthRequest = 16 }, 2);
        AutomationProperties.SetExcludedWithChildren(content, true);
        return new Grid { Children = { button, content } };
    }

    internal static string CategoryName(CapitalCategory category) =>
        CapitalCategory.BuiltIn.Any(c => c.Id == category.Id) ? L.T(category.Name) : category.Name;

    internal static async Task<CapitalCategory?> NameCategory(Page page, CapitalCategory? existing = null)
    {
        var text = await page.DisplayPromptAsync(L.T(existing is null ? "New account category" : "Rename account category"),
            L.T("Category name"), L.T("Save"), L.T("Cancel"), initialValue: existing?.Name ?? "", maxLength: 80);
        if (text is null) return null;
        if (CapitalCategory.BuiltIn.Any(c => string.Equals(CategoryName(c), text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            throw new ArgumentException(L.T("Use a unique name for each account category."));
        return PersonalFinances.Instance.SaveAccountCategory(existing?.Id, text);
    }
}

internal sealed class AccountAppearanceEditor
{
    private readonly Picker _color = new() { AutomationId = "account-color" };
    private string _icon;
    private bool _pickedIcon;
    private readonly Action _render;
    public View View { get; }
    public AccountAppearance Look => new(AccountPresentation.ColorsByName[_color.SelectedIndex].Name, _icon);

    public void ChangeTypeDefaults(AccountAppearance previous, AccountAppearance next)
    {
        if (Look.Color == previous.Color)
            _color.SelectedIndex = Array.FindIndex(AccountPresentation.ColorsByName, c => c.Name == next.Color);
        if (!_pickedIcon && _icon == previous.Icon) _icon = next.Icon;
        _render();
    }

    public AccountAppearanceEditor(Entry name, AccountAppearance look)
    {
        _color.ItemsSource = AccountPresentation.ColorsByName.Select(c => L.T(c.Name)).ToArray();
        _color.SelectedIndex = Math.Max(0, Array.FindIndex(AccountPresentation.ColorsByName, c => c.Name == look.Color));
        _icon = look.Icon;
        var badge = new Image { WidthRequest = 34, HeightRequest = 34 };
        var caption = Text("", 17, bold: true);
        caption.VerticalOptions = LayoutOptions.Center;
        var menu = new VerticalStackLayout { IsVisible = false, HorizontalOptions = LayoutOptions.End };
        var choose = Button("");
        choose.AutomationId = "account-icon";
        choose.WidthRequest = 48;
        choose.Padding = 8;
        choose.ImageSource = AppIcons.Source(AppIcons.Add, Green);
        var preview = new Grid { ColumnDefinitions = { new(36), new(GridLength.Star), new(48) }, ColumnSpacing = 10, Padding = 10 };
        preview.Add(badge); preview.Add(caption, 1); preview.Add(choose, 2);
        void CloseMenu()
        {
            menu.IsVisible = false;
            menu.Clear();
            choose.ImageSource = AppIcons.Source(AppIcons.Add, Green);
            _render();
            choose.Focus();
        }
        void ToggleMenu()
        {
            if (menu.IsVisible) { CloseMenu(); return; }
            menu.WidthRequest = Math.Min(420, Math.Max(1, preview.Width));
            menu.Add(IconMenu(CloseMenu));
            menu.IsVisible = true;
            choose.ImageSource = AppIcons.Source(AppIcons.Close, Green);
            SemanticProperties.SetDescription(choose, L.T("Close"));
            ToolTipProperties.SetText(choose, L.T("Close"));
        }
        _render = () => {
            if (_color.SelectedIndex < 0) return;
            badge.Source = AccountPresentation.Icon(Look);
            _color.TextColor = caption.TextColor = AccountPresentation.Tint(Look);
            preview.BackgroundColor = caption.TextColor.WithAlpha(.10f);
            caption.Text = string.IsNullOrWhiteSpace(name.Text) ? L.T("Account preview") : name.Text;
            var hint = L.T("Choose account icon") + " · " + L.T(_icon);
            SemanticProperties.SetDescription(choose, hint);
            ToolTipProperties.SetText(choose, hint);
        };
        choose.Clicked += (_, _) => ToggleMenu();
        preview.SizeChanged += (_, _) => {
            if (menu.IsVisible) menu.WidthRequest = Math.Min(420, Math.Max(1, preview.Width));
        };
        _color.SelectedIndexChanged += (_, _) => _render();
        name.TextChanged += (_, _) => _render();
        _render();
        View = Stack(Field(L.T("Account color"), _color), Field(L.T("Account icon"), Stack(preview, menu)));
    }

    private View IconMenu(Action close)
    {
        var filter = new SearchBar { Placeholder = L.T("Search icons"), AutomationId = "account-icon-search" };
        var choices = Stack();
        var list = new ScrollView { Content = choices, VerticalScrollBarVisibility = ScrollBarVisibility.Default };
        var closeButton = Button("", () => { close(); return Task.CompletedTask; });
        closeButton.AutomationId = "account-icon-close";
        closeButton.WidthRequest = 48;
        closeButton.Padding = 0;
        closeButton.ImageSource = AppIcons.Source(AppIcons.Close, Green, 19);
        SemanticProperties.SetDescription(closeButton, L.T("Close"));
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(48) }, ColumnSpacing = 8 };
        header.Add(InputSurface.Wrap(filter)); header.Add(closeButton, 1);
        void Filter()
        {
            choices.Clear();
            var tiles = new List<View>();
            foreach (var (key, glyph) in AccountPresentation.Icons)
            {
                var label = L.T(key);
                if (!label.Contains(filter.Text?.Trim() ?? "", StringComparison.CurrentCultureIgnoreCase)) continue;
                var selected = key == _icon;
                var tile = Button("", () => {
                    _icon = key;
                    _pickedIcon = true;
                    _render();
                    close();
                    return Task.CompletedTask;
                });
                tile.AutomationId = "account-icon-" + key;
                tile.ImageSource = AppIcons.Source(glyph, AccountPresentation.Tint(Look), 25);
                tile.Padding = 6;
                tile.BackgroundColor = selected ? Sage : Colors.White;
                tile.BorderColor = selected ? Green : Line;
                tile.BorderWidth = selected ? 2 : 1;
                SemanticProperties.SetDescription(tile, selected ? label + " · " + L.T("Selected") : label);
                ToolTipProperties.SetText(tile, label);
                tiles.Add(tile);
            }
            if (tiles.Count == 0) { choices.Add(Text(L.T("No matching icons."))); list.HeightRequest = 48; return; }
            var grid = Columns(48, tiles.ToArray());
            grid.RowSpacing = grid.ColumnSpacing = 6;
            choices.Add(grid);
            void SizeList()
            {
                var columns = Math.Max(1, (int)((list.Width + 6) / 54));
                var rows = (tiles.Count + columns - 1) / columns;
                list.HeightRequest = Math.Min(210, rows * 54 - 6);
            }
            SizeList();
            grid.SizeChanged += (_, _) => SizeList();
        }
        filter.TextChanged += (_, _) => Filter(); Filter();
        return Card(header, list);
    }
}
