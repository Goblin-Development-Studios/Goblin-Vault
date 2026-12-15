using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed record PurchaseOccurrence(RecurringExpense Plan, DateOnly Due);

public sealed class RecurringExpensesPage : FinancePage
{
    protected override string SectionRoute => "recurring";
    private readonly RecurringExpenseStore _store = RecurringExpenseStore.Current;
    private readonly string _account = AccountData.UserId;

    public RecurringExpensesPage()
    {
        Prepare(this, L.T("Recurring expenses"));
        RefreshWithAccount(this, Render);
    }

    protected override void OnAppearing() { base.OnAppearing(); Render(); }

    private void Render()
    {
        if (_account != AccountData.UserId) return;
        var workspace = FinanceWorkspaceService.Instance;
        var body = Body();
        Prepare(this, L.T("Recurring expenses"));
        if (_store.Error.Length > 0) { body.Add(Text(_store.Error, 15)); PageBody = Scroll(body); return; }
        var logged = RecurringExpense.LoggedIds(workspace.Transactions);
        var addRecurring = Button(L.T("Add recurring expense"), () => ExpenseEditor.Open(this, Render, scheduleOnly: true), true);
        addRecurring.AutomationId = "add-recurring-expense";
        body.Add(WithActions(Text(L.T("Recurring expenses"), 23, bold: true), addRecurring));
        GettingStartedPage.OfferTopic(body, "add-recurring-expense");
        if (_store.Plans.Count == 0) body.Add(Text(L.T("Choose Repeat on an expense to plan your next purchase."), 15, Muted));
        foreach (var (plan, next) in _store.Plans.Select(p => (Plan: p, Due: p.Next(logged))).OrderBy(p => p.Due).ThenBy(p => p.Plan.Merchant))
        {
            if (next is not DateOnly due) continue;
            var occurrence = new PurchaseOccurrence(plan, due);
            var products = string.Join(" · ", plan.Items.Select(i => i.ProductName));
            var tint = AccountPresentation.Tint(AccountPresentation.Look(PersonalFinances.Instance.Profile,plan.AccountId));
            var details = Stack(AccountPresentation.WithGroup(Text(products.Length > 0 ? products : plan.Merchant,18,tint,true),
                tint,AccountPresentation.Shared(plan.AccountId)));
            if (products.Length > 0) details.Add(Text(plan.Merchant, 14, Muted));
            details.Add(Text(L.F($"{ScheduleEditor.Describe(plan.Pattern ?? new(plan.Frequency))} · estimated {L.Money(plan.AmountChf)}"), 15));
            details.Add(Text(L.F($"Next purchase on {L.Date(due)}"), 15));
            var actions = ActionGrid(Button(L.T("Log purchase"), () => ExpenseEditor.Open(this, Render, occurrence: occurrence), true),
                Button(L.T("Skip once"), async () => {
                    if (!await DisplayAlertAsync(L.T("Skip this purchase?"), L.F($"{plan.Merchant} · {L.Date(due)}"), L.T("Skip once"), L.T("Cancel"))) return;
                    if (_account != AccountData.UserId) return;
                    var currentIds = RecurringExpense.LoggedIds(workspace.Transactions);
                    if (plan.Next(currentIds) == due) _store.Change(plan, plan with { SkippedThrough = due });
                    Render();
                }));
            var schedule = ActionGrid(Button(L.T("Edit schedule"), () => ExpenseEditor.Open(this, Render, occurrence: occurrence, scheduleOnly: true)),
                Button(L.T("Stop repeating"), async () => {
                    if (!await DisplayAlertAsync(L.T("Stop repeating?"), L.T("Your logged purchases will stay in Activity → Expenses."), L.T("Stop repeating"), L.T("Cancel"))) return;
                    if (_account != AccountData.UserId) return;
                    _store.Change(plan, null); Render();
                }));
            body.Add(Card(WithActions(details, Stack(actions, schedule), 690, 370)));
        }
        PageBody = Scroll(body);
    }
}
