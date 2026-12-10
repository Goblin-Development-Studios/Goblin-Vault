using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class OwedSharesView
{
    public static async Task Open(ContentPage owner, Transaction? expense = null)
    {
        var page = new FinanceFormPage(L.T("Owed to me"));
        void Render() => Populate(page, page.Form, Render, expense);
        page.Appearing += (_, _) => Render();
        RefreshWithAccount(page, Render);
        await owner.Navigation.PushModalAsync(new NavigationPage(page));
    }

    internal static void Populate(ContentPage page, VerticalStackLayout form, Action Render, Transaction? expense = null)
    {
        var profile = PersonalFinances.Instance.Profile;
        var shares = profile.OwedShares.Where(s => expense == null || s.ExpenseId == expense.Id)
            .OrderBy(s => s.Person, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Reason).ToArray();
        var totals = shares.ToDictionary(s => s.Id, s => s.Remaining(profile));
        form.Clear();
        if (expense != null) form.Add(Text($"{expense.CounterpartyDisplay} · {expense.AmountDisplay}", 17, bold: true));
        var total = Text(L.F($"Outstanding · {L.Money(totals.Values.Sum())}"), 22, Colors.White, true);
        var add = Button(L.T("Add a share"), () => Edit(page, Render, expense), true);
        add.AutomationId = "add-owed-share";
        OnDarkCard(add);
        form.Add(BalanceCard(WithActions(total, add)));
        if (shares.Length == 0) form.Add(Text(L.T("No shares tracked yet."), 15, Muted));
        void Show(VerticalStackLayout body, IEnumerable<OwedShare> entries)
        {
            foreach (var person in entries.GroupBy(s => s.Person, StringComparer.CurrentCultureIgnoreCase))
            {
                var block = Stack(Text(person.Key, 18, bold: true));
                if (person.Count() > 1) block.Add(Text(L.F($"Outstanding · {L.Money(person.Sum(s => totals[s.Id]))}"), 16, Green, true));
                foreach (var share in person)
                {
                    block.Add(new BoxView { Color = Line, HeightRequest = 1 });
                    var details = Stack(Text(share.Reason, 16, bold: true),
                        Text(L.F($"Received {L.Money(share.Received(profile))} of {L.Money(share.Amount)}"), 14, Muted));
                    details.Spacing = 4;
                    var edit = Button(L.T("Edit share"), () => Edit(page, Render, expense, share));
                    if (totals[share.Id] > 0)
                    {
                        details.Add(Text(L.F($"Still owed · {L.Money(totals[share.Id])}"), 16, Green, true));
                        block.Add(WithActions(details, ActionGrid(Button(L.T("Record a repayment"), () => MoneyReceivedView.Edit(page, Render, share: share)), edit), 680, 385));
                    }
                    else block.Add(WithActions(details, edit));
                }
                body.Add(Card(block));
            }
        }
        Show(form, shares.Where(s => totals[s.Id] > 0));
        var settled = shares.Where(s => totals[s.Id] == 0).ToArray();
        AddArchive(form, settled.Length, body => Show(body, settled));
    }

    private static async Task Edit(ContentPage owner, Action refresh, Transaction? expense, OwedShare? existing = null)
    {
        var user = AccountData.UserId;
        var store = PersonalFinances.Instance;
        var form = new FinanceFormPage(L.T(existing == null ? "Add a share" : "Edit share"));
        var name = Entry(L.T("Person"), existing?.Person); name.MaxLength = 100;
        var reason = Entry(L.T("What was it for?"), existing?.Reason ?? expense?.CounterpartyDisplay); reason.MaxLength = 300;
        var amount = Entry("0.00", existing != null ? Amount(existing.Amount) : "", true);
        form.Form.Add(Field(L.T("Person"), name));
        form.Form.Add(Field(L.T("What was it for?"), reason));
        form.Form.Add(Field(L.F($"Share amount ({L.Currency})"), amount));
        var link = existing?.ExpenseId ?? expense?.Id;
        if (existing == null && expense == null)
            form.Form.Add(new PurchasePicker(null, id => link = id));
        void CheckOwner()
        {
            if (user != AccountData.UserId || !ReferenceEquals(store, PersonalFinances.Instance))
                throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
        }
        var id = existing?.Id ?? Guid.NewGuid();
        form.Finish(async () => {
            CheckOwner();
            if (link.HasValue && !FinanceWorkspaceService.Instance.Transactions.Any(t => t.Id == link && t.ReviewStatus == ReviewStatus.Approved) && existing == null)
                throw new InvalidOperationException(L.T("The linked purchase has changed."));
            store.SaveShare(new(id, name.Text?.Trim() ?? "", reason.Text?.Trim() ?? "", ReadMoney(amount, "share", false), link), existing);
            await form.Navigation.PopModalAsync(); refresh();
        });
        if (existing != null) form.Form.Add(Button(L.T("Remove share"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Remove share"), L.T("Stop tracking this share? Recorded repayments stay in your account."), L.T("Delete"), L.T("Cancel"))) return;
            CheckOwner(); store.DeleteShare(existing);
            await form.Navigation.PopModalAsync(); refresh();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
