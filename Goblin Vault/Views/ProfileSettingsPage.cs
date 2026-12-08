using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Views;

public class RecurringSettingsPage : FinancePage
{
    private readonly FinanceProfileStore _store = PersonalFinances.Instance;
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private readonly RecurringItemKind? _kind;
    public RecurringSettingsPage(RecurringItemKind? kind) { _kind = kind; Prepare(this, kind == RecurringItemKind.Income ? L.T("Income") : kind == RecurringItemKind.FixedCost ? L.T("Fixed costs") : L.T("Optional plans")); RefreshWithAccount(this, Render); }
    protected override void OnAppearing() { base.OnAppearing(); Render(); }
    private void Render()
    {
        Prepare(this, _kind == RecurringItemKind.Income ? L.T("Income") : _kind == RecurringItemKind.FixedCost ? L.T("Fixed costs") : L.T("Optional plans"));
        var body = Body();
        AddInfoHeading(body, _kind == RecurringItemKind.Income ? L.T("Usual income") : _kind == RecurringItemKind.FixedCost ? L.T("Usual fixed costs") : L.T("Optional plans"),
            L.T(_kind is not null ? "These amounts are the defaults for each month. Adjust an individual month from Home or Year." : "Changes apply from the selected month. Earlier months keep their values."));
        if (_store.Error.Length > 0) body.Add(Text(_store.Error, 14, Colors.DarkRed));
        body.Add(Actions(Button(L.T("Previous month"), () => { _month = _month.AddMonths(-1); Render(); return Task.CompletedTask; }),
            Info(Text(L.Month(_month), 22, bold: true), L.T("Viewing the amounts effective in this month. A change carries forward until the next dated change; earlier months keep their values.")),
            Button(L.T("Next month"), () => { _month = _month.AddMonths(1); Render(); return Task.CompletedTask; })));
        if (_store.Profile.MigrationNote.Length > 0) body.Add(Text(L.T("Imported settings had no start dates or history. Check each item's effective month; earlier amounts are unknown."), 12, Muted));
        if (_kind == RecurringItemKind.Income) AddItems(body, RecurringItemKind.Income, L.T("Income"), L.T("+ Add income"), L.T("Salary, side income or another regular monthly income."));
        if (_kind == RecurringItemKind.FixedCost) AddItems(body, RecurringItemKind.FixedCost, L.T("Fixed costs"), L.T("+ Add fixed cost"), L.T("Monthly costs include rent, health insurance and subscriptions. Use Upcoming payments for one-off and less frequent bills."));
        var month = _store.ForMonth(_month);
        if (_kind is null) body.Add(Card(Info(Text(L.T("Optional plans"), 20, bold: true), L.T("You can track expenses and prepare for bills without setting a spending budget.")),
            Text(L.F($"Goal saving: {Money(month.GoalSaving)} / month · Everyday spending budget: {(month.OptionalBudget > 0 ? Money(month.OptionalBudget) : L.T("Off"))}"), 14, Muted),
            Button(L.T("Edit optional plans"), EditPreferences)));
        PageBody = Scroll(body);
    }

