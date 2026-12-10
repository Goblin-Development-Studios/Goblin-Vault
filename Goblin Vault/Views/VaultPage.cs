using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

// The header lives in the page grid so Shell and modal navigation give it the same width.
public class VaultPage : ContentPage
{
    private readonly ContentView _surface = new();
    private readonly Button _back;
    private readonly Grid _header;
    private readonly Button _settings;
    private readonly Image _brand;
    private readonly Label _title;
    private View? _desktopBar;

    public VaultPage() : this(true) { }

    protected VaultPage(bool showSettings)
    {
        Shell.SetNavBarIsVisible(this, false);
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.All;
        BackgroundColor = Canvas;
        _back = HeaderButton(AppIcons.Previous, "Back", "page-back");
        _back.IsVisible = false;
        _back.Clicked += async (_, _) => {
            _back.IsEnabled = false;
            try {
                if (Parent is NavigationPage modal)
                {
                    if (modal.Navigation.NavigationStack.Count > 1) await modal.PopAsync();
                    else await Navigation.PopModalAsync();
                }
                else if (Shell.Current is AppShell shell) await shell.GoToAsync("..");
            }
            finally { _back.IsEnabled = true; }
        };
        _brand = new Image { Source = "goblin_vault_logo.png", Aspect = Aspect.AspectFit,
            HeightRequest = 42, WidthRequest = 42, InputTransparent = true };
        AutomationProperties.SetIsInAccessibleTree(_brand, false);
        var leading = new Grid { WidthRequest = 44, Children = { _brand, _back } };
        var title = _title = Text("", 20, Colors.White, true);
        title.AutomationId = "page-title";
        title.SetBinding(Label.TextProperty, new Binding(nameof(Title), source: this));
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        _settings = HeaderButton(AppIcons.Settings, "Settings", "settings-menu");
        _settings.IsVisible = showSettings && this is not (SettingsDirectoryPage or GettingStartedPage);
#if WINDOWS
        _settings.Clicked += (_, _) => SettingsDirectoryPage.Open(this, _settings);
#else
        _settings.Clicked += async (_, _) => {
            _settings.IsEnabled = false;
            try { await SettingsDirectoryPage.Open(this); }
            catch (Exception ex) { await DisplayAlertAsync(L.T("Could not complete this"), ex.Message, L.T("OK")); }
            finally { _settings.IsEnabled = true; }
        };
#endif
        _header = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            BackgroundColor = Pine, Padding = new Thickness(16, 6), MinimumHeightRequest = 60, ColumnSpacing = 10 };
        _header.Add(leading); _header.Add(title, 1); _header.Add(_settings, 2);
        _header.SizeChanged += (_, _) => {
            if (_header.Width <= 0) return;
            _header.Padding = new Thickness(Inset(_header.Width), 6);
        };
        var grid = new Grid { RowDefinitions = { new(GridLength.Auto), new(1), new(GridLength.Star) } };
        grid.Add(_header);
        grid.Add(new BoxView { Color = Brass }, 0, 1);
        grid.Add(_surface, 0, 2);
        Content = grid;
    }

    private static Button HeaderButton(string glyph, string label, string id)
    {
        var button = new Button { AutomationId = id, WidthRequest = 44, HeightRequest = 44,
            MinimumWidthRequest = 44, MinimumHeightRequest = 44, Padding = 10, CornerRadius = 11,
            BackgroundColor = Color.FromArgb("#284B3E"), BorderColor = Color.FromArgb("#537062"), BorderWidth = 1,
            ImageSource = AppIcons.Source(glyph, Brass, 22) };
        SemanticProperties.SetDescription(button, L.T(label));
        ToolTipProperties.SetText(button, L.T(label));
        return button;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _back.IsVisible = Parent is NavigationPage || this is FinancePage { IsSettingsSection: true };
        _brand.IsVisible = !_back.IsVisible;
        SemanticProperties.SetDescription(_back, L.T("Back"));
        ToolTipProperties.SetText(_back, L.T("Back"));
        SemanticProperties.SetDescription(_settings, L.T("Settings"));
        ToolTipProperties.SetText(_settings, L.T("Settings"));
    }

    private Button? _info;
    internal void SetPageInfo(string explanation)
    {
        if (_info != null) _header.Remove(_info);
        else { _header.ColumnDefinitions.Add(new(GridLength.Auto)); Grid.SetColumn(_settings, 3); }
        _info = InfoSheet.Trigger(Title, explanation, Brass);
        _header.Add(_info, 2);
    }

    protected void SetDesktopBar(View? bar)
    {
        if (_desktopBar != null) _header.Remove(_desktopBar);
        _desktopBar = bar;
        _title.IsVisible = bar == null;
        if (bar != null) _header.Add(bar, 1);
    }

    internal void SetSurface(View view)
    {
        if (!ReferenceEquals(view, _surface.Content)) _surface.Content = view;
    }
}
