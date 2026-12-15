using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.PersonalFinanceMath;
using static Goblin_Vault.Views.PaymentPlanningUi;

namespace Goblin_Vault.Views;

public sealed class PaymentsPage : FinancePage
{
    protected override string SectionRoute => "payments";
    private readonly PaymentPlanService _service = PaymentPlanService.Instance;
    private int _historyCount = 12;
    private int _view;
    private int _year = DateTime.Today.Year;
    private static Color AccountTint(Guid? id) => AccountPresentation.Tint(AccountPresentation.Look(PersonalFinances.Instance.Profile,id));
    public PaymentsPage() { Prepare(this, L.T("Plans")); RefreshWithAccount(this, Render); }
    protected override void OnAppearing() { base.OnAppearing(); RenderIfChanged(Render); }
    private void Render()
    {
        Prepare(this, L.T("Plans"));
        var today = DateOnly.FromDateTime(DateTime.Today);
        var body = Body();
        var view = new Picker { ItemsSource = new[] { L.T("Upcoming payments"), L.T("Payment calendar"), L.T("Payment history") },
            TextColor = Ink, SelectedIndex = _view, AutomationId = "plan-view" };
        view.SelectedIndexChanged += (_, _) => {
            if (view.SelectedIndex < 0 || _view == view.SelectedIndex) return;
            _view = view.SelectedIndex; Render();
        };
        var selector = InputSurface.Wrap(view);
        if (_view == 0)
        {
            var addPayment = Button(L.T("+ Add payment"), () => Edit(null), true);
            addPayment.AutomationId = "add-upcoming-payment";
            body.Add(WithActions(selector, addPayment, 500));
        }
        else body.Add(selector);
        if (_view == 1) Calendar(body);
        else if (_view == 2) History(body);
        else Upcoming(body, today);
        PageBody = Scroll(body);
    }

    private void Upcoming(VerticalStackLayout body, DateOnly today)
    {
        var profile = PersonalFinances.Instance.Profile;
        var period = SpendingPeriod.For(profile, today);
        body.Add(BalanceCard(Info(Text(L.T(period.Calendar ? "Set aside this month" : "Set aside this period"), 16, Brass, true),
            L.T("The amount still to move for upcoming bills during this spending period.")),
            Text(Money(PaydayPlanning.SetAsideForPeriod(_service.Book, profile, period, today)), 32, Colors.White, true)));
        if (!string.IsNullOrEmpty(_service.Error)) body.Add(Text(_service.Error, 14, Colors.DarkRed));
        foreach (var p in _service.Book.Plans.Where(p => !p.IsFinished).OrderBy(p => p.NextDueDate))
        {
            var overdue = p.DueMonthOnly ? p.NextDueDate < new DateOnly(today.Year, today.Month, 1) : p.NextDueDate < today;
            var status = overdue ? L.T("Overdue") : SameMonth(p.NextDueDate, today) ? L.T("Due this month") : p.Pattern is { } pattern ? ScheduleEditor.Describe(pattern) : L.T(p.RepeatLabel);
            var actions = Actions(Button(L.T("Edit"), () => Edit(p)), Button(L.T("Mark paid"), async () => {
                var message = L.F($"{p.Name}: {Money(p.AmountChf)}. This adds one expense dated today and advances recurring bills.");
                if (p.Reserve is { } reserve && p.Funded > 0)
                {
                    message += $"\n\n{AccountName(reserve.AccountId)} · {Money(reserve.AccountId == p.AccountId ? p.AmountChf : p.Funded)}";
                    if (reserve.AccountId != p.AccountId && p.Funded < p.AmountChf)
                        message += $"\n{AccountName(p.AccountId)} · {Money(p.AmountChf - p.Funded)}";
                }
                if (!await DisplayAlertAsync(L.T("Log this payment?"), message, L.T("Mark paid"), L.T("Cancel"))) return;
                if (!_service.Book.Plans.Contains(p)) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
                _service.Pay(p.Id, p.NextDueDate, today);
                _service.EnsureExpenseRecords(FinanceWorkspaceService.Instance); Render();
            }, true));
            if (p.Funded < p.AmountChf || p.SetAsides.Any(s => s.Cycle == p.FundingCycle))
                actions.Add(Button(L.T("Set money aside"), () => SetAside(this, p, Render)));
            var reserveTint = AccountTint(p.Reserve == null ? p.AccountId : p.Reserve.AccountId);
            body.Add(Card(Text(p.Name, 20, AccountTint(p.AccountId), true), Text($"{Money(p.AmountChf)} · {PaymentPlanningUi.Due(p)} · {status}", 15),
                Text(L.F($"{Money(p.Funded)} saved · {Money(Math.Max(0, p.AmountChf - p.Funded))} remaining")
                    + (p.Reserve == null ? "" : " · " + AccountName(p.Reserve.AccountId)), 14, reserveTint),
                new ProgressBar { Progress = (double)Math.Clamp(p.Funded / p.AmountChf, 0, 1), ProgressColor = reserveTint },
                PaymentPlanningUi.Advice(p, today, this), actions));
        }
        if (!_service.Book.Plans.Any(p => !p.IsFinished)) body.Add(Card(Text(L.T("No upcoming bills yet"), 20, bold: true), Text(L.T("Start with one payment: its amount, next due date and how often it repeats."), 14, Muted)));
        var archived = _service.Book.Plans.Where(p => p.IsFinished).OrderBy(p => p.Name).ToArray();
        AddArchive(body, archived.Length, list => {
            foreach (var plan in archived)
            {
                var detail = plan.ArchivedFrom is DateOnly date ? L.F($"Archived on {L.Date(date)}") : L.T("Paid");
                var content = Stack(Text(plan.Name, 18, bold: true), Text($"{Money(plan.AmountChf)} · {(plan.Pattern is { } pattern ? ScheduleEditor.Describe(pattern) : L.T(plan.RepeatLabel))} · {detail}", 14, Muted));
                if (plan.SetAsides.Any(s => s.Cycle == plan.FundingCycle))
                    content.Add(Button(L.T("View set-asides"), () => SetAside(this, plan, Render)));
                list.Add(Card(content));
            }
        });
    }

