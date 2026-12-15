using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class PaymentPlanningUi
{
    internal static string AccountName(Guid? id) => id == null ? PersonalFinances.Instance.Profile.MainAccount?.Name ?? L.T("Main bank account")
        : PersonalFinances.Instance.Profile.FundAccounts.FirstOrDefault(a => a.Id == id)?.Name ?? L.T("Previous account");

    internal static (Picker Picker, Func<BillReserve?> Read) ReservePicker(PaymentPlan? plan)
    {
        var profile = PersonalFinances.Instance.Profile;
        var choices = new List<BillReserve?> { null };
        if (profile.MainAccount != null) choices.Add(new BillReserve(null));
        choices.AddRange(profile.FundAccounts.Where(a => !a.Investment).OrderBy(a => a.Name).Select(a => new BillReserve(a.Id)));
        var picker = new Picker { ItemsSource = choices.Select(r => r == null ? L.T("Choose an account") : AccountName(r.AccountId)).ToArray(),
            SelectedIndex = Math.Max(0, choices.IndexOf(plan?.Reserve)), AutomationId = "bill-reserve-account",
            IsEnabled = plan?.Reserve == null || plan.Funded == 0 };
        AccountPresentation.ColorPicker(picker,choices.Select(r => r?.AccountId).ToArray(),profile,hasAll:true);
        return (picker, () => picker.SelectedIndex < 0 ? null : choices[picker.SelectedIndex]);
    }

    internal static Task SetAside(ContentPage page, PaymentPlan bill, Action refresh)
    {
        var owner = AccountData.UserId;
        var service = PaymentPlanService.Instance;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var profile = PersonalFinances.Instance.Profile;
        var period = SpendingPeriod.For(profile, today);
        var suggested = bill.NextDueDate <= period.End ? bill.AmountChf - bill.Funded
            : period.Calendar ? PaydayPlanning.RemainingThisMonth(bill, profile, today) : PaydayPlanning.SetAsideForBill(bill, profile, period);
        var form = new FinanceFormPage(L.T("Set money aside"));
        form.Form.Add(Text(bill.Name, 20, bold: true));
        if (!bill.IsFinished && bill.Funded < bill.AmountChf)
        {
            var reserve = ReservePicker(bill);
            var previous = bill.SetAsides.LastOrDefault();
            var source = previous != null ? previous.From : bill.Reserve?.AccountId == bill.AccountId && bill.AccountId.HasValue ? null : bill.AccountId;
            var from = new PayingAccountField(source, label: "From account");
            var amount = Entry("0.00", suggested > 0 ? Amount(suggested) : "", true);
            var date = new DatePicker { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
            form.Form.Add(from); form.Form.Add(Field(L.T("Reserve account"), reserve.Picker));
            form.Form.Add(Field(L.F($"Amount ({L.Currency})"), amount)); form.Form.Add(Field(L.T("Transfer date"), date));
            var operation = Guid.NewGuid();
            form.Finish(async () => {
                if (owner != AccountData.UserId) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
                var destination = reserve.Read() ?? throw new ArgumentException(L.T("Choose a reserve account. You can add accounts in Capital."));
                service.SetAside(bill, PersonalFinances.Instance.Profile, operation, ReadMoney(amount, "amount", false),
                    DateOnly.FromDateTime(date.Date ?? DateTime.Today), from.Read(), destination);
                await page.Navigation.PopModalAsync(); refresh();
            }, L.T("Record transfer"));
        }
        if (bill.IsFinished || bill.Funded >= bill.AmountChf)
            form.Form.Add(Button(L.T("Close"), () => page.Navigation.PopModalAsync()));
        foreach (var movement in bill.SetAsides.Where(s => s.Cycle == bill.FundingCycle).OrderByDescending(s => s.Date))
            form.Form.Add(Card(Text($"{L.Date(movement.Date)} · {L.Money(movement.Amount)}", 16, bold: true),
                AccountPresentation.Names(PersonalFinances.Instance.Profile,[movement.From,movement.To]," → ",14),
                Button(L.T("Undo set-aside"), async () => {
                    if (!await form.DisplayAlertAsync(L.T("Undo set-aside"), L.T("Reverse this transfer in both account balances?"), L.T("Undo"), L.T("Cancel"))) return;
                    if (owner != AccountData.UserId) return;
                    service.UndoSetAside(bill, movement.Id); await page.Navigation.PopModalAsync(); refresh();
                })));
        return page.Navigation.PushModalAsync(new NavigationPage(form));
    }

    public static string Due(PaymentPlan bill) => bill.DueMonthOnly ? L.Month(bill.NextDueDate) : L.Date(bill.NextDueDate);
    public static View Advice(PaymentPlan bill, DateOnly today, ContentPage owner)
    {
        var profile = PersonalFinances.Instance.Profile;
        var period = SpendingPeriod.For(profile, today);
        if (period.Calendar && bill.SetAsideBetween(period.Start, today) > 0 && bill.NextDueDate > period.End)
        {
            var left = PaydayPlanning.RemainingThisMonth(bill, profile, today);
            return Text(left == 0 ? L.T("This period’s set-aside is covered.") : L.F($"Set aside {L.Money(left)} this period."), 15, bold: true);
        }
        if (!period.Calendar && !period.AwaitingFirstSalary && !bill.IsFinished && bill.RepeatMonths != 1 && bill.NextDueDate > period.End)
        {
            var reserve = PaydayPlanning.SetAsideForBill(bill, profile, period);
            return Text(reserve == 0 ? L.T(bill.Funded == bill.AmountChf ? "Fully saved" : "This period’s set-aside is covered.") : L.F($"Set aside {L.Money(reserve)} this period."), 15, bold: true);
        }
        var plan = PaydayPlanning.ForBill(bill, profile, today);
        var next = plan.Installments.FirstOrDefault();
        var message = plan.Remaining == 0 ? L.T("Fully saved") : plan.NeedsNow ? L.F($"Have {L.Money(plan.Remaining)} ready now; no expected payday falls before this bill.")
            : next is not null ? L.F($"Set aside {L.Money(next.Amount)} on {L.Date(next.Date)}")
            : L.F($"Set aside {L.Money(plan.MonthlyAmount)} each month.");
        var caption = Text(message, 15, bold: true);
        var view = Stack(bill.DueMonthOnly ? Info(caption, L.T("Only the month is known, so plan to have the money ready before that month starts.")) : caption);
        if (plan.UsesPaydays && next is not null)
        {
            view.Add(Text(L.F($"{plan.Installments.Count} expected payday(s) before this bill."), 13, Muted));
            view.Add(Button(L.T("See payday plan"), async () => {
                var form = new FinanceFormPage(bill.Name);
                form.Form.Add(Text(L.F($"Due {Due(bill)} · {L.Money(plan.Remaining)} still to save"), 18, bold: true));
                form.SetPageInfo(L.T("Set-asides follow your expected income amounts. Pay arriving on the due date is excluded. Dates are estimates; this does not check your bank balance."));
                foreach (var installment in plan.Installments)
                {
                    string Caption(string income) => L.F($"Expected income {income} · Set aside {L.Money(installment.Amount)}");
                    form.Form.Add(Card(Text(L.Date(installment.Date), 17, bold: true),
                        IncomeVisibility.Protect(Text(Caption(L.Money(installment.ExpectedIncome))), Caption(IncomeVisibility.Mask))));
                }
                form.Form.Add(Button(L.T("Close"), () => owner.Navigation.PopModalAsync()));
                await owner.Navigation.PushModalAsync(new NavigationPage(form));
            }));
        }
        else if (!plan.UsesPaydays && plan.Remaining > 0)
            view.Add(Text(L.T("Add an expected payday in Settings → Income to plan around salary dates."), 12, Muted));
        return view;
    }
}
