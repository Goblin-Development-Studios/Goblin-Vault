using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed partial class ActivityPage
{
    private View FilterFields(FinanceProfile profile, ActivityRow[] rows, DateOnly today, Action<ActivityFilter, bool, bool> apply)
    {
        var advanced = _advanced;
        var normal = Button(L.T("Normal"));
        var more = Button(L.T("Advanced"));
        more.AutomationId = "activity-advanced";
        var modes = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 4 };
        modes.Add(normal); modes.Add(more, 1);
        var fields = Stack(modes);
        DatePicker Day(DateOnly? selected, string id) => new() {
            MaximumDate = today.ToDateTime(TimeOnly.MinValue), Format = L.Current.DateFormat,
            Date = selected?.ToDateTime(TimeOnly.MinValue), AutomationId = id
        };
        var from = Day(_filter.From, "activity-from");
        var until = Day(_filter.Until, "activity-until");
        var accounts = new List<(Guid? Id, string Name)> { (null, L.T("All accounts")), (Guid.Empty, profile.MainAccount?.Name ?? L.T("Main bank account")) };
        accounts.AddRange(profile.FundAccounts.OrderBy(a => a.Name).Select(a => ((Guid?)a.Id, a.Name)));
        var account = new Picker { AutomationId = "activity-account", ItemsSource = accounts.Select(a => a.Name).ToArray(),
            SelectedIndex = Math.Max(0, accounts.FindIndex(a => a.Id == _filter.Account)), TextColor = Ink };
        AccountPresentation.ColorPicker(account,accounts.Select(a => a.Id).ToArray(),profile,hasAll:true);
        var allTime = Button(L.T("All time"));
        allTime.AutomationId = "activity-all-time";
        var period = Button(L.T("Current spending period"));
        var chooseCurrent = false;
        allTime.Clicked += (_, _) => { from.Date = until.Date = null; chooseCurrent = false; };
        period.Clicked += (_, _) => {
            from.Date = SpendingPeriod.For(profile, today).Start.ToDateTime(TimeOnly.MinValue);
            until.Date = today.ToDateTime(TimeOnly.MinValue);
            chooseCurrent = true;
        };
        fields.Add(ActionGrid(allTime, period));
        fields.Add(Columns(200, Field(L.T("From"), from), Field(L.T("Until"), until), Field(L.T("Account"), account)));
        fields.Add(Text(L.T("Transaction type"), 14, bold: true));
        var types = new Dictionary<MovementKind, CheckBox>();
        var checks = Enum.GetValues<MovementKind>().Select(kind => {
            var caption = KindLabel(kind);
            var check = new CheckBox { Color = Green, IsChecked = _filter.Kinds.Contains(kind), AutomationId = $"activity-type-{kind}" };
            types.Add(kind, check);
            return CheckOption(check, caption);
        }).ToArray();
        var typeGrid = Columns(136, checks);
        typeGrid.ColumnSpacing = 8;
        typeGrid.RowSpacing = 0;
        fields.Add(typeGrid);

        var extra = Stack();
        var tags = rows.SelectMany(r => r.Tags).ToArray();
        Picker Choice(string key, IEnumerable<string?> values, string? current)
        {
            var choices = values.Append(current).OfType<string>().Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            return new Picker { ItemsSource = new[] { L.T("All") }.Concat(choices).ToArray(), TextColor = Ink,
                AutomationId = "activity-" + key, SelectedIndex = choices.FindIndex(x => string.Equals(x, current, StringComparison.CurrentCultureIgnoreCase)) + 1 };
        }
        var budget = Choice("budget", tags.Select(t => t.Budget), _filter.Budget);
        var shop = Choice("shop", rows.Select(r => r.Entry.Purchase?.Merchant), _filter.Shop);
        var category = Choice("category", tags.Select(t => t.Category), _filter.Category);
        var product = Choice("product", tags.Select(t => t.Product), _filter.Product);
        var group = Choice("group", tags.Select(t => t.Group), _filter.Group);
        var minimum = Entry("", _filter.Minimum is decimal min ? L.Input(min) : "", true);
        var maximum = Entry("", _filter.Maximum is decimal max ? L.Input(max) : "", true);
        extra.Add(Columns(200, Field(L.T("Budget"), budget), Field(L.T("Shop or payee"), shop), Field(L.T("Category"), category)));
        extra.Add(Columns(200, Field(L.T("Product"), product), Field(L.T("Product group"), group)));
        extra.Add(Columns(160, Field(L.T("Minimum amount"), minimum), Field(L.T("Maximum amount"), maximum)));
        fields.Add(extra);
        void Mode(bool show)
        {
            advanced = extra.IsVisible = show;
            normal.BackgroundColor = show ? Colors.White : Sage;
            more.BackgroundColor = show ? Sage : Colors.White;
            normal.BorderColor = show ? Line : Green;
            more.BorderColor = show ? Green : Line;
        }
        Mode(advanced);
        normal.Clicked += (_, _) => Mode(false);
        more.Clicked += (_, _) => Mode(true);

        string? Value(Picker picker) => advanced && picker.SelectedIndex > 0 ? picker.SelectedItem as string : null;
        decimal? Limit(Entry amount) => !advanced || string.IsNullOrWhiteSpace(amount.Text) ? null : ReadMoney(amount, "");
        var submit = Button(L.T("Apply filters"), () => {
            var query = new ActivityFilter {
                Search = _filter.Search, From = from.Date is DateTime a ? DateOnly.FromDateTime(a) : null,
                Until = until.Date is DateTime b ? DateOnly.FromDateTime(b) : null,
                Account = accounts[Math.Max(0, account.SelectedIndex)].Id,
                Kinds = types.Where(k => k.Value.IsChecked).Select(k => k.Key).ToHashSet(),
                Budget = Value(budget), Shop = Value(shop), Category = Value(category), Product = Value(product), Group = Value(group),
                Minimum = Limit(minimum), Maximum = Limit(maximum)
            };
            if (query.From > query.Until) throw new ArgumentException(L.T("The end date must be on or after the start date."));
            if (query.Minimum > query.Maximum) throw new ArgumentException(L.T("The maximum must be at least the minimum."));
            apply(query, advanced, chooseCurrent && query.From == SpendingPeriod.For(profile, today).Start && query.Until == today);
            return Task.CompletedTask;
        }, true);
        submit.AutomationId = "activity-apply";
        var reset = Button(L.T("Clear filters"), () => {
            apply(new(), false, true);
            return Task.CompletedTask;
        });
        reset.AutomationId = "activity-reset";
        fields.Add(Columns(135, submit, reset));
        return Card(fields);
    }
}