    private void Calendar(VerticalStackLayout body)
    {
        body.Add(PeriodNavigation(_year.ToString(),
            _year > 1900 ? () => { _year--; Render(); return Task.CompletedTask; } : null,
            _year < 9998 ? () => { _year++; Render(); return Task.CompletedTask; } : null, yearly: true));
        var calendar = Stack(Text(L.T("Year at a glance"), 20, bold: true));
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(_year, month, 1);
            var occurrences = _service.Book.Plans.SelectMany(p => Occurrences(p, start, start.AddMonths(1).AddDays(-1))).ToArray();
            var paid = _service.Book.History.Where(p => SameMonth(p.DueDate, start)).ToArray();
            calendar.Add(Text($"{L.Month(start, "MMMM")}   {Money(occurrences.Sum(p => p.AmountChf) + paid.Sum(p => p.AmountChf))}", 15, bold: true));
            calendar.Add(Text(occurrences.Length + paid.Length == 0 ? L.T("No scheduled payments") : string.Join(", ",
                occurrences.Select(p => p.Plan.DueMonthOnly ? p.Plan.Name : $"{p.DueDate:dd}: {p.Plan.Name}")
                .Concat(paid.Select(p => (p.DueMonthOnly ? "" : $"{p.DueDate:dd}: ") + p.Name + " · " + L.T("Paid")))), 13, Muted));
        }
        body.Add(Card(calendar));
    }

    private void History(VerticalStackLayout body)
    {
        if (_service.Book.History.Count == 0) body.Add(Text(L.T("No paid bills yet."), 15, Muted));
        foreach (var paid in _service.Book.Posted(FinanceWorkspaceService.Instance.Transactions).OrderByDescending(p => p.PaidDate).Take(_historyCount))
        {
            var source = paid.Reserve != null && paid.FromSavingsChf == paid.AmountChf ? paid.Reserve.AccountId : paid.AccountId;
            var history = Stack(Text(L.F($"Paid · {paid.Name} · {Money(paid.AmountChf)}"), 15, AccountTint(source), true), Text(L.Date(paid.PaidDate), 13, Muted));
            if (paid.Reserve is { } reserve && paid.FromSavingsChf > 0)
                history.Add(Text($"{AccountName(reserve.AccountId)} · {Money(paid.FromSavingsChf)}", 14, AccountTint(reserve.AccountId)));
            if (paid.Reserve == null || paid.FromSavingsChf < paid.AmountChf)
                history.Add(Button(L.T("Change paying account"), () => MovePayment(paid)));
            history.Add(Button(L.T("Undo payment"), async () => {
                    if (!await DisplayAlertAsync(L.T("Undo this payment?"), L.T(_service.Book.Plans.Any(p => p.Id == paid.PlanId && p.ArchivedFrom.HasValue) ? "Undo this payment and remove its linked expense? The schedule stays archived." : "The bill will be due again and its linked expense will be removed."), L.T("Undo"), L.T("Cancel"))) return;
                    _service.UndoPayment(paid.Id); FinanceWorkspaceService.Instance.DeleteTransaction(paid.Id); Render();
                }));
            history.Add(Button(L.T("Delete payment record"), async () => {
                    if (!await DisplayAlertAsync(L.T("Delete payment record"), L.T("Remove this past payment and its expense? The next due date stays the same."), L.T("Delete"), L.T("Cancel"))) return;
                    _service.DeleteRecord(paid.Id); FinanceWorkspaceService.Instance.DeleteTransaction(paid.Id); Render();
                }));
            body.Add(Card(history));
        }
        if (_service.Book.History.Count > _historyCount) body.Add(Button(L.T("Show more"), () => { _historyCount += 24; Render(); return Task.CompletedTask; }));
    }


    private Task MovePayment(PaymentRecord original)
    {
        var workspace = FinanceWorkspaceService.Instance;
        var user = AccountData.UserId;
        var form = new FinanceFormPage(L.T("Change paying account"));
        form.Form.Add(Text(original.Name, 18, bold: true));
        var source = new PayingAccountField(original.AccountId);
        form.Form.Add(source);
        form.Finish(async () => {
            if (user != AccountData.UserId || !_service.Book.Posted(workspace.Transactions).Contains(original))
                throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
            _service.EnsureExpenseRecords(workspace);
            if (!workspace.ChangePayingAccount(original.Id, source.Read())) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
            await Navigation.PopModalAsync(); Render();
        });
        return Navigation.PushModalAsync(new NavigationPage(form));
    }

    private async Task Edit(PaymentPlan? existing)
    {
        var form = new FinanceFormPage(existing is null ? L.T("New payment") : L.T("Edit payment"));
        var name = Entry(L.T("e.g. January taxes"), existing?.Name);
        var amount = Entry("0.00", existing is null ? "" : Amount(existing.AmountChf), true);
        var saved = Entry("0.00", Amount(existing?.SavedChf ?? 0), true);
        var due = new DatePicker { Format = L.Current.DateFormat, Date = (existing?.NextDueDate ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue), TextColor = Ink };
        var dueMonth = new MonthSelector(existing?.NextDueDate ?? DateOnly.FromDateTime(DateTime.Today));
        var precision = new Picker { Title = L.T("When is it due?"), ItemsSource = new[] { L.T("Month only"), L.T("Exact date") },
            SelectedIndex = existing is null || existing.DueMonthOnly ? 0 : 1, TextColor = Ink };
        var dateField = Field(L.T("Next due date"), due); var monthField = Field(L.T("Due month"), dueMonth);
        void ShowPrecision() { dateField.IsVisible = precision.SelectedIndex == 1; monthField.IsVisible = precision.SelectedIndex == 0; }
        precision.SelectedIndexChanged += (_, _) => ShowPrecision(); ShowPrecision();
        int[] intervals = existing?.RepeatMonths == 1 ? [0, 1, 3, 12] : [0, 3, 12];
        var frequency = new Picker { Title = L.T("Repeat"), ItemsSource = intervals.Select(n => L.T(n switch { 1 => "Monthly", 3 => "Quarterly", 12 => "Yearly", _ => "Once" })).Append(L.T("Custom…")).ToArray(), TextColor = Ink };
        frequency.SelectedIndex = Array.IndexOf(intervals, existing?.RepeatMonths ?? 0);
        var custom = new ScheduleEditor(existing?.Pattern, DateOnly.FromDateTime(due.Date ?? DateTime.Today));
        due.DateSelected += (_,_) => custom.FollowStart(DateOnly.FromDateTime(due.Date ?? DateTime.Today));
        if (existing?.Pattern != null) frequency.SelectedIndex = intervals.Length;
        void SetFrequency() {
            custom.IsVisible = frequency.SelectedIndex == intervals.Length;
            if (custom.IsVisible) precision.SelectedIndex = 1;
            precision.IsEnabled = !custom.IsVisible;
        }
        frequency.SelectedIndexChanged += (_, _) => SetFrequency(); SetFrequency();
        form.Form.Add(Field(L.T("Payment name"), name)); form.Form.Add(Field(L.F($"Amount ({L.Currency})"), amount));
        var sourceAccount = new PayingAccountField(existing?.AccountId, existing is null ? name : null);
        form.Form.Add(sourceAccount);
        var reserve = ReservePicker(existing);
        form.Form.Add(Field(L.T("Reserve account"), reserve.Picker, L.T("Choose where you keep money for this bill. Record each transfer with Set money aside.")));
        form.Form.Add(Field(L.T("When is it due?"), precision, L.T("Month only is enough for planning. An exact date lets you include paydays earlier in that month."))); form.Form.Add(monthField); form.Form.Add(dateField);
        form.Form.Add(Field(L.T("How often"), frequency, L.T("For rent or monthly health insurance, use Monthly fixed costs."))); form.Form.Add(custom); form.Form.Add(Field(L.F($"Already saved for this bill ({L.Currency})"), saved, L.T("Opening amount already held for this bill. Transfers you record in the app are added separately.")));
        form.Finish(async () => {
            var money = ReadMoney(amount, "amount", false); var balance = ReadMoney(saved, "saved balance");
            if (existing != null && !_service.Book.Plans.Contains(existing)) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
            if (balance + (existing?.Funded - existing?.SavedChf ?? 0) > money) throw new ArgumentException(L.T("The saved balance cannot exceed this bill's amount."));
            var monthOnly = precision.SelectedIndex == 0;
            var newDue = monthOnly ? dueMonth.Value : DateOnly.FromDateTime(due.Date ?? DateTime.Today);
            var pattern = custom.IsVisible ? custom.Read() : null;
            var repeat = pattern is null ? intervals[frequency.SelectedIndex] : 0;
            if (repeat > 0 || pattern != null)
            {
                var other = MonthlyFixedCosts.ForMonth(PersonalFinances.Instance.Profile, newDue)
                    .Where(r => r.Name.Equals(name.Text?.Trim(), StringComparison.CurrentCultureIgnoreCase))
                    .Select(r => $"{r.Name} · {Money(r.Amount)} · {AccountName(r.AccountId)}").ToArray();
                if (other.Length > 0 && !await form.DisplayAlertAsync(L.T("Possible overlapping charge"),
                    string.Join("\n", other.Append($"{name.Text} · {Money(money)} · {L.Date(newDue)} · {AccountName(sourceAccount.Read())}")),
                    L.T("Keep both"), L.T("Cancel"))) return;
            }
            // Keep the original anchor if only the amount/name/balance changes.
            var keepAnchor = existing is not null && newDue == existing.NextDueDate && pattern == existing.Pattern && repeat == existing.RepeatMonths && monthOnly == existing.DueMonthOnly;
            _service.Save((existing ?? new PaymentPlan()) with { Name = name.Text?.Trim() ?? "", AmountChf = money, SavedChf = balance, AccountId = sourceAccount.Read(), Reserve = reserve.Read(),
                FirstDueDate = keepAnchor ? existing!.FirstDueDate : newDue, DueMonthOnly = monthOnly,
                Pattern = pattern, RepeatMonths = repeat, PaidOccurrences = keepAnchor ? existing!.PaidOccurrences : 0 });
            await Navigation.PopModalAsync(); Render();
        });
        if (existing is not null) form.Form.Add(Button(L.T("Archive"), () => ArchivePlan(form, existing)));
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
    private async Task ArchivePlan(ContentPage owner, PaymentPlan plan)
    {
        if (!await owner.DisplayAlertAsync(L.F($"Archive {plan.Name}"), L.T("Stop this schedule today? Earlier due dates, payments and expenses stay in your history."), L.T("Archive"), L.T("Cancel"))) return;
        _service.Archive(plan.Id, DateOnly.FromDateTime(DateTime.Today));
        if (owner != this) await Navigation.PopModalAsync();
        Render();
    }
}

