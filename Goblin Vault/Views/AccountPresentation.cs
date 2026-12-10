using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class AccountPresentation
{
    internal static readonly (string Name, string Hex)[] ColorsByName = [
        ("Forest", "#17634C"), ("Ocean", "#235D9F"), ("Violet", "#6E469A"), ("Rose", "#A33964"),
        ("Amber", "#8B581B"), ("Teal", "#0F6B73"), ("Slate", "#475569") ];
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

    internal static Color Tint(AccountAppearance look) =>
        Color.FromArgb(ColorsByName.FirstOrDefault(c => c.Name == look.Color).Hex ?? ColorsByName[0].Hex);

    internal static FontImageSource Icon(AccountAppearance look) =>
        AppIcons.Source(Icons.FirstOrDefault(i => i.Name == look.Icon).Glyph ?? AppIcons.Bank, Tint(look), 23);

    // Keep a single keyboard and touch target for the whole row. The visible
    // labels can then wrap independently without squeezing the monetary value.
    internal static Grid BalanceRow(Button button, string name, decimal balance, AccountAppearance look)
    {
        var tint = Tint(look);
        button.Text = name;
        button.TextColor = Colors.Transparent;
        button.BorderWidth = 0;
        button.BackgroundColor = tint.WithAlpha(.08f);
        var amount = L.Money(balance);
        SemanticProperties.SetDescription(button, $"{name} · {amount}");
        var content = new Grid { InputTransparent = true, Padding = new Thickness(12, 9), ColumnSpacing = 9,
            ColumnDefinitions = { new(24), new(GridLength.Star), new(16) } };
        var label = Text(name, 15, tint, true);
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
        choose.Clicked += (_, _) => ToggleMenu();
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
        preview.SizeChanged += (_, _) => {
            if (menu.IsVisible) menu.WidthRequest = Math.Min(420, Math.Max(1, preview.Width));
        };
        _render = () => {
            if (_color.SelectedIndex < 0) return;
            badge.Source = AccountPresentation.Icon(Look);
            preview.BackgroundColor = AccountPresentation.Tint(Look).WithAlpha(.10f);
            caption.Text = string.IsNullOrWhiteSpace(name.Text) ? L.T("Account preview") : name.Text;
            var hint = L.T("Choose account icon") + " · " + L.T(_icon);
            SemanticProperties.SetDescription(choose, hint);
            ToolTipProperties.SetText(choose, hint);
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
