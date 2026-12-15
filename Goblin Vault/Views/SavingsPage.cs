using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
using static Goblin_Vault.Services.PersonalFinanceMath;

namespace Goblin_Vault.Views;

public sealed class SavingsPage : FinancePage
{
    protected override string SectionRoute => "savings";
    private int _historyStart;
    private readonly ISavingsGoalService _service = SavingsGoalService.Instance;
    public SavingsPage() { Prepare(this, L.T("Savings")); RefreshWithAccount(this, Render); }
    protected override void OnAppearing() { base.OnAppearing(); RenderIfChanged(Render); }
    private void Render()
    {
        Prepare(this, L.T("Savings"));
        var today = DateOnly.FromDateTime(DateTime.Today);
        var body = Body();
        var addGoal = Button(L.T("+ New savings goal"), () => Edit(null), true);
        addGoal.AutomationId = "add-savings-goal";
        OnDarkCard(addGoal);
        var recommended = _service.Goals.Where(g => g.DueDate.HasValue && g.FundedChf.HasValue)
            .Sum(g => MonthlySaving(g.TargetChf, g.FundedChf!.Value, today, g.DueDate!.Value));
        var summary = Stack(Info(Text(L.T("Monthly goal contributions"), 16, Brass, true),
            L.T("Based on goals with a date and a known saved balance.")), Text(Money(recommended), 32, Colors.White, true),
            Text(L.F($"Monthly saving for goals · {Money(PersonalFinances.Instance.ForMonth(today).GoalSaving)}"), 14, Colors.White));
        body.Add(BalanceCard(WithActions(summary, addGoal, 600)));
        if (_service.Goals.Count == 0) body.Add(Card(Text(L.T("Start with something you care about"), 20, bold: true), Text(L.T("Choose a target and, if useful, a date. We'll calculate how much to save each month."), 14, Muted)));
        foreach (var goal in _service.Goals.OrderBy(g => g.OpenChf <= 0).ThenBy(g => g.DueDate ?? DateOnly.MaxValue))
        {
            var guidance = !goal.FundedChf.HasValue ? L.T("Enter how much you have already saved.")
                : goal.TargetChf <= goal.FundedChf.Value ? L.T("Target reached.")
                : !goal.DueDate.HasValue ? L.T("Add a target date for a monthly saving plan.")
                : goal.DueDate < today ? L.F($"Target date passed · {Money(Math.Max(0, goal.TargetChf - goal.FundedChf.Value))} still to save.")
                : L.F($"Save {Money(MonthlySaving(goal.TargetChf, goal.FundedChf.Value, today, goal.DueDate.Value))} per month to reach your target.");
            var details = Stack(Text(goal.Name, 20, bold: true),
                Text(L.F($"{(goal.FundedChf.HasValue ? Money(goal.FundedChf.Value) : L.T("Balance unknown"))} of {Money(goal.TargetChf)}"), 17),
                new ProgressBar { Progress = goal.ProgressRatio, ProgressColor = Green },
                Text(goal.DueDate.HasValue ? L.F($"Target: {L.Date(goal.DueDate.Value)}") : L.T("No target date"), 13, Muted), Text(guidance, 14, Muted));
            body.Add(Card(WithActions(details, ActionGrid(Button(L.T("Add savings"), () => Contribute(goal), true),
                Button(L.T("Edit goal"), () => Edit(goal))), 655, 330)));
        }
        var history = _service.Movements.OrderByDescending(m => m.Date).ThenByDescending(m => m.CreatedAt).ToArray();
        if (history.Length > 0) body.Add(Text(L.T("Recent contributions"), 20, bold: true));
        _historyStart = Math.Clamp(_historyStart, 0, Math.Max(0, (history.Length - 1) / 10 * 10));
        foreach (var movement in history.Skip(_historyStart).Take(10))
        {
            var assign = Button(L.T("Choose accounts"), () => Assign(movement));
            assign.IsVisible = movement.TransactionId == null;
            var account = movement.ReservedInAccount ? movement.FromAccount : movement.ToAccount;
            var tint = AccountPresentation.Tint(AccountPresentation.Look(PersonalFinances.Instance.Profile,account));
            body.Add(Card(Text($"{movement.GoalName} · {Money(movement.AmountChf)}", 16, tint, true),
            Text($"{L.Date(movement.Date)} · {movement.Notes}", 13, Muted), assign, Button(L.T("Undo contribution"), async () => {
                if (!await DisplayAlertAsync(L.T("Undo contribution?"), L.T("This removes the contribution from the goal's saved balance."), L.T("Undo"), L.T("Cancel"))) return;
                _service.DeleteMovement(movement.Id); CheckSaved(); Render();
            })));
        }
        var pages = new PagingFooter(); pages.UpdateRange(_historyStart, Math.Min(10, history.Length - _historyStart), history.Length);
        pages.PageRequested += delta => { _historyStart += delta * 10; Render(); }; body.Add(pages);
        PageBody = Scroll(body);
    }
    private async Task Assign(SavingsGoalMovement movement)
    {
        var form = new FinanceFormPage(L.T("Choose accounts"));
        var from = new PayingAccountField(movement.FromAccount, label: "From account");
        var to = new PayingAccountField(movement.ToAccount, label: "To account");
        var mode = new Picker { ItemsSource = new[] { L.T("Reserve in this account"), L.T("Transfer to another account") },
            SelectedIndex = movement.ReservedInAccount || movement.FromAccount == movement.ToAccount ? 0 : 1 };
        to.IsVisible = mode.SelectedIndex == 1;
        mode.SelectedIndexChanged += (_, _) => to.IsVisible = mode.SelectedIndex == 1;
        form.Form.Add(Text($"{movement.GoalName} · {Money(movement.AmountChf)} · {L.Date(movement.Date)}", 16));
        form.Form.Add(Field(L.T("How are you saving?"), mode)); form.Form.Add(from); form.Form.Add(to);
        form.Finish(async () => {
            if (!ReferenceEquals(_service, SavingsGoalService.Instance)) throw new InvalidOperationException(L.T("Reopen the contribution and check the accounts."));
            _service.AssignAccounts(movement, from.Read(), mode.SelectedIndex == 1 ? to.Read() : from.Read(), mode.SelectedIndex == 0);
            CheckSaved(); await Navigation.PopModalAsync(); Render();
        });
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
    private void CheckSaved() { if (!string.IsNullOrWhiteSpace(_service.LastError)) throw new IOException(_service.LastError); }
    private async Task Contribute(SavingsGoal goal)
    {
        if (!goal.FundedChf.HasValue) { await Edit(goal); return; }
        var form = new FinanceFormPage(L.F($"Save for {goal.Name}"));
        var amount = Entry("0.00", money: true);
        var date = new DatePicker { Format = L.Current.DateFormat, Date = DateTime.Today, TextColor = Ink };
        var source = new PayingAccountField(null, label: "From account");
        var destination = new PayingAccountField(null, label: "To account");
        var mode = new Picker { ItemsSource = new[] { L.T("Reserve in this account"), L.T("Transfer to another account") }, SelectedIndex = 0 };
        destination.IsVisible = false;
        mode.SelectedIndexChanged += (_, _) => destination.IsVisible = mode.SelectedIndex == 1;
        form.Form.Add(Field(L.T("How are you saving?"), mode));
        form.Form.Add(source); form.Form.Add(destination);
        form.Form.Add(Field(L.F($"Contribution ({L.Currency})"), amount, L.T("Record money you have already put aside. This is a savings transfer and does not create an expense."))); form.Form.Add(Field(L.T("Date"), date));
        form.Finish(async () => {
            var contributionDate = DateOnly.FromDateTime(date.Date ?? DateTime.Today);
            if (contributionDate > DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException(L.T("Use today's date or an earlier date for money already saved."));
            var from = source.Read();
            var transfer = mode.SelectedIndex == 1;
            var to = transfer ? destination.Read() : from;
            if (transfer && from == to) throw new ArgumentException(L.T("Choose two different accounts."));
            _service.AddMovement(goal.Id, contributionDate, ReadMoney(amount, "contribution", false), L.T("Savings contribution"),
                reservedInAccount: !transfer, fromAccount: from, toAccount: to);
            CheckSaved(); await Navigation.PopModalAsync(); Render();
        }, L.T("Record contribution"));
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
    private async Task Edit(SavingsGoal? goal)
    {
        var form = new FinanceFormPage(goal is null ? L.T("New savings goal") : L.T("Edit savings goal"));
        var name = Entry(L.T("What are you saving for?"), goal?.Name);
        var target = Entry("0.00", goal is null ? "" : Amount(goal.TargetChf), true);
        var balance = Entry("0.00", goal?.FundedChf is decimal funded ? Amount(funded) : goal is null ? "0.00" : "", true);
        var useDate = new Switch { IsToggled = goal?.DueDate.HasValue ?? true, OnColor = Green };
        var date = new DatePicker { Format = L.Current.DateFormat, Date = (goal?.DueDate ?? DateOnly.FromDateTime(DateTime.Today).AddYears(1)).ToDateTime(TimeOnly.MinValue), TextColor = Ink, IsVisible = useDate.IsToggled };
        useDate.Toggled += (_, e) => date.IsVisible = e.Value;
        form.Form.Add(Field(L.T("Goal name"), name)); form.Form.Add(Field(L.F($"Target ({L.Currency})"), target)); form.Form.Add(Field(L.F($"Already saved ({L.Currency})"), balance));
        form.Form.Add(Field(L.T("Set a target date"), useDate)); form.Form.Add(InputSurface.Wrap(date));
        form.Finish(async () => {
            if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException(L.T("Give the goal a name."));
            var result = _service.SaveGoal(goal?.Id, goal?.GoalCode ?? "", name.Text, goal?.GoalType ?? "Personal",
                ReadMoney(target, "target", false), ReadMoney(balance, "saved balance"), null,
                useDate.IsToggled ? DateOnly.FromDateTime(date.Date ?? DateTime.Today) : null, goal?.Notes ?? "");
            if (result is null) throw new InvalidOperationException(L.T("Could not save this goal."));
            CheckSaved(); await Navigation.PopModalAsync(); Render();
        });
        if (goal is not null) form.Form.Add(Button(L.T("Delete goal"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Delete savings goal?"), L.T("This removes the goal and its contribution history. Logged expenses remain."), L.T("Delete"), L.T("Cancel"))) return;
            _service.DeleteGoal(goal.Id); CheckSaved(); await Navigation.PopModalAsync(); Render();
        }));
        await Navigation.PushModalAsync(new NavigationPage(form));
    }
}

