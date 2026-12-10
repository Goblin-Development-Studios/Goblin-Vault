using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class MoneyReceivedView
{
    internal static string Label(MoneyInKind kind) => L.T(kind switch {
        MoneyInKind.Repayment => "Repayment", MoneyInKind.Gift => "Gift", _ => "Other"
    });


    public static async Task Edit(ContentPage owner, Action refresh, IncomingPayment? existing = null, Transaction? expense = null, OwedShare? share = null)
    {
        var user = AccountData.UserId;
        var currency = L.Currency;
        var store = PersonalFinances.Instance;
        var profile = store.Profile;
        var transactions = FinanceWorkspaceService.Instance.Transactions;
        var startingShare = share ?? profile.OwedShares.FirstOrDefault(s => s.Id == existing?.ShareId && s.ExpenseId == existing?.ExpenseId);
        var shareExpense = startingShare == null ? null : transactions.FirstOrDefault(t => t.Id == startingShare.ExpenseId);
        var form = new FinanceFormPage(L.T("Money received"));
        var accounts = new Guid?[] { null }.Concat(profile.FundAccounts.Select(a => (Guid?)a.Id)).ToArray();
        var account = new Picker { ItemsSource = new[] { profile.MainAccount?.Name ?? L.T("Everyday spending") }
            .Concat(profile.FundAccounts.Select(a => a.Name)).ToArray(), SelectedIndex = Array.IndexOf(accounts, existing != null ? existing.AccountId : (expense ?? shareExpense)?.AccountId) };
        var kinds = Enum.GetValues<MoneyInKind>();
        var kind = new Picker { ItemsSource = kinds.Select(Label).ToArray(), SelectedIndex = Array.IndexOf(kinds, existing?.Kind ?? MoneyInKind.Repayment) };
        var amount = Entry("0.00", existing != null ? Amount(existing.Amount) : share != null ? Amount(share.Remaining(profile)) : "", true);
        var date = new DatePicker { Date = existing?.Date.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today,
            Format = L.Current.DateFormat, MaximumDate = DateTime.Today };
        var note = Entry(L.T("Note (optional)"), existing?.Note); note.MaxLength = 300;
        var linked = expense?.Id ?? existing?.ExpenseId;
        var shares = profile.OwedShares.Where(s => (expense == null || s.ExpenseId == expense.Id) &&
            (s.Remaining(profile) > 0 || s.Id == startingShare?.Id))
            .OrderBy(s => s.Person, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var who = new Picker { ItemsSource = new[] { L.T("Unlinked") }.Concat(shares.Select(s => $"{s.Person} · {s.Reason} · {L.Money(s.Remaining(profile))}")).ToArray(),
            SelectedIndex = Array.FindIndex(shares, s => s.Id == startingShare?.Id) + 1 };
        var whoField = Field(L.T("Tracked share"), who);
        OwedShare? SelectedShare() => who.SelectedIndex > 0 ? shares[who.SelectedIndex - 1] : null;
        Guid? PurchaseId() => SelectedShare() is { } chosen ? chosen.ExpenseId : linked;
        var category = new Picker();
        var categoryField = Field(L.T("Repayment category"), category);
        Guid?[] categoryIds = [];
        Guid? categoryPref = existing?.RepaymentCategoryId;
        var changingCategory = false;
        var purchase = expense == null ? new PurchasePicker(linked, id => { linked = id; ShowCategories(); }) : null;
        var source = expense != null ? Text($"{L.T("Repayment for")} {expense.CounterpartyDisplay} · {expense.AmountDisplay}", 16, bold: true) : null;
        void ShowCategories()
        {
            var original = transactions.FirstOrDefault(t => t.Id == PurchaseId());
            var groups = original == null ? [] : ProductSpending.Groups(original)
                .Select(g => (Id: PeriodBudgets.CategoryFor(profile, g), g.CategoryName)).Where(g => g.Id.HasValue).DistinctBy(g => g.Id).ToArray();
            changingCategory = true;
            categoryIds = new Guid?[] { null }.Concat(groups.Select(g => g.Id)).ToArray();
            category.ItemsSource = new[] { L.T("Across purchase categories") }.Concat(groups.Select(g => L.T(g.CategoryName))).ToArray();
            category.SelectedIndex = Math.Max(0, Array.IndexOf(categoryIds, categoryPref));
            changingCategory = false;
            categoryField.IsVisible = kind.SelectedIndex == Array.IndexOf(kinds, MoneyInKind.Repayment) && groups.Length > 1;
        }
        category.SelectedIndexChanged += (_, _) => { if (!changingCategory && category.SelectedIndex >= 0) categoryPref = categoryIds[category.SelectedIndex]; };
        void ShowLinks()
        {
            var repaying = kind.SelectedIndex == Array.IndexOf(kinds, MoneyInKind.Repayment);
            whoField.IsVisible = repaying && shares.Length > 0;
            if (purchase != null) purchase.IsVisible = repaying && SelectedShare() == null;
            if (source != null) source.IsVisible = repaying;
            ShowCategories();
        }
        who.SelectedIndexChanged += (_, _) => ShowLinks();
        kind.SelectedIndexChanged += (_, _) => ShowLinks();
        form.Form.Add(whoField);
        if (purchase != null) form.Form.Add(purchase);
        if (source != null) form.Form.Add(source);
        form.Form.Add(categoryField);
        ShowLinks();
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
            var isRepayment = reason == MoneyInKind.Repayment;
            store.SaveMoneyIn(new(id, accounts[account.SelectedIndex], DateOnly.FromDateTime(bankDate), received, reason,
                note.Text?.Trim() ?? "", isRepayment ? PurchaseId() : null) {
                    ShareId = isRepayment ? SelectedShare()?.Id : null,
                    RepaymentCategoryId = categoryField.IsVisible && category.SelectedIndex >= 0 ? categoryIds[category.SelectedIndex] : null
                }, existing);
            await Close();
        });
        if (existing != null) form.Form.Add(Button(L.T("Delete"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Money received"), L.T("Remove this incoming payment from your balances?"), L.T("Delete"), L.T("Cancel"))) return;
            CheckOwner(); store.DeleteMoneyIn(existing); await Close();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
