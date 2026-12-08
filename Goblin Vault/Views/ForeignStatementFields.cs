using System.Globalization;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class ForeignStatementFields
{
    private readonly Switch _enabled;
    private readonly Picker _currency;
    private readonly Entry _amount;
    private readonly Entry _rate;
    private readonly DatePicker _date;

    internal View View { get; }

    internal ForeignStatementFields(View ledgerField, ForeignStatement? original)
    {
        _enabled = new Switch { IsToggled = original != null };
        var currencies = L.Currencies.Where(c => c != L.Currency).ToArray();
        _currency = new Picker { ItemsSource = currencies, SelectedItem = original?.Currency };
        _amount = Entry("0.00", original == null ? null : L.Input(original.Amount), true);
        _amount.Keyboard = Keyboard.Text;
        _rate = Entry("0.0000", original?.LedgerRate.ToString("G29", L.NumberCulture), true);
        _date = new DatePicker { Date = original?.RateDate.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today,
            MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
        var fields = Stack(Field(L.T("Statement currency"), _currency), Field(L.T("Original balance"), _amount),
            Field(L.F($"Exchange rate in {L.Currency} per foreign unit"), _rate), Field(L.T("Exchange rate date"), _date));
        void Update()
        {
            fields.IsVisible = _enabled.IsToggled;
            ledgerField.IsVisible = !_enabled.IsToggled;
        }
        _enabled.Toggled += (_, _) => Update();
        Update();
        View = Stack(ledgerField, Field(L.T("Statement in another currency"), _enabled), fields);
    }

    internal ForeignStatement? Read()
    {
        if (!_enabled.IsToggled) return null;
        if (_currency.SelectedItem is not string currency || !L.TryMoney(_amount.Text, out var amount) ||
            !decimal.TryParse(_rate.Text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ||
            rate <= 0 || _date.Date is not DateTime date || date.Date > DateTime.Today)
            throw new ArgumentException(L.T("Check the original balance, currency and exchange rate."));
        return new(currency, amount, rate, DateOnly.FromDateTime(date));
    }
}
