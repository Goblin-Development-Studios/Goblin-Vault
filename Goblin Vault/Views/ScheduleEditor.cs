using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class ScheduleEditor : VerticalStackLayout
{
    private readonly Picker _unit;
    private readonly Entry _interval;
    private readonly List<CheckBox> _days = [];
    private int? _defaultDay;

    public ScheduleEditor(RepeatPattern? pattern, DateOnly start)
    {
        Spacing = 8;
        var units = Enum.GetValues<ExpenseFrequency>();
        _unit = new Picker { ItemsSource = units.Select(u => L.T(u.ToString())).ToArray(),
            SelectedIndex = (int)(pattern?.Unit ?? ExpenseFrequency.Weekly) };
        _interval = Entry("1", (pattern?.Interval ?? 1).ToString(), true);
        Children.Add(Field(L.T("Frequency"), _unit));
        var intervalLabel = Text("",13,Ink,true);
        Children.Add(Stack(intervalLabel, _interval));
        var weekdayRows = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        _defaultDay = pattern?.Weekdays is > 0 ? null : RepeatPattern.Weekday(start);
        var mask = pattern?.Weekdays is > 0 ? pattern.Weekdays : 1 << RepeatPattern.Weekday(start);
        for (var i = 0; i < 7; i++)
        {
            var title = L.LanguageCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)((i + 1) % 7));
            var choice = new CheckBox { IsChecked = (mask & (1 << i)) != 0 };
            SemanticProperties.SetDescription(choice, title);
            _days.Add(choice);
            var label = Text(title); label.VerticalOptions = LayoutOptions.Center;
            var tap = new TapGestureRecognizer(); tap.Tapped += (_, _) => choice.IsChecked = !choice.IsChecked;
            label.GestureRecognizers.Add(tap);
            weekdayRows.Children.Add(new HorizontalStackLayout { Padding = new Thickness(0,0,10,0), Children = { choice, label } });
        }
        Children.Add(weekdayRows);
        void Update()
        {
            weekdayRows.IsVisible = _unit.SelectedIndex == (int)ExpenseFrequency.Weekly;
            intervalLabel.Text = L.T(_unit.SelectedIndex switch {
                0 => "Repeat every X days", 1 => "Repeat every X weeks", 2 => "Repeat every X months", _ => "Repeat every X years" });
        }
        _unit.SelectedIndexChanged += (_, _) => Update(); Update();
    }

    public void FollowStart(DateOnly start)
    {
        if (_defaultDay is not int previous || !_days[previous].IsChecked || _days.Count(d => d.IsChecked) != 1)
        { _defaultDay = null; return; }
        _days[previous].IsChecked = false;
        _defaultDay = RepeatPattern.Weekday(start);
        _days[_defaultDay.Value].IsChecked = true;
    }

    public RepeatPattern Read()
    {
        if (!int.TryParse(_interval.Text, out var n) || n is < 1 or > 999)
            throw new ArgumentException(L.T("Choose an interval from 1 to 999."));
        int mask = 0;
        var unit = (ExpenseFrequency)_unit.SelectedIndex;
        if (unit == ExpenseFrequency.Weekly)
        {
            for (var i = 0; i < 7; i++) if (_days[i].IsChecked) mask |= 1 << i;
            if (mask == 0) throw new ArgumentException(L.T("Choose at least one weekday."));
        }
        return new(unit, n, mask);
    }

    public static string Describe(RepeatPattern pattern)
    {
        var label = L.T(pattern.Unit.ToString());
        if (pattern.Interval > 1) label = pattern.Unit switch {
            ExpenseFrequency.Daily => L.F($"Every {pattern.Interval} days"),
            ExpenseFrequency.Weekly => L.F($"Every {pattern.Interval} weeks"),
            ExpenseFrequency.Monthly => L.F($"Every {pattern.Interval} months"),
            _ => L.F($"Every {pattern.Interval} years") };
        if (pattern.Weekdays > 0)
            label += " · " + string.Join(", ", Enumerable.Range(0,7).Where(i => (pattern.Weekdays & (1 << i)) != 0)
                .Select(i => L.LanguageCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)((i+1)%7))));
        return label;
    }
}
