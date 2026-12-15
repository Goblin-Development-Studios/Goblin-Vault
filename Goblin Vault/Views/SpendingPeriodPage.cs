using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class SpendingPeriodPage : FinancePage
{
    internal Func<Task>? ContinueGuide { get; set; }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Prepare(this, L.T("Spending period"));
        var store = PersonalFinances.Instance;
        var settings = store.Profile.SpendingCycle;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var incomes = store.Profile.Items.Where(i => i.Kind == RecurringItemKind.Income &&
            (i.At(today) is { Active: true } || i.Id == settings.SalaryId)).ToArray();
        var patterns = Enum.GetValues<IncomePattern>();
        var pattern = new Picker { ItemsSource = patterns.Select(IncomeSetupPage.Choice).ToArray(),
            Title = L.T("Choose an income pattern"), AutomationId = "cycle-income",
            SelectedIndex = settings.Pattern is IncomePattern chosen ? Array.IndexOf(patterns, chosen) : -1 };
        var balance = new Switch { IsToggled = settings.IncludeMainBalance, AutomationId = "cycle-include-balance" };
        var balanceField = IncomeSetupPage.BalanceField(balance);
        var mode = new Picker { ItemsSource = new[] { L.T("Calendar month"), L.T("On a day I choose"), L.T("When I confirm my salary") },
            SelectedIndex = settings.SalaryId.HasValue ? 2 : settings.StartDay == 1 ? 0 : 1, AutomationId = "cycle-mode" };
        var salary = new Picker { ItemsSource = incomes.Select(i => i.At(today)?.Name ?? i.Revisions.Last().Name).ToArray(),
            SelectedIndex = settings.SalaryId is Guid id ? Array.FindIndex(incomes, i => i.Id == id) : incomes.Length == 1 ? 0 : -1,
            AutomationId = "cycle-salary" };
        var day = new Picker { ItemsSource = Enumerable.Range(1, 31).Select(d => d.ToString()).ToArray(), SelectedIndex = settings.StartDay - 1,
            AutomationId = "cycle-day" };
        var salaryField = Field(L.T("Salary that starts the period"), salary);
        var dayField = Field(L.T("First day of each period"), day);
        var info = Text("", 14, Muted);
        void Update()
        {
            salaryField.IsVisible = mode.SelectedIndex == 2;
            balanceField.IsVisible = mode.SelectedIndex != 2;
            dayField.IsVisible = mode.SelectedIndex == 1;
            info.IsVisible = mode.SelectedIndex == 2 && incomes.Length == 0;
            info.Text = L.T("Add your recurring salary in Settings → Income first.");
        }
        pattern.SelectedIndexChanged += (_, _) => {
            if (pattern.SelectedIndex < 0) return;
            var preset = SpendingCycleSettings.ForIncome(patterns[pattern.SelectedIndex]);
            if (preset.IncludeMainBalance) mode.SelectedIndex = 0;
            balance.IsToggled = preset.IncludeMainBalance;
        };
        mode.SelectedIndexChanged += (_, _) => Update(); Update();
        var body = Body();
        body.MaximumWidthRequest = 740;
        AddInfoHeading(body, L.T("Spending period"), L.T("Home, Expenses and Year use the same spending periods."));
        var accountingNote = L.T("A usual payday or start day on the 16th or later funds the following month. Confirmed salary periods start on the actual deposit date. Imported expenses keep their worksheet period.");
        var open = SpendingPeriod.For(store.Profile, today);
        var effective = new DatePicker { Date = open.End.AddDays(1).ToDateTime(TimeOnly.MinValue), Format = L.Current.DateFormat };
        var modeLabel = Text(L.T("Start a new period"), 13, Ink, true);
        var patternField = Field(L.T("How do you get paid?"), pattern,
            L.T("Weekly, irregular or no income starts with calendar months and your main account balance. Review the settings below. Manage existing recurring income separately in Settings → Income."));
        body.Add(Card(patternField, Stack(Info(modeLabel, L.T("Confirm your salary on Home. Its bank date starts a new period. Other deposits add income to the open period.") + "\n\n" + L.T("In shorter months the last day is used.") + "\n\n" + accountingNote), InputSurface.Wrap(mode)), dayField, salaryField, info, balanceField, Field(L.T("Apply from"), effective), Button(L.T("Save"), async () => {
            if (mode.SelectedIndex == 2 && salary.SelectedIndex < 0) throw new ArgumentException(L.T("Choose a salary for this period."));
            if (effective.Date is not DateTime start) throw new ArgumentException(L.T("Choose a start date."));
            var from = DateOnly.FromDateTime(start);
            var rule = new SpendingCycleSettings(mode.SelectedIndex == 1 ? day.SelectedIndex + 1 : 1,
                mode.SelectedIndex == 2 ? incomes[salary.SelectedIndex].Id : null) {
                    Pattern = pattern.SelectedIndex < 0 ? null : patterns[pattern.SelectedIndex],
                    IncludeMainBalance = mode.SelectedIndex != 2 && balance.IsToggled
                };
            var next = SpendingPeriod.For(store.Profile with { SpendingCycle = rule, PastCycles = [] }, from);
            if (!await DisplayAlertAsync(L.T("Change spending period?"),
                L.F($"Entries before {L.Date(from)} keep their spending period. Entries on {L.Date(from)} belong to {L.Month(next.ReportMonth)}."), L.T("Save"), L.T("Cancel"))) return;
            store.SaveSpendingCycle(rule, from);
            if (ContinueGuide != null) await ContinueGuide();
            else if (Parent is NavigationPage) await Navigation.PopAsync();
            else await ((AppShell)Shell.Current).OpenSectionAsync("home");
        }, true)));
        PageBody = Scroll(body);
    }
}
