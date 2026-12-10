using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class SubscriptionViews
{
    internal static View Summary(FinanceProfile profile, DateOnly month)
    {
        var total = MonthlyFixedCosts.ForMonth(profile, month).Where(c => c.IsSubscription).Sum(c => c.Amount);
        var annual = SubscriptionPlanner.Forecast(profile, month).Values.Sum();
        var headline = Text(L.Money(total), 28, Colors.White, true);
        headline.AutomationId = "subscriptions-due";
        var box = Stack(Text(L.F($"Due in {L.Month(month)}"), 14, Brass, true), headline,
            Text(L.F($"12 months from {L.Month(month)} · {L.Money(annual)}"), 14, Colors.White));
        var today = DateOnly.FromDateTime(DateTime.Today);
        var potential = SubscriptionPlanner.Forecast(profile, SpendingPeriod.MonthOf(today), today);
        if (potential.Values.Any(v => v > 0))
        {
            var preview = Button(L.T("What could I save?"));
            preview.AutomationId = "subscription-savings";
            var choices = Stack();
            choices.IsVisible = false;
            var sum = Text("", 15, Colors.White, true);
            var selected = new HashSet<Guid>();
            void Recalculate()
            {
                var year = selected.Sum(id => potential[id]);
                sum.Text = L.F($"Next 12 months · {L.Money(year)} saved") + "\n" + L.F($"Monthly average · {L.Money(year / 12)}");
            }
            foreach (var item in profile.Items.Where(i => potential.GetValueOrDefault(i.Id) > 0))
            {
                var name = (item.At(today) ?? item.Revisions.MinBy(r => r.FromMonth)!).Name;
                var check = new CheckBox { Color = Brass };
                SemanticProperties.SetDescription(check, name);
                check.CheckedChanged += (_, e) => {
                    if (e.Value) selected.Add(item.Id); else selected.Remove(item.Id);
                    Recalculate();
                };
                var caption = Text($"{name} · {L.Money(potential[item.Id])}", 15, Colors.White);
                caption.VerticalOptions = LayoutOptions.Center;
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => check.IsChecked = !check.IsChecked;
                caption.GestureRecognizers.Add(tap);
                var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
                row.Add(check); row.Add(caption, 1); choices.Add(row);
            }
            Recalculate();
            choices.Add(sum);
            choices.Add(Text(L.T("Estimate only. Your subscriptions stay active."), 13, Colors.White));
            preview.Clicked += (_, _) => choices.IsVisible = !choices.IsVisible;
            OnDarkCard(preview);
            return BalanceCard(WithActions(box, preview), choices);
        }
        return BalanceCard(box);
    }

    internal static View RenewalLabel(SubscriptionPlanner.Renewal renewal)
    {
        var date = renewal.Date is DateOnly due ? L.Date(due) : L.Month(renewal.Month);
        var label = renewal.Trial ? L.F($"First charge after trial · {date}") : L.F($"Next renewal · {date}");
        if (renewal.Deadline is DateOnly by && by != renewal.Date) label += " · " + L.F($"Cancel by {L.Date(by)}");
        return Text(label, 14, Muted);
    }

    internal static Task MoveExisting(Page page, FinanceProfileStore store, DateOnly month, Action refresh)
    {
        var form = new FinanceFormPage(L.T("Move an existing fixed cost"));
        foreach (var item in store.Profile.Items.Where(i => i.Kind == RecurringItemKind.FixedCost && !i.IsSubscription))
        {
            var revision = item.At(month) ?? item.Revisions.MinBy(r => r.FromMonth)!;
            form.Form.Add(Button($"{MonthlyFixedCosts.DisplayName(revision)} · {L.Money(revision.AmountChf)}",
                () => Move(form, store, item, refresh)));
        }
        return page.Navigation.PushModalAsync(new NavigationPage(form));
    }

    internal static async Task Move(FinanceFormPage form, FinanceProfileStore store, RecurringItem item, Action refresh)
    {
        var label = L.T(item.IsSubscription ? "Move to fixed costs" : "Move to subscriptions");
        if (!await form.DisplayAlertAsync(label, L.T("Move the saved schedule and all its invoices together? Payment dates, amounts and accounts stay the same. Unsaved edits will be discarded."), label, L.T("Cancel"))) return;
        if (store != PersonalFinances.Instance || !store.Profile.Items.Contains(item))
            throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
        store.MoveSubscription(item.Id, !item.IsSubscription);
        await form.Navigation.PopModalAsync();
        refresh();
    }
}

internal sealed class SubscriptionFields
{
    private readonly Picker _frequency = new() { ItemsSource = new[] { L.T("Monthly"), L.T("Yearly") }, AutomationId = "subscription-frequency" };
    private readonly Picker _month = new() { ItemsSource = Enumerable.Range(1, 12).Select(i => L.Month(new(2026, i, 1), "MMMM")).ToArray() };
    private readonly Picker _currency = new() { ItemsSource = L.Currencies };
    private readonly Entry _notice = Entry("0");
    private readonly DatePicker _trial = new() { Format = L.Current.DateFormat, Date = null };
    private readonly Switch _hasTrial = new();
    private readonly Label _converted = Text("", 14, Muted);
    private readonly string _ledgerCurrency = L.Currency;
    private (string Currency, decimal Original, decimal Converted, DateOnly RateDate)? _quote;

