using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class AccountStatementView
{
    internal static async Task Open(Page owner, Guid? account)
    {
        var user = AccountData.UserId;
        bool broker = account.HasValue && PersonalFinances.Instance.Profile.FundAccounts.Any(a => a.Id == account && a.Investment);
        var form = new FinanceFormPage(L.T(broker ? "Cash activity" : "Account activity"));
        var store = PersonalFinances.Instance;
        var asOf = new DatePicker { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
        var bank = Entry("0.00", money: true); bank.Keyboard = Keyboard.Text;
        var result = Text("", 16, bold: true);
        var entries = Stack();
        var footer = new PagingFooter();
        var tint = AccountPresentation.Tint(AccountPresentation.Look(store.Profile,account));
        var amt = Text("", 22, tint, true);
        var page = 0;
        IReadOnlyList<StatementLine> rows = [];
        void Compare()
        {
            result.Text = L.TryMoney(bank.Text, out var value) && rows.Count > 0
                ? L.F($"Difference from bank · {L.Money(value - rows[^1].Balance)}") : "";
        }
        void Show()
        {
            entries.Clear();
            var shown = rows.Reverse().Skip(page * 10).Take(10).ToArray();
            foreach (var line in shown)
            {
                var row = line.Entry;
                var date = row.Date == DateOnly.MinValue ? "" : L.Date(row.Date) + " · ";
                entries.Add(Card(Text(row.Name, 16, tint, true),
                    Text(date + (row.Change > 0 ? "+" : "") + L.Money(row.Change), 15),
                    Text(L.F($"Balance · {L.Money(line.Balance)}"), 14, Muted)));
            }
            footer.UpdateRange(page * 10, shown.Length, rows.Count);
        }
        void Reload()
        {
            rows = AccountActivity.Lines(store.Profile, account, DateOnly.FromDateTime(asOf.Date ?? DateTime.Today),
                FinanceWorkspaceService.Instance.Transactions, PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements);
            if (rows.Count > 0 && Community.Current.Owned(account) is { Edits.Count: > 0 } room &&
                Community.Source(account) is { } source)
                rows = source.Apply(room.Edits).Activity(rows[0],DateOnly.FromDateTime(asOf.Date ?? DateTime.Today));
            amt.Text = rows.Count > 0 ? L.Money(rows[^1].Balance) : L.T("Before the opening statement");
            page = 0; Compare(); Show();
        }
        bank.TextChanged += (_, _) => Compare(); asOf.DateSelected += (_, _) => Reload();
        footer.PageRequested += step => { page += step; Show(); };
        form.Form.Add(Field(L.T("Statement balance date"), asOf));
        form.Form.Add(AccountPresentation.WithGroup(amt,tint,AccountPresentation.Shared(account)));
        var original = account == null ? store.Profile.MainAccount?.StatementCurrency : store.Profile.FundAccounts.FirstOrDefault(a => a.Id == account)?.StatementCurrency;
        if (original != null)
            form.Form.Add(Text(L.F($"Opening statement · {original.Currency} {L.Number(original.Amount)} · FX {original.LedgerRate:G8} on {L.Date(original.RateDate)}"), 14, Muted));
        form.Form.Add(Field(L.F($"Check against my bank ({L.Currency})"), bank)); form.Form.Add(result);
        form.Form.Add(Button(L.T("Compare bank CSV"), async () => {
            var presets = TransactionImportService.Instance.Presets;
            var name = await form.DisplayActionSheetAsync(L.T("Statement format"), L.T("Cancel"), null, presets.Select(s => s.Name).ToArray());
            var preset = presets.FirstOrDefault(p => p.Name == name);
            if (preset == null) return;
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = L.T("Compare bank CSV") });
            if (file == null || user != AccountData.UserId) return;
            using var stream = await file.OpenReadAsync();
            var (bankRows, skipped) = await TransactionImportService.ReadStatement(stream, preset);
            if (user != AccountData.UserId) return;
            var ledger = rows.Skip(1).Select(r => r.Entry).ToLookup(r => (r.Date, r.Change));
            var groups = bankRows.ToLookup(r => (r.Date, r.Change));
            var report = new FinanceFormPage(L.T("Compare bank CSV"));
            var list = Stack(); var pager = new PagingFooter(); var index = 0;
            void PageRows()
            {
                list.Clear();
                foreach (var r in bankRows.Skip(index).Take(10))
                {
                    var key = (r.Date, r.Change);
                    var matches = ledger[key].ToArray();
                    var label = matches.Length == 0 ? L.T("No matching posting") :
                        matches.Length == 1 && groups[key].Count() == 1 ? L.T("Date and amount match") : L.T("Multiple possible matches");
                    list.Add(Card(Text(r.Name, 15, bold: true), Text($"{L.Date(r.Date)} · {L.Money(r.Change)}", 14),
                        Text(label, 14, Green), Text(string.Join(" · ", matches.Select(m => m.Name).Distinct()), 13, Muted)));
                }
                pager.UpdateRange(index, Math.Min(10, bankRows.Count - index), bankRows.Count);
            }
            report.Form.Add(Text(L.F($"{bankRows.Count} statement rows · {skipped} unreadable rows"), 15));
            report.Form.Add(list); report.Form.Add(pager);
            pager.PageRequested += step => { index += 10 * step; PageRows(); }; PageRows();
            await form.Navigation.PushModalAsync(new NavigationPage(report));
        }));
        form.Form.Add(entries); form.Form.Add(footer); Reload();
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
