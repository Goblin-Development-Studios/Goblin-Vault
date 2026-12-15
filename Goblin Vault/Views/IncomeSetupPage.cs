using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

// This is the last required setup screen. The interactive tour that follows is optional.
internal sealed class IncomeSetupPage : VaultPage
{
    internal static bool Required(FinanceProfileStore store) =>
        store.Profile.SpendingCycle == new SpendingCycleSettings() && store.Profile.PastCycles.Count == 0
        && GettingStartedPage.ShouldOffer();

    internal static string Choice(IncomePattern pattern) => L.T(pattern switch {
        IncomePattern.Monthly => "Monthly pay",
        IncomePattern.WeeklyOrFortnightly => "Weekly or every two weeks",
        IncomePattern.Irregular => "Irregular earnings",
        IncomePattern.Mixed => "Monthly pay plus extra earnings",
        _ => "No current income"
    });

    internal static string Hint(IncomePattern pattern) => L.T(pattern switch {
        IncomePattern.Monthly => "Add your regular pay in Settings → Income. Confirm the actual amount on Home, even if it changes each month.",
        IncomePattern.Mixed => "Confirm your monthly pay on Home. For separate jobs or bonuses, use Add money received → Earnings.",
        IncomePattern.None => "Use your main account balance to plan each month. You can record income later.",
        _ => "On Home, use Add money received → Earnings for each payment. Months with no pay need no entry."
    });

    internal static View BalanceField(Switch toggle) => Field(L.T("Include main account opening balance"), toggle,
        L.T("Start each period with the money in your main account, then add new income and deduct spending and commitments. Keep savings in a separate account. An overdraft always reduces spending money."));

    internal IncomeSetupPage(FinanceProfileStore store, Func<Task> signOut) : base(showSettings: false)
    {
        Prepare(this, L.T("Getting started"));
        var body = Body();
        body.MaximumWidthRequest = 600;
        AddHeading(body, L.T("How do you get paid?"),
            L.T("Choose one to start with calendar months. You can change this later in Settings → Spending period."));
        var choices = Stack();
        var hint = Text("", 15, Muted);
        var balance = new Switch { AutomationId = "setup-include-balance" };
        var details = Card(Stack(hint, BalanceField(balance)));
        details.IsVisible = false;
        IncomePattern? selected = null;
        var error = Text("", 14, Colors.DarkRed);
        error.IsVisible = false;
        var save = Button(L.T("Save and continue"), () => {
            try
            {
                if (selected is not IncomePattern pattern || Window is null || store != PersonalFinances.Instance || !Required(store))
                    return Task.CompletedTask;
                store.SaveSpendingCycle(SpendingCycleSettings.ForIncome(pattern) with { IncludeMainBalance = balance.IsToggled });
            }
            catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; }
            return Task.CompletedTask;
        }, true);
        save.AutomationId = "save-income-setup";
        save.IsEnabled = false;
        var options = new Dictionary<IncomePattern, Button>();
        foreach (var pattern in Enum.GetValues<IncomePattern>())
        {
            var option = Button(Choice(pattern), () => {
                selected = pattern;
                foreach (var (key, button) in options)
                {
                    button.Text = (key == pattern ? "✓  " : "") + Choice(key);
                    button.BackgroundColor = key == pattern ? Green : Colors.White;
                    button.TextColor = key == pattern ? Colors.White : Green;
                }
                balance.IsToggled = SpendingCycleSettings.ForIncome(pattern).IncludeMainBalance;
                hint.Text = Hint(pattern);
                details.IsVisible = true;
                save.IsEnabled = true;
                return Task.CompletedTask;
            });
            option.AutomationId = $"setup-income-{pattern}";
            options.Add(pattern, option);
            choices.Add(option);
        }
        body.Add(choices);
        body.Add(details);
        body.Add(error);
        body.Add(Actions(save, Button(L.T("Sign out"), signOut)));
        SetSurface(Scroll(body));
    }
}
