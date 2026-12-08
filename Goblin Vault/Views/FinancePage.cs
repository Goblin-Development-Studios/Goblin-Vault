using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

/// <summary>Shared navigation for main sections and settings; forms keep their own back stack.</summary>
public class FinancePage : VaultPage
{
    private readonly Grid _layout = new();
    private readonly ContentView _content = new();
    private View? _navigation;
    private string? _navigationLanguage;
    private bool? _modal;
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
        if (_modal == modal && (_navigationLanguage == L.Current.Language || modal)) return;
        _modal = modal;
        _navigationLanguage = L.Current.Language;
        if (_navigation is not null) _layout.Remove(_navigation);
        _navigation = null;
        _layout.RowDefinitions.Clear();
        var phone = DeviceInfo.Idiom == DeviceIdiom.Phone;
        if (modal) _layout.RowDefinitions.Add(new(GridLength.Star));
        else
        {
            _layout.RowDefinitions.Add(new(phone ? GridLength.Star : GridLength.Auto));
            _layout.RowDefinitions.Add(new(phone ? GridLength.Auto : GridLength.Star));
            _navigation = CreateNavigation();
            _layout.Add(_navigation, 0, phone ? 1 : 0);
        }
        Grid.SetRow(_content, modal || phone ? 0 : 1);
        if (!_layout.Contains(_content)) _layout.Add(_content, 0, Grid.GetRow(_content));
        SetSurface(_layout);
    }

    private View CreateNavigation()
    {
        (string Label, string Route, string Icon)[] sections = [
            ("Home", "home", AppIcons.Home), ("Expenses", "expenses", AppIcons.Expenses),
            ("Year", "year", AppIcons.Year), ("Payments", "payments", AppIcons.Payments),
            ("Capital", "capital", AppIcons.Bank), ("Savings", "savings", AppIcons.Savings)
        ];
        var phone = DeviceInfo.Idiom == DeviceIdiom.Phone;
        if (phone) sections = [("Home", "home", AppIcons.Home), ("Activity", "expenses", AppIcons.Expenses),
            ("Plans", "payments", AppIcons.Payments), ("Capital", "capital", AppIcons.Bank)];
        var bar = new Grid { BackgroundColor = Colors.White, Padding = new Thickness(phone ? 4 : 12, 4), ColumnSpacing = 4 };
        foreach (var section in sections)
        {
            var selected = SectionRoute == section.Route || phone && (SectionRoute == "savings" && section.Route == "payments" || SectionRoute == "year" && section.Route == "expenses");
            var button = new Button {
                Text = L.T(section.Label), ImageSource = AppIcons.Source(section.Icon, selected ? Green : Muted),
                ContentLayout = new Microsoft.Maui.Controls.Button.ButtonContentLayout(phone ? Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top : Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left, 5),
                BackgroundColor = selected ? Sage : Colors.Transparent,
                TextColor = selected ? Green : Muted, FontSize = phone ? 11 : 14,
                FontFamily = selected ? "OpenSansSemibold" : "OpenSansRegular",
                MinimumWidthRequest = 0, LineBreakMode = LineBreakMode.WordWrap,
                Padding = new Thickness(phone ? 1 : 14, 8), CornerRadius = 10, MinimumHeightRequest = phone ? 60 : 48,
                AutomationId = $"nav-{section.Route}"
            };
            SemanticProperties.SetDescription(button, L.T(section.Label));
            ToolTipProperties.SetText(button, L.T(section.Label));
            button.Clicked += async (_, _) => {
                if (Shell.Current is AppShell shell) await shell.OpenSectionAsync(section.Route);
            };
            var column = bar.ColumnDefinitions.Count;
            bar.ColumnDefinitions.Add(new(phone ? GridLength.Star : GridLength.Auto));
            bar.Add(button, column);
        }
        if (phone) return bar;
        var strip = new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = bar, BackgroundColor = Colors.White };
        strip.SizeChanged += (_, _) => {
            var inset = Math.Max(0, (strip.Width - BodyWidth) / 2) + Gutter(strip.Width);
            bar.Padding = new Thickness(inset, 4, 12, 4);
        };
        return strip;
    }
}