    private void AddItems(VerticalStackLayout body, RecurringItemKind kind, string title, string add, string explanation)
    {
        var income = kind == RecurringItemKind.Income;
        var heading = Info(Text(title, 22, bold: true), explanation);
        var section = Stack(income ? IncomeVisibility.WithEye(heading, "income-settings-visibility") : heading);
        var items = _store.Profile.Items.Where(i => i.Kind == kind).ToArray();
        var archived = items.Where(i => i.At(_month) is { Active: false }).ToArray();
        var visible = items.Except(archived).ToArray();
        foreach (var item in visible)
        {
            var version = item.At(_month);
            var label = version?.Name ?? item.Revisions.OrderBy(r => r.FromMonth).First().Name;
            var status = version is null ? L.T("Starts later") : L.F($"{Money(version.AmountChf)} / month");
            var value = Text($"{label} · {status}", 16, bold: true);
            if (income && version is not null) IncomeVisibility.Protect(value, $"{label} · {IncomeVisibility.Mask}");
            section.Add(Actions(value,
                Button(L.T("Edit / history"), () => EditItem(item, kind)), Button(L.T("Archive"), () => EndItem(item))));
            if (item.Revisions.Where(r => r.FromMonth > _month).MinBy(r => r.FromMonth) is { Active: false } end)
                section.Add(Text(L.F($"Archived from {L.Month(end.FromMonth)}"), 14, Muted));
            if (version is { Active: true, ExpectedDay: int day })
                section.Add(Text(kind == RecurringItemKind.Income ? L.F($"Expected around day {day} each month") : L.F($"Usually due on day {day}"), 13, Muted));
        }
        if (visible.Length == 0) section.Add(Text(kind == RecurringItemKind.Income ? L.T("No active income this month.") : L.T("No active fixed costs this month."), 14, Muted));
        if (kind == RecurringItemKind.FixedCost)
            foreach (var plan in PaymentPlanService.Instance.Book.Plans.Where(p => p.RepeatMonths == 1 && (p.ArchivedFrom is null || PaydayPlanning.OnDay(_month, 31) < p.ArchivedFrom)))
                section.Add(Stack(Text($"{plan.Name} · {Money(plan.AmountChf)}", 16, bold: true),
                    Button(L.T("Manage in Payments"), () => ((AppShell)Shell.Current).OpenSectionAsync("payments"))));
        var usualTotal = kind == RecurringItemKind.Income ? MonthlyIncome.ForMonth(_store.Profile, _month).Sum(i => i.DefaultAmount)
            : MonthlyFixedCosts.ForMonth(_store.Profile, _month).Sum(i => i.DefaultAmount);
        var total = Text(L.F($"Usual monthly total: {Money(usualTotal)}"), 18, bold: true);
        section.Add(income ? IncomeVisibility.Protect(total, L.F($"Usual monthly total: {IncomeVisibility.Mask}")) : total);
        var addItem = Button(add, () => EditItem(null, kind), true);
        addItem.AutomationId = income ? "add-usual-income" : "add-usual-cost";
        section.Add(addItem);
        body.Add(Card(section));
        AddArchive(body, archived.Length, list => {
            foreach (var item in archived.OrderBy(i => i.At(_month)!.Name))
            {
                var stop = item.At(_month)!;
                list.Add(Card(Text(stop.Name, 17, bold: true), Text(L.F($"Archived from {L.Month(stop.FromMonth)}"), 14, Muted),
                    Button(L.T("History / restart"), () => EditItem(item, kind))));
            }
        });
    }