    public SubscriptionFields(FinanceFormPage form, RecurringRevision? current, Entry amount, Entry day, DateOnly start)
    {
        var terms = current?.Billing;
        _frequency.SelectedIndex = terms?.AnnualMonth == null ? 0 : 1;
        _month.SelectedIndex = (terms?.AnnualMonth ?? start.Month) - 1;
        _currency.SelectedIndex = Array.IndexOf(L.Currencies, terms?.OriginalCurrency ?? L.Currency);
        _notice.Keyboard = Keyboard.Numeric;
        _notice.MaxLength = 3;
        _notice.Text = (terms?.NoticeDays ?? 0).ToString();
        _hasTrial.IsToggled = terms?.FirstCharge != null;
        _trial.Date = terms?.FirstCharge?.ToDateTime(TimeOnly.MinValue);
        var annual = Field(L.T("Renewal month"), _month);
        annual.IsVisible = _frequency.SelectedIndex == 1;
        _frequency.SelectedIndexChanged += (_, _) => annual.IsVisible = _frequency.SelectedIndex == 1;
        var trial = Field(L.T("First charge after trial"), _trial);
        trial.IsVisible = _hasTrial.IsToggled;
        _hasTrial.Toggled += (_, e) => trial.IsVisible = e.Value;
        _trial.DateSelected += (_, _) => {
            if (_trial.Date is not DateTime date) return;
            day.Text = date.Day.ToString();
            _month.SelectedIndex = date.Month - 1;
        };

        if (terms is { OriginalCurrency: string original, OriginalAmount: decimal price, RateDate: DateOnly rateDate } && current != null)
        {
            amount.Text = L.Input(price);
            _quote = (original, price, current.AmountChf, rateDate);
            Describe();
        }
        var convert = Button(L.T("Refresh conversion"), async () => {
            _quote = null;
            _converted.Text = "";
            await ConvertPrice(ReadMoney(amount, "", false));
        });
        convert.IsVisible = _currency.SelectedItem as string != L.Currency;
        _currency.SelectedIndexChanged += (_, _) => {
            convert.IsVisible = _currency.SelectedItem as string != L.Currency;
            _converted.Text = "";
        };
        amount.TextChanged += (_, _) => _converted.Text = "";
        form.Form.Add(Field(L.T("Billing frequency"), _frequency));
        form.Form.Add(annual);
        form.Form.Add(Columns(136, Field(L.T("Price per renewal"), amount), Field(L.T("Currency"), _currency)));
        form.Form.Add(convert); form.Form.Add(_converted);
        form.Form.Add(Field(L.T("Free trial"), _hasTrial));
        form.Form.Add(trial);
        form.Form.Add(Field(L.T("Cancellation notice (days)"), _notice,
            L.T("Use 0 for the renewal date. Home shows a reminder during the preceding week.")));
    }

    private void Describe()
    {
        if (_quote is { } q) _converted.Text = L.F($"Estimated charge · {L.Money(q.Converted)} · Rate from {L.Date(q.RateDate)}");
    }

    // Send only the currency pair to the existing price provider. Keep the saved
    // ledger price until the user changes the foreign amount or requests a refresh.
    private async Task<decimal> ConvertPrice(decimal price)
    {
        var currency = _currency.SelectedItem as string ?? _ledgerCurrency;
        if (currency == _ledgerCurrency) return price;
        if (_quote is { } saved && saved.Currency == currency && price == saved.Original) return saved.Converted;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rates = await InvestmentViews.Provider.History(currency + _ledgerCurrency + ".FX");
        var rate = rates.Points.LastOrDefault(r => r.Date <= today && r.Date >= today.AddDays(-7));
        if (rate == null || rate.Price <= 0 || !rates.Currency.Equals(_ledgerCurrency, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("No matching exchange rate. Your saved valuation was kept."));
        if (_currency.SelectedItem as string != currency || _ledgerCurrency != L.Currency)
            throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
        var total = decimal.Round(price * rate.Price, 2, MidpointRounding.AwayFromZero);
        _quote = (currency, price, total, rate.Date);
        Describe();
        return total;
    }

    public async Task<(decimal Price, SubscriptionBilling Billing)> Read(decimal amount, int day)
    {
        if (!int.TryParse(_notice.Text, out var notice) || notice is < 0 or > 365)
            throw new ArgumentException(L.T("Enter a notice period from 0 to 365 days."));
        int? annual = _frequency.SelectedIndex == 1 ? _month.SelectedIndex + 1 : null;
        DateOnly? first = _hasTrial.IsToggled && _trial.Date is DateTime date ? DateOnly.FromDateTime(date) : null;
        if (_hasTrial.IsToggled && (first == null || first.Value.Day != day || annual != null && annual != first.Value.Month))
            throw new ArgumentException(L.T("Match the renewal day and month to the first charge after the trial."));
        var converted = await ConvertPrice(amount);
        var foreign = _currency.SelectedItem as string != _ledgerCurrency;
        return (converted, new(annual, notice, first, foreign ? (string)_currency.SelectedItem! : null,
            foreign ? amount : null, foreign ? _quote?.RateDate : null));
    }
}
