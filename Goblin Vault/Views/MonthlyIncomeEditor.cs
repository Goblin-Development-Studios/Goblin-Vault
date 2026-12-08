using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class MonthlyIncomeEditor
{
    private sealed class Draft(MonthlyIncomeEntry original, Entry amount, Entry note)
    {
        public MonthlyIncomeEntry Original { get; } = original;
        public Entry Amount { get; } = amount;
        public Entry Note { get; } = note;
        public bool Changed, Reset;
    }

    public static async Task Open(Page owner, DateOnly date, Action refresh, Guid? itemId = null)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var store = PersonalFinances.Instance;
        var rows = MonthlyIncome.ForMonth(store.Profile, month).Where(i => itemId is null || i.ItemId == itemId).ToArray();
        var form = new FinanceFormPage(L.F($"Income · {L.Month(month)}"));
        form.SetPageInfo(L.T("Adjust income for this month only. Your usual income in Settings and all other months stay unchanged."));
        if (rows.Length == 0)
        {
            form.Form.Add(Text(L.T("Add your usual income in Settings → Monthly planning → Income first.")));
            form.Form.Add(Button(L.T("Close"), () => form.Navigation.PopModalAsync()));
        }
        else
        {
            var drafts = new List<Draft>();
            foreach (var row in rows)
            {
                var amount = Entry("", Amount(row.Amount), true);
                amount.AutomationId = $"month-income-{row.ItemId:N}";
                var note = Entry(L.T("e.g. Sick days or military service"), row.Note);
                note.MaxLength = 300;
                var draft = new Draft(row, amount, note); drafts.Add(draft);
                var status = Text(L.T(row.IsAdjusted ? "Adjusted for this month" : "Using usual income"), 13, Muted);
                void Changed() { draft.Changed = true; draft.Reset = false; status.Text = L.T("Adjusted for this month"); }
                amount.TextChanged += (_, _) => Changed(); note.TextChanged += (_, _) => Changed();
                var reset = Button(L.T("Use usual income"), () => {
                    amount.Text = Amount(row.DefaultAmount); note.Text = "";
                    draft.Changed = true; draft.Reset = true; status.Text = L.T("Using usual income");
                    return Task.CompletedTask;
                });
                reset.AutomationId = $"reset-income-{row.ItemId:N}";
                form.Form.Add(Card(Text(row.Name, 22, bold: true), IncomeVisibility.Protect(Text(L.F($"Usual income: {L.Money(row.DefaultAmount)}"), 14, Muted), L.F($"Usual income: {IncomeVisibility.Mask}")),
                    status, Field(L.F($"Income for {L.Month(month, "MMMM")} ({L.Currency})"), IncomeVisibility.IncomeInput(amount, $"month-visibility-{row.ItemId:N}")),
                    Field(L.T("Note (optional)"), note), reset));
            }
            form.Finish(async () => {
                var changed = drafts.Where(d => d.Changed).ToArray();
                // Do not silently overwrite an account update received while the
                // user was editing a monthly amount in this form.
                var current = MonthlyIncome.ForMonth(store.Profile, month);
                if (changed.Any(d => current.SingleOrDefault(i => i.ItemId == d.Original.ItemId) != d.Original))
                    throw new InvalidOperationException(L.T("This income changed while you were editing. Reopen the month to see the latest values."));
                var edits = changed.Select(d => new IncomeMonthChange(d.Original.ItemId,
                    d.Reset ? null : ReadMoney(d.Amount, "income"), d.Note.Text ?? "")).ToArray();
                store.SaveIncomeMonth(month, edits);
                await form.Navigation.PopModalAsync(); refresh();
            }, L.T("Save for this month"));
        }
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
