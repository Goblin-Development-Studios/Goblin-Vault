using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class MonthlyFixedCostEditor
{
    internal static string InvoiceDetails(MonthlyFixedCostEntry charge, DateOnly month)
    {
        var due = charge.DueDate(month) is DateOnly day ? L.F($"Due {L.Date(day)}") : L.F($"Due in {L.Month(month)}");
        return charge.BillsPreviousMonth ? L.F($"Invoice for {L.Month(charge.InvoiceMonth(month))}") + " · " + due : due;
    }

    internal static Task ChoosePayment(Page owner, DateOnly today, Action refresh, bool subscriptions = false)
    {
        var store = PersonalFinances.Instance;
        var form = new FinanceFormPage(L.T("Pay a bill by due month"));
        var selector = new MonthSelector(today);
        var choices = Stack();
        form.Form.Add(Field(L.T("Due month"), selector));
        form.Form.Add(choices);
        void Render()
        {
            choices.Clear();
            var month = selector.Value;
            var bills = MonthlyFixedCosts.ForMonth(store.Profile, month)
                .Where(c => c.IsSubscription == subscriptions && c.Amount > 0 && !store.IsFixedCostPaid(c.ItemId, month)).OrderBy(c => c.Name);
            foreach (var bill in bills)
                choices.Add(Button($"{bill.Name} · {L.Money(bill.Amount)}\n{InvoiceDetails(bill, month)}", () => {
                    if (store != PersonalFinances.Instance || store.IsFixedCostPaid(bill.ItemId, month))
                        throw new InvalidOperationException(L.T("This fixed cost changed while you were editing. Reopen the month to see the latest values."));
                    return PaymentDate(form, bill.ItemId, month, () => { Render(); refresh(); });
                }));
            if (choices.Count == 0) choices.Add(Text(L.T(subscriptions ? "No subscriptions due this month." : "No unpaid fixed bills due this month."), 14, Muted));
        }
        selector.MonthChanged += (_, _) => Render();
        Render();
        return owner.Navigation.PushModalAsync(new NavigationPage(form));
    }

    public static Task PaymentDate(Page owner, Guid itemId, DateOnly month, Action refresh)
    {
        var store = PersonalFinances.Instance;
        var charge = MonthlyFixedCosts.ForMonth(store.Profile, month).Single(r => r.ItemId == itemId);
        var key = FixedCostStatus.Key(itemId, month);
        FixedCostStatus? Status() => store.Profile.FixedCostStatuses.SingleOrDefault(s => s.Id == key);
        var original = Status();
        var isPaid = original?.Paid == true;
        var form = new FinanceFormPage(L.T(isPaid ? "Edit payment date" : "Mark paid"));
        var today = DateTime.Today;
        var picker = new DatePicker { MaximumDate = today, Format = L.Current.DateFormat, AutomationId = "fixed-cost-payment-date",
            Date = original?.PaidOn?.ToDateTime(TimeOnly.MinValue) ??
                (!isPaid && month.Year == today.Year && month.Month == today.Month ? today : (DateTime?)null) };
        form.Form.Add(Text(charge.Name, 20, bold: true));
        form.Form.Add(Text(InvoiceDetails(charge, month), 16));
        form.Form.Add(Text(L.Money(charge.Amount), 18));
        form.Form.Add(Field(L.T("Date paid"), picker));
        async Task Save(bool paid)
        {
            if (store != PersonalFinances.Instance || Status() != original || !MonthlyFixedCosts.ForMonth(store.Profile, month).Contains(charge))
                throw new InvalidOperationException(L.T("This fixed cost changed while you were editing. Reopen the month to see the latest values."));
            if (paid && picker.Date == null) throw new ArgumentException(L.T("Choose today or an earlier payment date."));
            store.SetFixedCostPaid(itemId, month, paid, paid ? DateOnly.FromDateTime(picker.Date!.Value) : null);
            await form.Navigation.PopModalAsync(); refresh();
        }
        form.Finish(() => Save(true), L.T(isPaid ? "Save" : "Mark paid"));
        if (isPaid) form.Form.Add(Button(L.T("Undo payment"), () => Save(false)));
        return owner.Navigation.PushModalAsync(new NavigationPage(form));
    }

    private sealed class Draft(MonthlyFixedCostEntry original, Entry amount, Entry note)
    {
        public MonthlyFixedCostEntry Original { get; } = original;
        public Entry Amount { get; } = amount;
        public Entry Note { get; } = note;
        public PayingAccountField Source { get; } = new(original.AccountId);
        public bool Changed, Reset;
    }

    public static async Task Open(Page owner, DateOnly date, Action refresh, Guid? itemId = null, bool subscriptions = false)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var store = PersonalFinances.Instance;
        var rows = MonthlyFixedCosts.ForMonth(store.Profile, month).Where(i => itemId is null ? i.IsSubscription == subscriptions : i.ItemId == itemId).ToArray();
        if (itemId != null) subscriptions = rows.FirstOrDefault()?.IsSubscription == true;
        var form = new FinanceFormPage((subscriptions ? L.T("Subscriptions") : L.T("Fixed costs")) + " · " + L.Month(month));
        form.SetPageInfo(L.T("This change only affects the selected invoice. The usual price stays the same."));
        if (rows.Length == 0)
        {
            form.Form.Add(Text(L.T(subscriptions ? "No subscriptions due this month." : "Add your usual costs under Plans → Fixed costs first.")));
            form.Form.Add(Button(L.T("Close"), () => form.Navigation.PopModalAsync()));
        }
        else
        {
            var drafts = new List<Draft>();
            foreach (var row in rows)
            {
                var amount = Entry("", Amount(row.Amount), true);
                amount.AutomationId = $"month-fixed-cost-{row.ItemId:N}";
                var note = Entry(L.T("e.g. One-off discount or extra charge"), row.Note);
                note.MaxLength = 300;
                var draft = new Draft(row, amount, note); drafts.Add(draft);
                var status = Text(L.T(row.IsAdjusted ? "Adjusted for this month" : "Using usual amount"), 13, Muted);
                void Changed() { draft.Changed = true; draft.Reset = false; status.Text = L.T("Adjusted for this month"); }
                amount.TextChanged += (_, _) => Changed(); note.TextChanged += (_, _) => Changed();
                var reset = Button(L.T("Use usual amount"), () => {
                    amount.Text = Amount(row.DefaultAmount); note.Text = "";
                    draft.Changed = true; draft.Reset = true; status.Text = L.T("Using usual amount");
                    return Task.CompletedTask;
                });
                reset.AutomationId = $"reset-fixed-cost-{row.ItemId:N}";
                form.Form.Add(Card(Text(row.Name, 22, bold: true), Text(InvoiceDetails(row, month), 14, Muted), Text(L.F($"Usual amount: {L.Money(row.DefaultAmount)}"), 14, Muted),
                    status, Field(L.F($"Amount for {L.Month(month, "MMMM")} ({L.Currency})"), amount),
                    draft.Source, Field(L.T("Note (optional)"), note), reset));
            }
            form.Finish(async () => {
                var changed = drafts.Where(d => d.Changed || d.Source.Read() != d.Original.AccountId).ToArray();
                // Do not silently overwrite an account update received while the
                // user was editing a monthly amount in this form.
                var current = MonthlyFixedCosts.ForMonth(store.Profile, month);
                if (store != PersonalFinances.Instance || changed.Any(d => current.SingleOrDefault(i => i.ItemId == d.Original.ItemId) != d.Original))
                    throw new InvalidOperationException(L.T("This fixed cost changed while you were editing. Reopen the month to see the latest values."));
                var edits = changed.Select(d => new FixedCostMonthChange(d.Original.ItemId,
                    d.Reset || (!d.Changed && !d.Original.IsAdjusted) ? null : ReadMoney(d.Amount, "fixed cost"), d.Note.Text ?? "",
                    d.Source.Read() != d.Original.AccountId, d.Source.Read())).ToArray();
                store.SaveFixedCostMonth(month, edits);
                await form.Navigation.PopModalAsync(); refresh();
            }, L.T("Save for this month"));
            if (itemId is Guid id && rows.Single().Amount > 0)
            {
                var original = rows.Single();
                var paid = store.Profile.FixedCostStatuses.FirstOrDefault(s => s.ItemId == id && s.Month == month);
                var remove = Button(L.T("Delete this occurrence"), async () => {
                    if (!await form.DisplayAlertAsync(L.T("Delete this occurrence"),
                        L.F($"Remove {original.Name} ({L.Money(original.Amount)}) for {L.Month(month)} and clear its paid mark? Other invoices stay unchanged."),
                        L.T("Delete this occurrence"), L.T("Cancel"))) return;
                    if (store != PersonalFinances.Instance || !MonthlyFixedCosts.ForMonth(store.Profile, month).Contains(original)
                        || store.Profile.FixedCostStatuses.FirstOrDefault(s => s.ItemId == id && s.Month == month) != paid)
                        throw new InvalidOperationException(L.T("This fixed cost changed while you were editing. Reopen the month to see the latest values."));
                    store.SaveFixedCostMonth(month, [new(id, 0)]);
                    await form.Navigation.PopModalAsync(); refresh();
                });
                remove.AutomationId = "delete-fixed-cost-occurrence";
                form.Form.Add(remove);
            }
        }
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
