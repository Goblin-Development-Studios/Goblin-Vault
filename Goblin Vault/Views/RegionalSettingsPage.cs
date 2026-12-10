using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class RegionalSettingsPage : FinancePage
{
    public RegionalSettingsPage() { Prepare(this, L.T("Language & region")); }
    protected override void OnAppearing() { base.OnAppearing(); Render(); }
    private void Render()
    {
        Prepare(this, L.T("Language & region"));
        var current = PersonalFinances.Instance.Profile.Region;
        var body = Body();
        body.MaximumWidthRequest = 800;
        SetPageInfo(L.T("Choose each setting independently. They sync across your devices."));
        Picker Select(string[] labels, int index) => new() { ItemsSource = labels, SelectedIndex = index, TextColor = Ink, MinimumHeightRequest = 48 };
        var language = Select(["English", "Deutsch", "Italiano"], Array.IndexOf(L.Languages, current.Language));
        var currency = Select(L.Currencies, Array.IndexOf(L.Currencies, current.Currency));
        bool Locked() => PersonalFinances.Instance.HasFinancialRecords || FinanceWorkspaceService.Instance.Transactions.Count > 0 ||
            PaymentPlanService.Instance.Book.Plans.Count + PaymentPlanService.Instance.Book.History.Count + RecurringExpenseStore.Current.Plans.Count > 0 || SavingsGoalService.Instance.Goals.Count > 0;
        currency.IsEnabled = !Locked();
        var numbers = Select(L.NumberCultures.Select(c => $"{1234.56m.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo(c))} ({c})").ToArray(), Array.IndexOf(L.NumberCultures, current.NumberCulture));
        var dates = Select(L.DateFormats, Array.IndexOf(L.DateFormats, current.DateFormat));
        RegionalPreferences Selection() => new() { Language = L.Languages[language.SelectedIndex], Currency = L.Currencies[currency.SelectedIndex],
            NumberCulture = L.NumberCultures[numbers.SelectedIndex], DateFormat = L.DateFormats[dates.SelectedIndex] };
        var preview = Text("", 20, bold: true);
        void Preview() { var selected = Selection(); preview.Text = $"{L.Money(1234.56m, selected)} · {L.Date(new(2026, 10, 13), selected)}"; }
        language.SelectedIndexChanged += (_, _) => Preview(); currency.SelectedIndexChanged += (_, _) => Preview();
        numbers.SelectedIndexChanged += (_, _) => Preview(); dates.SelectedIndexChanged += (_, _) => Preview(); Preview();
        body.Add(Card(Columns(270, Field(L.T("App language"), language), Field(L.T("Ledger currency (ISO code)"), currency, L.T("Choose the base currency before recording money. Market quotes retain their trading currency.")),
            Field(L.T("Number format"), numbers), Field(L.T("Date format"), dates))));
        body.Add(Card(Text(L.T("Preview"), 18, bold: true), preview));
        body.Add(Button(L.T("Save preferences"), async () => {
            var selected = Selection();
            if (selected.Currency != current.Currency && Locked()) throw new InvalidOperationException(L.T("This ledger already contains amounts in its base currency."));
            PersonalFinances.Instance.SaveRegion(selected);
            L.Apply(selected);
            await FinanceProfileSync.Instance.RefreshAsync();
            Render();
        }, true));
        body.Add(Text(FinanceProfileSync.Instance.Status, 13, Muted));
        PageBody = Scroll(body);
    }
}
