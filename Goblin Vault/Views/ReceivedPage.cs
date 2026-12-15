using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class ReceivedPage : FinancePage
{
    protected override string SectionRoute => "received";
    private DateOnly? _selected;
    public ReceivedPage() => RefreshOnLedgerChanges(this, Render);

    private void Render()
    {
        Prepare(this, L.T("Activity"));
        var body = Body();
        var month = _selected ?? SpendingPeriod.For(PersonalFinances.Instance.Profile, DateOnly.FromDateTime(DateTime.Today)).ReportMonth;
        var profile = PersonalFinances.Instance.Profile;
        var ledger = new ExpensePeriodLedger(profile);
        body.Add(WithActions(PeriodNavigation(L.Month(month), () => Move(-1), () => Move(1)),
            Button(L.T("Add money received"), () => MoneyReceivedView.Edit(this, Render), true), 595));
        var rows = profile.IncomingPayments.Where(p => ledger.MonthForDate(p.Date) == month)
            .OrderByDescending(p => p.Date).ThenBy(p => p.Id).ToArray();
        if (rows.Length == 0) body.Add(Text(L.T("No incoming payments this period."), 15, Muted));
        var list = Stack();
        var footer = new PagingFooter();
        body.Add(list); body.Add(footer);
        var start = 0;
        void ShowPage()
        {
            list.Clear();
            foreach (var payment in rows.Skip(start).Take(10))
            {
                var account = profile.FundAccounts.FirstOrDefault(a => a.Id == payment.AccountId)?.Name
                    ?? profile.MainAccount?.Name ?? L.T("Everyday spending");
                var title = Text($"{L.T(payment.Reason)} · +{L.Money(payment.Amount)}", 17, Green, true);
                if (payment.IsEarnings) IncomeVisibility.Protect(title, $"{L.T(payment.Reason)} · {IncomeVisibility.Mask}");
                var tint = AccountPresentation.Tint(AccountPresentation.Look(profile,payment.AccountId));
                var row = Stack(title, AccountPresentation.WithGroup(Text($"{L.Date(payment.Date)} · {account}",14,tint),
                    tint,AccountPresentation.Shared(payment.AccountId)));
                if (payment.Note.Length > 0) row.Add(Text(payment.Note, 15));
                row.Spacing = 4;
                list.Add(Card(WithActions(row, Button(L.T("Edit"), () => MoneyReceivedView.Edit(this, Render, payment)), 425)));
            }
            footer.UpdateRange(start, Math.Min(10, rows.Length - start), rows.Length);
        }
        footer.PageRequested += delta => { start += delta * 10; ShowPage(); };
        ShowPage();
        PageBody = Scroll(body);
        Task Move(int delta) { _selected = month.AddMonths(delta); Render(); return Task.CompletedTask; }
    }
}

public sealed class SharesPage : FinancePage
{
    protected override string SectionRoute => "owed";
    public SharesPage() => RefreshOnLedgerChanges(this, Render);
    private void Render()
    {
        Prepare(this, L.T("Activity"));
        var body = Body();
        OwedSharesView.Populate(this, body, Render);
        PageBody = Scroll(body);
    }
}
