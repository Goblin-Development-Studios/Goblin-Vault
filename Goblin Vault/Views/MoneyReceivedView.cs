using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class MoneyReceivedView
{
    private static string Label(MoneyInKind kind) => L.T(kind switch {
        MoneyInKind.Repayment => "Repayment", MoneyInKind.Gift => "Gift", _ => "Other"
    });

    public static async Task History(ContentPage owner, DateOnly month)
    {
        var page = new FinanceFormPage(L.T("Money received"));
        void Render()
        {
            var profile = PersonalFinances.Instance.Profile;
            var ledger = new ExpensePeriodLedger(profile);
            page.Form.Clear();
            page.Form.Add(PeriodNavigation(L.Month(month), () => Move(-1), () => Move(1)));
            page.Form.Add(Button(L.T("Add money received"), () => Edit(page, Render), true));
            var rows = profile.IncomingPayments.Where(p => ledger.MonthForDate(p.Date) == month)
                .OrderByDescending(p => p.Date).ThenBy(p => p.Id).ToArray();
            if (rows.Length == 0) page.Form.Add(Text(L.T("No incoming payments this period."), 15, Muted));
            var list = Stack();
            var footer = new PagingFooter();
            page.Form.Add(list); page.Form.Add(footer);
            var start = 0;
            void ShowPage()
            {
                list.Clear();
                foreach (var payment in rows.Skip(start).Take(10))
                {
                    var account = profile.FundAccounts.FirstOrDefault(a => a.Id == payment.AccountId)?.Name
                        ?? profile.MainAccount?.Name ?? L.T("Everyday spending");
                    var row = Stack(Text($"{Label(payment.Kind)} · +{L.Money(payment.Amount)}", 17, Green, true),
                        Text($"{L.Date(payment.Date)} · {account}", 14, Muted));
                    if (payment.Note.Length > 0) row.Add(Text(payment.Note, 15));
                    row.Add(Button(L.T("Edit"), () => Edit(page, Render, payment)));
                    list.Add(Card(row));
                }
                footer.UpdateRange(start, Math.Min(10, rows.Length - start), rows.Length);
            }
            footer.PageRequested += delta => { start += delta * 10; ShowPage(); };
            ShowPage();
        }
        Task Move(int delta) { month = month.AddMonths(delta); Render(); return Task.CompletedTask; }
        page.Appearing += (_, _) => Render();
        RefreshWithAccount(page, Render);
        await owner.Navigation.PushModalAsync(new NavigationPage(page));
    }

    public static async Task Edit(ContentPage owner, Action refresh, IncomingPayment? existing = null, Transaction? expense = null)
    {
        var user = AccountData.UserId;
        var currency = L.Currency;
        var store = PersonalFinances.Instance;
        var profile = store.Profile;
        var form = new FinanceFormPage(L.T("Money received"));
        var accounts = new Guid?[] { null }.Concat(profile.FundAccounts.Select(a => (Guid?)a.Id)).ToArray();
        var account = new Picker { ItemsSource = new[] { profile.MainAccount?.Name ?? L.T("Everyday spending") }
            .Concat(profile.FundAccounts.Select(a => a.Name)).ToArray(), SelectedIndex = Array.IndexOf(accounts, existing?.AccountId ?? expense?.AccountId) };
        var kinds = Enum.GetValues<MoneyInKind>();
        var kind = new Picker { ItemsSource = kinds.Select(Label).ToArray(), SelectedIndex = Array.IndexOf(kinds, existing?.Kind ?? MoneyInKind.Repayment) };
        var amount = Entry("0.00", existing == null ? "" : Amount(existing.Amount), true);
        var date = new DatePicker { Date = existing?.Date.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today,
            Format = L.Current.DateFormat, MaximumDate = DateTime.Today };
        var note = Entry(L.T("Note (optional)"), existing?.Note); note.MaxLength = 300;
        var linked = expense?.Id ?? existing?.ExpenseId;
        var original = expense ?? FinanceWorkspaceService.Instance.Transactions.FirstOrDefault(t => t.Id == linked);
        if (expense == null)
        {
            var choices = FinanceWorkspaceService.Instance.Transactions.Where(t => t.ReviewStatus == ReviewStatus.Approved)
                .OrderByDescending(t => t.Date).ToArray();
            var filter = new SearchBar { Placeholder = L.T("Find a purchase") };
            var picker = new Picker { Title = L.T("Repayment for") };
            var options = choices;
            void Filter()
            {
                var query = filter.Text?.Trim() ?? "";
                options = choices.Where(t => t.Id == linked || t.CounterpartyDisplay.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    t.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(50).ToArray();
                if (original != null && linked == original.Id && !options.Contains(original)) options = [original, .. options];
                var keep = linked;
                picker.ItemsSource = new[] { L.T("Unlinked") }.Concat(options.Select(t => $"{L.Date(t.Date)} · {t.CounterpartyDisplay} · {t.AmountDisplay}")).ToArray();
                picker.SelectedIndex = Array.FindIndex(options, t => t.Id == keep) + 1;
            }
            filter.TextChanged += (_, _) => Filter(); Filter();
            picker.SelectedIndexChanged += (_, _) => linked = picker.SelectedIndex > 0 ? options[picker.SelectedIndex - 1].Id : null;
            var match = Stack(filter, picker); form.Form.Add(match);
            void ShowMatch() => match.IsVisible = kinds[kind.SelectedIndex] == MoneyInKind.Repayment;
            kind.SelectedIndexChanged += (_, _) => ShowMatch(); ShowMatch();
        }
        else if (original != null)
        {
            var source = Text($"{L.T("Repayment for")} {original.CounterpartyDisplay} · {original.AmountDisplay}", 16, bold: true);
            form.Form.Add(source);
            kind.SelectedIndexChanged += (_, _) => source.IsVisible = kind.SelectedIndex == Array.IndexOf(kinds, MoneyInKind.Repayment);
        }
        form.Form.Add(Field(L.F($"Amount received ({L.Currency})"), amount));
        form.Form.Add(Field(L.T("To account"), account)); form.Form.Add(Field(L.T("Reason"), kind));
        form.Form.Add(Field(L.T("Date received"), date)); form.Form.Add(Field(L.T("Note (optional)"), note));
        void CheckOwner()
        {
            if (user != AccountData.UserId || currency != L.Currency)
                throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
        }
        async Task Close() { await form.Navigation.PopModalAsync(); refresh(); }
        var id = existing?.Id ?? Guid.NewGuid();
        form.Finish(async () => {
            CheckOwner();
            var reason = kinds[kind.SelectedIndex];
            var received = ReadMoney(amount, "deposit", false);
            if (account.SelectedIndex < 0 || date.Date is not DateTime bankDate)
                throw new ArgumentException(L.T("Check the receiving account, date and amount."));
            store.SaveMoneyIn(new(id, accounts[account.SelectedIndex], DateOnly.FromDateTime(bankDate), received, reason,
                note.Text?.Trim() ?? "", reason == MoneyInKind.Repayment ? linked : null), existing);
            await Close();
        });
        if (existing != null) form.Form.Add(Button(L.T("Delete"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Money received"), L.T("Remove this incoming payment from your balances?"), L.T("Delete"), L.T("Cancel"))) return;
            CheckOwner(); store.DeleteMoneyIn(existing); await Close();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
