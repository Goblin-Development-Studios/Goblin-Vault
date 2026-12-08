using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using Goblin_Vault.Views;

namespace Goblin_Vault;

// Use a fresh local vault and the real Shell navigation. No sign-in or network.
public partial class App : Application
{
    public App() => InitializeComponent();
    public Task OpenAccountAsync(Window window) => throw new NotSupportedException();
    public Task SignOutAsync(Window window) => throw new NotSupportedException();

    protected override Window CreateWindow(IActivationState? activation)
    {
        AccountData.Select("capital-ui-check-" + Guid.NewGuid().ToString("N"));
        var store = PersonalFinances.Instance;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var month = SpendingPeriod.MonthOf(today);
        var window = new Window(new ContentPage());
        var results = new List<string>();
        static T Find<T>(ContentPage page, string id) where T : View =>
            page.Content!.GetVisualTreeDescendants().OfType<T>().Single(v => v.AutomationId == id);
        async Task Check(ContentPage page, string id, decimal expected, string operation)
        {
            for (int i = 0; i < 20 && Find<Label>(page, id).Text != L.Money(expected); i++)
                await Task.Delay(50);
            var actual = Find<Label>(page, id).Text;
            results.Add($"{(actual == L.Money(expected) ? "PASS" : "FAIL")} {operation}: {actual} (expected {L.Money(expected)})");
        }
        async Task WaitFor(Func<bool> ready)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(50);
            if (!ready()) throw new TimeoutException("The expected workspace screen did not open.");
        }
        void Expect(bool condition, string description) => results.Add((condition ? "PASS " : "FAIL ") + description);
        window.Created += async (_, _) => {
            try {
                var statementCsv = $"date;description;debit;credit;currency\n2026-01-08;Dinner;100;0;{L.Currency}\n2026-01-08;TWINT;0;50;{L.Currency}\n2026-01-08;Other;0;1;XYZ";
                using var csv = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(statementCsv));
                var (statement, skipped) = await TransactionImportService.ReadStatement(csv, new ImportSourcePreset());
                Expect(statement.Select(row => row.Change).SequenceEqual(new decimal[] { -100, 50 }) && skipped == 1,
                    "bank comparison preserves debit and credit signs and excludes foreign currency rows");
                AccountWorkspace.Open(window, store, () => Task.CompletedTask);
                await WaitFor(() => window.Page is MainBankAccountPage { IsLoaded: true });
                var setup = (ContentPage)window.Page!;
                Expect(!Find<Button>(setup, "settings-menu").IsVisible && !Find<Button>(setup, "page-back").IsVisible, "setup has no navigation into the workspace");
                var submit = (IButtonController)Find<Button>(setup, "save-main-account");
                submit.SendClicked();
                Expect(window.Page == setup && store.Profile.MainAccount is null && Find<Label>(setup, "main-account-error").IsVisible, "empty balance cannot finish setup");
                Find<Entry>(setup, "main-opening-balance").Text = "0";
                submit.SendClicked();
                Expect(store.Profile.MainAccount is null && Find<Label>(setup, "main-account-error").Text == L.T("Choose the date of the bank balance you entered."), "statement date must be supplied");
                Find<DatePicker>(setup, "main-statement-date").Date = today.ToDateTime(TimeOnly.MinValue);
                submit.SendClicked();
                await WaitFor(() => window.Page is AppShell first && first.Navigation.ModalStack.LastOrDefault() is NavigationPage { RootPage: GettingStartedPage });
                var firstShell = (AppShell)window.Page!;
                Expect(store.Profile.MainAccount?.OpeningBalance == 0 && store.Profile.FundAccounts.Count == 0, "explicit zero configures exactly one default main account");
                var tour = (NavigationPage)firstShell.Navigation.ModalStack.Last();
                var startTour = Find<Button>((ContentPage)tour.CurrentPage, "guide-start");
                ((IButtonController)startTour).SendClicked();
                await WaitFor(() => tour.CurrentPage is OverviewPage { IsLoaded: true } && startTour.IsEnabled);
                Expect(Find<Button>((OverviewPage)tour.CurrentPage, "home-add-expense").IsEnabled, "first guide step highlights the actual expense action");
                ((IButtonController)Find<Button>((OverviewPage)tour.CurrentPage, "guide-next")).SendClicked();
                await WaitFor(() => tour.CurrentPage is CapitalPage { IsLoaded: true });
                Expect(Find<Button>((CapitalPage)tour.CurrentPage, "capital-main-account").Text == store.Profile.MainAccount?.Name, "second guide step opens Capital with the configured main account");
                ((IButtonController)Find<Button>((CapitalPage)tour.CurrentPage, "guide-next")).SendClicked();
                await WaitFor(() => tour.CurrentPage is OverviewPage { IsLoaded: true });
                var finish = Find<Button>((OverviewPage)tour.CurrentPage, "guide-next");
                Expect(finish.Text == L.T("Finish guide"), "third guide step ends at the spending balance");
                ((IButtonController)finish).SendClicked();
                await WaitFor(() => firstShell.Navigation.ModalStack.Count == 0);
                store.MarkGuideSeen();
                store.SetMainAccount(null);
                await WaitFor(() => window.Page is MainBankAccountPage);
                Expect(store.Profile.SeenGettingStarted, "previously seen guide cannot waive a missing statement");
                store.SetMainAccount(new("Only account", -800, today.AddDays(-1)) { IsClosingBalance = true });
                await WaitFor(() => window.Page is AppShell { IsLoaded: true });
                var shell = (AppShell)window.Page!;
                Expect(shell.Navigation.ModalStack.Count == 0, "restored main account unlocks without a second setup or tour");
                store.SaveItem(null, RecurringItemKind.Income, month, "Salary", 3850);
                var salary = store.Profile.Items.Single().Id;
                store.SetIncomeReceipt(salary, month, null, 3850, today);
                for (int i = 0; i < 40 && shell.CurrentPage is null; i++) await Task.Delay(50);
                await shell.OpenSectionAsync("capital");
                for (int i = 0; i < 40 && shell.CurrentPage is not CapitalPage; i++) await Task.Delay(50);
                var capital = shell.CurrentPage as CapitalPage ?? throw new InvalidOperationException("Capital did not open.");
                await Check(capital, "capital-total-value", 3050, "single account after salary confirmation");
                var encrypted = new TreeVault(new byte[32], "capital-ui-fixture");
                var legacy = store.Profile with { IncomeReceipts = [] };
                var tree = encrypted.Create(new JsonObject { ["v1"] = new JsonObject { ["financeProfile"] = JsonSerializer.SerializeToNode(legacy) } });
                File.WriteAllText(Path.Combine(AccountData.DirectoryPath, "finance-profile.json"),
                    encrypted.ReadFull(tree)["v1"]!["financeProfile"]!.ToJsonString());
                store.Reload();
                await Check(capital, "capital-total-value", -800, "visible Capital after restored profile reload");
                ((IButtonController)Find<Button>(capital, "capital-main-account")).SendClicked();
                await Task.Delay(400);
                var detail = (ContentPage)((NavigationPage)shell.Navigation.ModalStack.Last()).CurrentPage;
                await Check(detail, "capital-current-balance", -800, "open the only account after reload");
                store.SetIncomeReceipt(salary, month, null, 3850, today);
                await Check(detail, "capital-current-balance", 3050, "confirm salary while account is visible");
                store.SetIncomeReceipt(salary, month, store.Profile.IncomeReceipts.Single(), 3850, today);
                await Check(detail, "capital-current-balance", 3050, "confirm the same deposit again");
                await shell.Navigation.PopModalAsync();
                await Check(capital, "capital-total-value", 3050, "return to Capital after confirmation");
                store.SetIncomeReceipt(salary, month, store.Profile.IncomeReceipts.Single(), null, default);
                await Check(capital, "capital-total-value", -800, "undo salary while Capital is visible");
                var refresh = Find<Button>(capital, "capital-refresh");
                ((IButtonController)refresh).SendClicked();
                var feedback = capital.Content!.GetVisualTreeDescendants().OfType<Label>()
                    .Any(label => label.Text == L.T("Recalculated from saved balances."));
                results.Add(feedback ? "PASS manual capital refresh works for a cash-only vault" : "FAIL missing refresh feedback");
                await Check(capital, "capital-total-value", -800, "refresh preserves the only account balance");
                var savings = new FundAccount(Guid.NewGuid(), "Savings", 850, false);
                store.SaveFund(savings);
                store.SetIncomeReceipt(salary, month, null, 2200, today);
                store.SetMainAccount(null);
                await WaitFor(() => window.Page is MainBankAccountPage { IsLoaded: true });
                var returning = (ContentPage)window.Page!;
                Expect(string.IsNullOrEmpty(Find<Entry>(returning, "main-opening-balance").Text), "existing savings and salary do not prefill an invented bank balance");
                Find<Entry>(returning, "main-opening-balance").Text = "35";
                Find<DatePicker>(returning, "main-statement-date").Date = today.ToDateTime(TimeOnly.MinValue);
                ((IButtonController)Find<Button>(returning, "save-main-account")).SendClicked();
                await WaitFor(() => window.Page is AppShell { IsLoaded: true });
                var returningShell = (AppShell)window.Page!;
                await returningShell.OpenSectionAsync("capital");
                await WaitFor(() => returningShell.CurrentPage is CapitalPage);
                await Check((CapitalPage)returningShell.CurrentPage, "capital-total-value", 885, "closing statement plus existing savings counts the same-day salary only once");
                store.Reload();
                Expect(store.Profile.FundAccounts.Single() == savings && store.Profile.IncomeReceipts.Single().Amount == 2200 && store.Profile.MainAccount?.OpeningBalance == 35, "legacy savings, salary and confirmed main balance survive a reload");
            }
            catch (Exception ex) { results.Add("FAIL " + ex); }
            finally {
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "capital-checks.txt"), results);
                Quit();
            }
        };
        return window;
    }
}
