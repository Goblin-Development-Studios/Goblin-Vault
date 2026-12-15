using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class MainBankAccountPage : VaultPage
{
    internal MainBankAccountPage(FinanceProfileStore store, Func<Task> leave, bool setup = false, Func<Task>? restore = null)
        : base(showSettings: !setup)
    {
        var bank = store.Profile.MainAccount;
        var currency = L.Currency;
        Prepare(this, L.T(setup ? "Getting started" : bank is null ? "Add main bank account" : "Edit main account"));
        var body = Body();
        body.MaximumWidthRequest = 660;
        if (setup)
        {
            AddHeading(body, L.T("Confirm your main account balance"),
                L.T("Your everyday account is ready. Enter the balance from your bank statement to track it in Capital. Home shows what you can still spend this period."));
            if (restore is not null)
                body.Add(Button("Restore my synced records", restore));
        }

        var defaultName = L.T("Main bank account");
        var accountName = bank?.Name ?? defaultName;
        for (int suffix = 2; bank is null && store.Profile.FundAccounts.Any(a => a.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase)); suffix++)
            accountName = $"{defaultName} ({suffix})";
        var name = Entry(L.T("Name"), accountName);
        var balance = Entry("0.00", bank is null ? null : L.Input(bank.OpeningBalance), true);
        balance.Keyboard = Keyboard.Text; // Opening balances can be negative.
        balance.AutomationId = "main-opening-balance";
        var date = new DatePicker { Date = bank?.OpeningDate.ToDateTime(TimeOnly.MinValue),
            MaximumDate = DateTime.Today, Format = L.Current.DateFormat, TextColor = Ink, AutomationId = "main-statement-date" };
        var timing = new Picker { ItemsSource = new[] { L.T("Start of day"), L.T("End of day") },
            SelectedIndex = bank?.IsClosingBalance == false ? 0 : 1 };
        var currencyPicker = new Picker { ItemsSource = L.Currencies, SelectedIndex = Array.IndexOf(L.Currencies, currency) };
        bool CanSetCurrency() => setup && !store.HasFinancialRecords && FinanceWorkspaceService.Instance.Transactions.Count == 0 &&
            PaymentPlanService.Instance.Book.Plans.Count + PaymentPlanService.Instance.Book.History.Count + RecurringExpenseStore.Current.Plans.Count == 0 && SavingsGoalService.Instance.Goals.Count == 0;
        if (CanSetCurrency()) body.Add(Field(L.T("Ledger currency (ISO code)"), currencyPicker));
        if (setup) body.Add(Text(accountName, 18, bold: true));
        else body.Add(Field(L.T("Name"), name));
        var openingField = Field(L.T("Bank balance"), balance);
        var foreign = setup ? null : new ForeignStatementFields(openingField, bank?.StatementCurrency);
        body.Add(foreign?.View ?? openingField);
        body.Add(Columns(245, Field(L.T("Statement balance date"), date), Field(L.T("When was this balance taken?"), timing)));
        body.Add(Text(L.T("Choose End of day if the balance already includes that day’s salary and purchases."), 14, Muted));

        AccountAppearanceEditor? appearance = null;
        if (!setup)
        {
            appearance = new(name, bank?.Appearance ?? AccountPresentation.Default(true, false));
            body.Add(appearance.View);
        }
        var error = Text("", 14);
        error.AutomationId = "main-account-error";
        error.IsVisible = false;
        body.Add(error);
        var save = Button(setup ? "Save and continue" : "Save", async () => {
            try
            {
                if (Window is null || store != PersonalFinances.Instance || currency != L.Currency || store.Profile.MainAccount != bank)
                    throw new InvalidOperationException(L.T("The main account has changed. Reopen it to edit the latest balance."));
                var original = foreign?.Read();
                decimal amount = original?.Converted ?? 0;
                if (original == null && !L.TryMoney(balance.Text, out amount))
                    throw new ArgumentException(L.T("Check the opening balance."));
                if (date.Date is not DateTime day || day.Date > DateTime.Today)
                    throw new ArgumentException(L.T("Choose the date of the bank balance you entered."));
                RegionalPreferences? openingRegion = null;
                if (currencyPicker.SelectedItem is string selected && selected != currency)
                {
                    if (!CanSetCurrency()) throw new InvalidOperationException(L.T("This ledger already contains amounts in its base currency."));
                    openingRegion = store.Profile.Region with { Currency = selected };
                }
                store.SetMainAccount(new MainBankAccount(name.Text?.Trim() ?? "", amount, DateOnly.FromDateTime(day)) {
                    IsClosingBalance = timing.SelectedIndex == 1, Appearance = appearance?.Look ?? bank?.Appearance,
                    CategoryId = bank?.CategoryId, StatementCurrency = original }, openingRegion);
                if (openingRegion != null) L.Apply(store.Profile.Region);
            }
            catch (Exception ex) { error.Text = ex.Message; error.IsVisible = true; return; }
            if (!setup) await leave();
        }, true);
        save.AutomationId = "save-main-account";
        body.Add(Actions(save, Button(setup ? "Sign out" : "Cancel", leave)));
        if (!setup && bank is not null)
            body.Add(Button("Remove main account", async () => {
                if (!await DisplayAlertAsync(L.T("Remove main account"), L.T("Your expenses and transfers will be kept. You will need to set up your main account again to continue."), L.T("Remove"), L.T("Cancel"))) return;
                if (store != PersonalFinances.Instance || store.Profile.MainAccount != bank)
                    throw new InvalidOperationException(L.T("The main account has changed. Reopen it to edit the latest balance."));
                if (Community.Current.HasSharingLink(null))
                    throw new InvalidOperationException(L.T("Stop sharing this account before deleting it."));
                store.SetMainAccount(null);
            }));
        SetSurface(Scroll(body));
    }
}
