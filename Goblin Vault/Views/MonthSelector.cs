using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

// Month-based changes should not ask users to choose an arbitrary day.
internal sealed class MonthSelector : Grid
{
    private readonly Picker _month;
    private readonly Entry _year;
    public event EventHandler? MonthChanged;
    public MonthSelector(DateOnly value)
    {
        HorizontalOptions = LayoutOptions.Start;
        MaximumWidthRequest = 320;
        ColumnDefinitions.Add(new(GridLength.Star)); ColumnDefinitions.Add(new(88)); ColumnSpacing = 8;
        _month = new Picker { MinimumWidthRequest = 134, ItemsSource = Enumerable.Range(1, 12)
            .Select(m => L.Month(new DateOnly(value.Year, m, 1), "MMMM")).ToArray(), SelectedIndex = value.Month - 1, TextColor = FinanceUi.Ink };
        _year = FinanceUi.Entry(L.T("Year"), value.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _year.Keyboard = Keyboard.Numeric;
        _year.MaxLength = 4;
        SemanticProperties.SetDescription(_month, L.T("Month")); SemanticProperties.SetDescription(_year, L.T("Year"));
        this.Add(InputSurface.Wrap(_month)); this.Add(InputSurface.Wrap(_year), 1);
        _month.SelectedIndexChanged += (_, _) => Changed(); _year.TextChanged += (_, _) => Changed();
    }
    public DateOnly Value => TryRead(out var value) ? value : throw new ArgumentException(L.T("Enter a year from 1900 to 9998."));
    private bool TryRead(out DateOnly value)
    {
        value = default;
        if (_month.SelectedIndex < 0 || !int.TryParse(_year.Text, out var year) || year is < 1900 or > 9998) return false;
        value = new(year, _month.SelectedIndex + 1, 1); return true;
    }
    private void Changed() { if (TryRead(out _)) MonthChanged?.Invoke(this, EventArgs.Empty); }
}