    private async Task EditItem(RecurringItem? item, RecurringItemKind kind, RecurringRevision? exact = null)
    {
        var current = exact ?? item?.At(_month) ?? item?.Revisions.OrderBy(r => r.FromMonth).First();
        var restarting = item?.At(_month) is { Active: false } && exact is null;
        var form = new FinanceFormPage(restarting ? L.T("Restart recurring item") : item is null ? (kind == RecurringItemKind.Income ? L.T("Add income") : L.T("Add fixed cost")) : L.T("Change amount or details"));
        var name = Entry(kind == RecurringItemKind.Income ? L.T("e.g. Salary") : L.T("e.g. Rent"), current?.Name);
        var amount = Entry("0.00", current is null ? "" : Amount(current.AmountChf), true);
        var from = MonthPicker(exact?.FromMonth ?? _month);
        var day = Entry(L.T("e.g. 23"), current?.ExpectedDay?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        day.Keyboard = Keyboard.Numeric;
        day.MaxLength = 2;
        form.Form.Add(Field(L.T("Name"), name));
        var sourceAccount = kind == RecurringItemKind.FixedCost ? new PayingAccountField(current?.AccountId, item is null ? name : null) : null;
        if (sourceAccount is not null) form.Form.Add(sourceAccount);
        form.Form.Add(Field(L.F($"Monthly amount ({L.Currency})"), kind == RecurringItemKind.Income
            ? IncomeVisibility.IncomeInput(amount, "usual-income-visibility") : amount));
        form.SetPageInfo(kind == RecurringItemKind.Income ? L.T("This changes your usual income. For a one-month difference, use Edit this month's income on Home.") : L.T("This changes your usual fixed cost. For a one-month difference, use Edit this month's fixed costs on Home."));
        form.Form.Add(Field(L.T(item is null ? "Starts in" : "Change applies from"), from));
        form.Form.Add(Field(kind == RecurringItemKind.Income ? L.T("Expected payday (day of month, optional)") : L.T("Usual payment day (optional)"), day,
            kind == RecurringItemKind.Income ? L.T("For pay around the 22nd–23rd, use 23 for planning. This is an estimate; it does not mark income as received.") : L.T("Leave blank if you only know the month.")));
        var impact = Text("", 13, Muted);
        void Describe() { var date = ReadMonth(from); impact.Text = L.F($"Applies from {L.Month(date)}. Earlier months stay unchanged."); }
        from.MonthChanged += (_, _) => Describe(); Describe(); form.Form.Add(impact);
        if (exact is { Active: false }) form.Form.Add(Text(L.T("This corrects a stop in the history. To restart, add a new change."), 13, Muted));
        form.Finish(async () => {
            var date = ReadMonth(from);
            if (item?.Revisions.Any(r => r.FromMonth == date) == true
                && !await form.DisplayAlertAsync(L.T("Replace this month's change?"), L.F($"The existing change for {L.Month(date, "MMMM yyyy")} will be replaced. This corrects that month and following months up to the next scheduled change."), L.T("Replace"), L.T("Cancel"))) return;
            int? expectedDay = string.IsNullOrWhiteSpace(day.Text) ? null
                : int.TryParse(day.Text, out var parsed) && parsed is >= 1 and <= 31 ? parsed
                : throw new ArgumentException(L.T("Use a day from 1 to 31, or leave it blank."));
            if (kind == RecurringItemKind.FixedCost)
            {
                var title = (name.Text ?? "").Trim();
                var similar = MonthlyFixedCosts.ForMonth(_store.Profile, date).Where(r => r.ItemId != item?.Id &&
                    r.Name.Equals(title, StringComparison.CurrentCultureIgnoreCase)).Select(r =>
                    $"{r.Name} · {Money(r.Amount)} · {Account(r.AccountId)}").Concat(
                    PaymentPlanService.Instance.Book.Plans.Where(b => !b.IsFinished && b.Name.Equals(title, StringComparison.CurrentCultureIgnoreCase))
                    .Select(b => $"{b.Name} · {Money(b.AmountChf)} · {L.Date(b.NextDueDate)} · {Account(b.AccountId)}")).ToArray();
                string Account(Guid? id) => _store.Profile.FundAccounts.FirstOrDefault(a => a.Id == id)?.Name ?? _store.Profile.MainAccount?.Name ?? L.T("Main bank account");
                if (similar.Length > 0 && !await form.DisplayAlertAsync(L.T("Possible overlapping charge"),
                    string.Join("\n", similar.Append($"{title} · {Money(ReadMoney(amount, "monthly amount"))} · {L.Month(date)} · {Account(sourceAccount?.Read())}")),
                    L.T("Keep both"), L.T("Cancel"))) return;
            }
            _store.SaveItem(item?.Id, kind, date, name.Text ?? "", ReadMoney(amount, "monthly amount"), exact?.Active ?? true, expectedDay, sourceAccount?.Read());
            await Navigation.PopModalAsync(); Render();
        }, L.T(restarting ? "Restart recurring item" : "Save change"));
        if (item is not null)
        {
            if (kind == RecurringItemKind.FixedCost)
            {
                form.Form.Add(PostedChargesView.Build(_store.Profile, PaymentPlanService.Instance.Book, item.Id, current?.Name ?? name.Text ?? ""));
            }
            form.Form.Add(Text(L.T("Change history"), 20, bold: true));
            foreach (var revision in item.Revisions.OrderByDescending(r => r.FromMonth))
            {
                var historical = Text(revision.Active ? Money(revision.AmountChf) + L.T(" / month") : L.T("Stopped"), 14, Muted);
                form.Form.Add(Card(Text(L.F($"From {L.Month(revision.FromMonth, "MMM yyyy")} · {revision.Name}"), 15, bold: true),
                    kind == RecurringItemKind.Income && revision.Active ? IncomeVisibility.Protect(historical) : historical,
                    Actions(Button(L.T("Correct"), async () => { await Navigation.PopModalAsync(); await EditItem(item, kind, revision); }),
                        Button(L.T("Remove change"), async () => {
                            if (!await form.DisplayAlertAsync(L.T("Remove this dated change?"), L.T("This corrects history: the preceding amount will apply until the next change. If this is the first change, the item will not exist in those months."), L.T("Remove"), L.T("Cancel"))) return;
                            _store.RemoveRevision(item.Id, revision.FromMonth); await Navigation.PopModalAsync(); Render();
                        }))));
            }
        }
        await Navigation.PushModalAsync(new NavigationPage(form));
    }

    private async Task EndItem(RecurringItem item)
    {
        var form = new FinanceFormPage(L.F($"Archive {item.At(_month)?.Name ?? item.Revisions.MinBy(r => r.FromMonth)!.Name}"));
        var earliest = _store.EarliestArchiveMonth(item.Id);
        var from = MonthPicker(earliest > _month ? earliest.Value : _month);
        form.Form.Add(Field(L.T("First month to leave out"), from));
        form.Form.Add(Text(L.T("The item is no longer included from this month. Earlier months stay unchanged. Later scheduled changes are cancelled."), 14, Muted));
        form.Finish(async () => {
            _store.EndItem(item.Id, ReadMonth(from)); await Navigation.PopModalAsync(); Render();
        }, L.T("Archive"));
        await Navigation.PushModalAsync(new NavigationPage(form));
    }

    private async Task EditPreferences()
    {
        var selected = _store.ForMonth(_month);
        var form = new FinanceFormPage(L.T("Optional saving & spending plans"));
        var saving = Entry("0.00", Amount(selected.GoalSaving), true);
        var budget = Entry("0.00", Amount(selected.OptionalBudget), true);
        var from = MonthPicker(_month);
        form.Form.Add(Field(L.F($"Monthly saving for goals ({L.Currency})"), saving));
        form.Form.Add(Field(L.F($"Optional everyday spending budget ({L.Currency})"), budget, L.T("Zero turns the spending budget off. Upcoming bill set-asides are calculated separately from their due dates.")));
        form.Form.Add(Field(L.T("Effective from month"), from));
        form.Finish(async () => {
            var month = ReadMonth(from);
            if (_store.Profile.Preferences.Any(p => p.FromMonth == month)
                && !await form.DisplayAlertAsync(L.T("Replace these plans?"), L.F($"Replace the saving and budget settings effective from {L.Month(month, "MMMM yyyy")}? Earlier months stay unchanged."), L.T("Replace"), L.T("Cancel"))) return;
            _store.SavePreferences(month, ReadMoney(saving, "saving amount"), ReadMoney(budget, "budget"));
            await Navigation.PopModalAsync(); Render();
        });
        await Navigation.PushModalAsync(new NavigationPage(form));
    }

    internal static MonthSelector MonthPicker(DateOnly month) => new(month);
    internal static DateOnly ReadMonth(MonthSelector picker) => picker.Value;
}

public sealed class CategoriesPage : FinancePage
{
    private readonly FinanceProfileStore _store = PersonalFinances.Instance;
    public CategoriesPage()
    {
        Prepare(this, L.T("Expense categories"));
        RefreshWithAccount(this, Render);
    }
    protected override void OnAppearing() { base.OnAppearing(); Render(); }
    private void Render()
    {
        var body = Body(); AddInfoHeading(body, L.T("Your categories"), L.T("You can also create a category while editing an expense."));
        body.Add(Button(L.T("+ Add category"), () => Edit(null), true));
        foreach (var category in _store.Profile.Categories.OrderBy(c => !c.IsActive).ThenBy(c => c.SortOrder))
        {
            var label = Text(category.DisplayName + (category.IsActive ? "" : L.T(" · Deleted")), 17, bold: true);
            var edit = Button(category.IsActive ? L.T("Rename") : L.T("Restore"), () => Edit(category));
            if (!category.IsActive)
            {
                edit.HorizontalOptions = LayoutOptions.Start;
                body.Add(Card(label, edit));
                continue;
            }
            var remove = Button(L.T("Delete"), async () => {
                if (!await DisplayAlertAsync(L.T("Delete category?"), L.F($"Remove {category.DisplayName} from new expense choices? Existing expenses keep their category and amount. You can restore it later."), L.T("Delete"), L.T("Cancel"))) return;
                _store.DeleteCategory(category.Id); Render();
            });
            var actions = Columns(126, edit, remove);
            actions.ColumnSpacing = actions.RowSpacing = 8;
            actions.HorizontalOptions = LayoutOptions.Start;
            var available = new Grid();
            available.Add(actions);
            available.SizeChanged += (_, _) => {
                if (available.Width > 0) actions.WidthRequest = Math.Min(360, available.Width);
            };
            body.Add(Card(label, available));
        }
        PageBody = Scroll(body);
    }
    private async Task Edit(Category? category)
    {
        var form = new FinanceFormPage(category is null ? L.T("New category") : L.T("Edit category"));
        var name = Entry(L.T("Category name"), category?.DisplayName); form.Form.Add(Field(L.T("Name"), name));
        form.Finish(async () => { _store.SaveCategory(category?.Id, name.Text ?? ""); await Navigation.PopModalAsync(); Render(); });
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
}

public sealed class IncomeSettingsPage : RecurringSettingsPage { public IncomeSettingsPage() : base(RecurringItemKind.Income) { } }
public sealed class FixedCostSettingsPage : RecurringSettingsPage { public FixedCostSettingsPage() : base(RecurringItemKind.FixedCost) { } }
public sealed class OptionalPlansPage : RecurringSettingsPage { public OptionalPlansPage() : base(null) { } }
