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
        store.SetMainAccount(new("Only account", -800, today.AddDays(-1)) { IsClosingBalance = true });
        store.SaveItem(null, RecurringItemKind.Income, month, "Salary", 3850);
        var salary = store.Profile.Items.Single().Id;
        store.SetIncomeReceipt(salary, month, null, 3850, today);
        var shell = new AppShell();
        bool started = false;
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
        shell.Appearing += async (_, _) => {
            if (started) return;
            started = true;
            try {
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
            }
            catch (Exception ex) { results.Add("FAIL " + ex); }
            finally {
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "capital-checks.txt"), results);
                Quit();
            }
        };
        return new Window(shell);
    }
}
