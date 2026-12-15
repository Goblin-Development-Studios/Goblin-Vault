using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

/// <summary>Shared navigation for main sections and settings; forms keep their own back stack.</summary>
public class FinancePage : VaultPage
{
    private readonly Grid _layout = new() { BackgroundColor = Canvas };
    private readonly ContentView _content = new();
    private View? _navigation, _subNavigation;
    private string? _navigationLanguage;
    private bool? _modal;
    private bool _compact;

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0 && _modal != null && _compact != CompactNavigation) Arrange();
    }

    private bool CompactNavigation => DeviceInfo.Idiom == DeviceIdiom.Phone || Width is > 0 and < 800;
    private (SectionChanges Source, long Version, Models.RegionalPreferences Region, DateTime Day)? _lastRender;
    protected virtual string? SectionRoute => null;
    internal bool IsSettingsSection => SectionRoute is null;

    private sealed class SectionChanges
    {
        private long _version;
        public long Version => Interlocked.Read(ref _version);
        public event EventHandler? Updated;
        public SectionChanges()
        {
            PersonalFinances.Instance.Changed += Changed;
            FinanceWorkspaceService.Instance.TransactionsChanged += Changed;
            SavingsGoalService.Instance.GoalsChanged += Changed;
            PaymentPlanService.Instance.Changed += Changed;
            RecurringExpenseStore.Current.Changed += Changed;
            Community.Current.StatementsChanged += Changed;
        }
        private void Changed(object? sender, EventArgs args)
        {
            Interlocked.Increment(ref _version);
            Updated?.Invoke(this, EventArgs.Empty);
        }
    }

    private static SectionChanges LedgerChanges => AccountData.Get(() => new SectionChanges());

    private static (SectionChanges, long, Models.RegionalPreferences, DateTime) CurrentState()
    {
        var changes = LedgerChanges;
        return (changes, changes.Version, L.Current, DateTime.Today);
    }

    protected void RenderIfChanged(Action render)
    {
        if (_lastRender != CurrentState()) render();
    }

    // Local edits and legacy imports can update the ledger without a cloud notification.
    // Queue one render after a batch (e.g. reloading the profile and its transactions).
    internal static void RefreshOnLedgerChanges(ContentPage page, Action render)
    {
        SectionChanges? observed = null;
        int queued = 0;
        void Changed(object? sender, EventArgs args)
        {
            if (Interlocked.Exchange(ref queued, 1) != 0) return;
            if (!page.Dispatcher.Dispatch(() => {
                Interlocked.Exchange(ref queued, 0);
                if (observed != null && ReferenceEquals(observed, LedgerChanges)) render();
            })) Interlocked.Exchange(ref queued, 0);
        }
        page.Appearing += (_, _) => {
            if (observed != null) observed.Updated -= Changed;
            observed = LedgerChanges;
            observed.Updated += Changed;
            render();
        };
        page.Disappearing += (_, _) => {
            if (observed != null) observed.Updated -= Changed;
            observed = null;
        };
    }

    protected View PageBody
    {
        get => _content.Content!;
        set
        {
            Arrange();
            _content.Content = value;
            if (SectionRoute is not null) _lastRender = CurrentState();
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Arrange();
    }

    private void Arrange()
    {
        var modal = Parent is NavigationPage;
        if (_modal == modal && _compact == CompactNavigation && (_navigationLanguage == L.Current.Language || modal)) return;
        _compact = CompactNavigation;
        SetDesktopBar(null);
        _modal = modal;
        _navigationLanguage = L.Current.Language;
        if (_navigation is not null && _navigation.Parent == _layout) _layout.Remove(_navigation);
        if (_subNavigation is not null) _layout.Remove(_subNavigation);
        _navigation = _subNavigation = null;
        _layout.RowDefinitions.Clear();
        var phone = _compact;
        if (!modal)
        {
            _navigation = CreateNavigation(phone);
            if (!phone && !IsSettingsSection) SetDesktopBar(_navigation);
            else if (!phone) AddStrip(_navigation);
            _subNavigation = SectionNavigation.Subpages(SectionRoute, phone);
            if (_subNavigation != null) AddStrip(_subNavigation);
        }
        var contentRow = _layout.RowDefinitions.Count;
        _layout.RowDefinitions.Add(new(GridLength.Star));
        Grid.SetRow(_content, contentRow);
        if (!_layout.Contains(_content)) _layout.Add(_content, 0, contentRow);
        if (phone && _navigation != null) AddStrip(_navigation);

        void AddStrip(View strip)
        {
            _layout.RowDefinitions.Add(new(GridLength.Auto));
            _layout.Add(strip, 0, _layout.RowDefinitions.Count - 1);
        }
        SetSurface(_layout);
    }

    private View CreateNavigation(bool phone)
    {
        var dark = !phone && !IsSettingsSection;
        var bar = new Grid { BackgroundColor = dark ? Pine : Colors.White, Padding = phone ? 4 : 0, ColumnSpacing = phone ? 1 : 4 };
        Button? current = null;
        foreach (var section in SectionNavigation.Sections)
        {
            var selected = section.Pages.Any(p => p.Route == SectionRoute);
            var tint = dark ? (selected ? Pine : Color.FromArgb("#DAE9E0")) : selected ? Green : Muted;
            var button = new Button {
                Text = L.T(section.Label), ImageSource = AppIcons.Source(section.Icon, tint, phone ? 20 : 18),
                ContentLayout = new Microsoft.Maui.Controls.Button.ButtonContentLayout(phone ? Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top : Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 5),
                BackgroundColor = selected ? (dark ? Sage : Color.FromArgb("#E0F1E7")) : Colors.Transparent,
                TextColor = tint, FontSize = phone ? 11 : 14,
                FontFamily = selected ? "OpenSansSemibold" : "OpenSansRegular",
                MinimumWidthRequest = 0, LineBreakMode = phone ? LineBreakMode.WordWrap : LineBreakMode.NoWrap,
                Padding = new Thickness(phone ? 0 : 13, 7), CornerRadius = 11, MinimumHeightRequest = phone ? 58 : 44,
                AutomationId = $"nav-{section.Label.ToLowerInvariant()}"
            };
            if (selected) current = button;
            SemanticProperties.SetDescription(button, L.T(section.Label));
            ToolTipProperties.SetText(button, L.T(section.Label));
            button.Clicked += async (_, _) => {
                if (Shell.Current is AppShell shell) await shell.OpenSectionAsync(section.Pages[0].Route);
            };
            var column = bar.ColumnDefinitions.Count;
            bar.ColumnDefinitions.Add(new(phone ? GridLength.Star : GridLength.Auto));
            bar.Add(button, column);
        }
        if (phone) return bar;
        var strip = new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = bar, BackgroundColor = dark ? Pine : Colors.White, VerticalOptions = LayoutOptions.Center };
        if (!dark)
        {
            strip.SizeChanged += (_, _) => bar.Padding = new Thickness(Inset(strip.Width), 4);
            return strip;
        }
        var wordmark = Text("Goblin Vault", 19, Colors.White, true);
        wordmark.VerticalOptions = LayoutOptions.Center;
        wordmark.Margin = new Thickness(0, 0, 20, 0);
        var desktop = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        desktop.Add(wordmark);
        desktop.Add(strip, 1);
        desktop.SizeChanged += (_, _) => wordmark.IsVisible = desktop.Width >= 770;
        strip.SizeChanged += (_, _) => {
            if (current is { Width: > 0 } && current.X + current.Width > strip.Width)
                _ = strip.ScrollToAsync(current, ScrollToPosition.Center, false);
        };
        return desktop;
    }
}
