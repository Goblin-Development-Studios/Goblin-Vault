using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class IncomeDeposits
{
    public static View CardFor(ContentPage page, DateOnly month, Action<DateOnly> select, Action refresh, bool showMonthEditor = false)
    {
        var profile = PersonalFinances.Instance.Profile;
        var rows = MonthlyIncome.ForMonth(profile, month);
        var deposits = profile.IncomeReceipts.Where(r => r.Month == month).ToDictionary(r => r.ItemId);
        var title = Text(L.T("Income deposits"), 20, bold: true);
        title.AutomationId = "income-deposits-title";
        title.VerticalOptions = LayoutOptions.Center;
        var content = Stack(IncomeVisibility.WithEye(Info(title, L.T("Confirm monthly pay here. For other jobs, choose Add money received → Earnings on Home and enter the actual bank date.")), "deposits-visibility"));
        Task Move(int delta) { select(month.AddMonths(delta)); return Task.CompletedTask; }
        Button? editMonth = null;
        if (showMonthEditor && rows.Count > 0)
        {
            editMonth = Button("", () => MonthlyIncomeEditor.Open(page, month, refresh));
            editMonth.AutomationId = "edit-month-income";
            editMonth.ImageSource = AppIcons.Source(AppIcons.Edit, Green, 16);
            editMonth.ContentLayout = new(Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Right, 8);
            editMonth.HorizontalOptions = LayoutOptions.Center;
            editMonth.BackgroundColor = Colors.Transparent; editMonth.BorderWidth = 0;
            editMonth.Padding = new Thickness(4, 0); editMonth.FontSize = 17; editMonth.TextColor = Ink;
            SemanticProperties.SetDescription(editMonth, $"{L.Month(month)} · {L.T("Edit this month's income")}");
            ToolTipProperties.SetText(editMonth, L.T("Edit this month's income"));
        }
        content.Add(PeriodNavigation(L.Month(month), month.Year > 1900 ? () => Move(-1) : null,
            month.Year < 9998 ? () => Move(1) : null, captionControl: editMonth));
        foreach (var item in rows)
        {
            deposits.TryGetValue(item.ItemId, out var deposit);
            AddRow(item.ItemId, item.Name, item.Amount, item.ExpectedDay, deposit);
        }
        foreach (var deposit in deposits.Values.Where(r => rows.All(i => i.ItemId != r.ItemId)))
            AddRow(deposit.ItemId, deposit.Name, deposit.Amount, null, deposit);
        var earnings = profile.IncomingPayments.Where(p => p.IsEarnings && SpendingPeriod.MonthOf(p.Date) == month).Sum(p => p.Amount);
        if (earnings > 0)
        {
            content.Add(new BoxView { HeightRequest = 1, Color = Line });
            var label = L.T("Earnings");
            content.Add(IncomeVisibility.Protect(Text($"{label} · {L.Money(earnings)}", 17, bold: true), $"{label} · {IncomeVisibility.Mask}"));
        }
        else if (rows.Count == 0 && deposits.Count == 0)
            content.Add(Text(L.T("No pay recorded this month."), 14, Muted));
        return Card(content);

        void AddRow(Guid id, string name, decimal planned, int? day, IncomeReceipt? receipt)
        {
            var linked = profile.CycleOn(receipt?.ReceivedOn ?? DateOnly.FromDateTime(DateTime.Today)).SalaryId == id;
            if (linked) day ??= SpendingPeriod.UsualPayday(profile, id, month);
            var status = receipt is not null ? L.F($"Received on {L.Date(receipt.ReceivedOn)}")
                : day.HasValue ? L.F($"Expected around {L.Date(PaydayPlanning.OnDay(month, day.Value))}") : L.T("Awaiting confirmation");
            if (receipt == null && day.HasValue && PaydayPlanning.OnDay(month, day.Value) <= DateOnly.FromDateTime(DateTime.Today))
                status += " · " + L.T("Awaiting confirmation");
            if (linked && (receipt != null || day.HasValue))
            {
                var funded = receipt == null ? SpendingPeriod.FundedMonth(month, day!.Value) : SpendingPeriod.SalaryMonth(profile, receipt);
                status += " · " + L.F($"Funds {L.Month(funded)}");
            }
            var edit = Button(L.T(receipt is null ? "Confirm deposit" : "Edit deposit"),
                () => Edit(page, id, month, name, planned, receipt, refresh), receipt is null);
            edit.AutomationId = $"income-deposit-{id:N}";
            edit.VerticalOptions = LayoutOptions.Center;
            var tint = AccountPresentation.Tint(AccountPresentation.Look(profile,null));
            var details = Stack(IncomeVisibility.Protect(Text($"{name} · {L.Money(receipt?.Amount ?? planned)}", 17, tint, true), $"{name} · {IncomeVisibility.Mask}"),
                Text(status, 14, Muted));
            details.Spacing = 3;
            details.VerticalOptions = LayoutOptions.Center;
            var row = Columns(220, details, edit);
            row.SizeChanged += (_, _) => edit.HorizontalOptions = row.ColumnDefinitions.Count == 1 ? LayoutOptions.Fill : LayoutOptions.End;
            content.Add(new BoxView { HeightRequest = 1, Color = Line });
            content.Add(row);
        }
    }

    internal static async Task Edit(ContentPage owner, Guid id, DateOnly month, string name, decimal planned,
        IncomeReceipt? receipt, Action refresh)
    {
        var form = new FinanceFormPage(L.T(receipt is null ? "Confirm deposit" : "Edit deposit"));
        var amount = Entry("", Amount(receipt?.Amount ?? planned), true);
        amount.AutomationId = "deposit-amount";
        var today = DateTime.Today;
        var when = new DatePicker { MaximumDate = today, Format = L.Current.DateFormat,
            Date = receipt?.ReceivedOn.ToDateTime(TimeOnly.MinValue) ?? today, AutomationId = "deposit-date" };
        form.Form.Add(Text($"{name} · {L.Month(month)}", 20, bold: true));
        form.Form.Add(Field(L.F($"Amount received ({L.Currency})"), IncomeVisibility.IncomeInput(amount, "deposit-visibility")));
        form.Form.Add(Field(L.T("Date received"), when));
        var store = PersonalFinances.Instance;
        var funds = Text(L.T("Spending period"), 15, Green, true);
        funds.AutomationId = "deposit-period";
        var previewField = Info(funds, L.T("Your usual payday determines the month. If it is blank, the first confirmed payday is used. For an unusual first payment, set the usual day in Settings → Income."));
        void Preview()
        {
            var profile = store.Profile;
            previewField.IsVisible = false;
            if (when.Date is not DateTime date) return;
            var received = DateOnly.FromDateTime(date);
            if (profile.CycleOn(received).SalaryId != id) return;
            var candidate = new IncomeReceipt(id, month, name, planned, received);
            var preview = profile with { IncomeReceipts = [.. profile.IncomeReceipts.Where(r => r.Id != candidate.Id), candidate] };
            funds.Text = L.F($"Funds {L.Month(SpendingPeriod.SalaryMonth(preview, candidate))}");
            previewField.IsVisible = true;
        }
        when.DateSelected += (_, _) => Preview();
        Preview();
        form.Form.Add(previewField);
        async Task Close() { await form.Navigation.PopModalAsync(); refresh(); }
        form.Finish(async () => {
            if (!when.Date.HasValue) throw new ArgumentException(L.T("Choose today or an earlier deposit date."));
            store.SetIncomeReceipt(id, month, receipt, ReadMoney(amount, "deposit", false), DateOnly.FromDateTime(when.Date.Value));
            await Close();
        }, L.T(receipt is null ? "Confirm deposit" : "Save"));
        if (receipt is not null) form.Form.Add(Button(L.T("Undo confirmation"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Undo confirmation"), L.T("Remove this deposit from your account balance?"), L.T("Undo"), L.T("Cancel"))) return;
            store.SetIncomeReceipt(id, month, receipt, null, default); await Close();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
