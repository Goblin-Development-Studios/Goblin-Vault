using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Services.PersonalFinanceMath;

internal static class ArchiveDepositChecks
{
    public static void Run(string root, Action<bool,string> check, Action<Action,string> throws)
    {
        var nov = new DateOnly(2025,11,1);
        var dec = nov.AddMonths(1);
        var payday = nov.AddDays(22);
        var initial = new FinanceProfile { Categories = [new() { Name = "Other" }] };
        var path = Path.Combine(root,"archive-profile.json");
        var store = new FinanceProfileStore(path,initial);
        store.SaveItem(null, RecurringItemKind.Income,nov,"Salary",4545.95m,expectedDay:23);
        store.SaveItem(null, RecurringItemKind.FixedCost,nov,"Rent",1210,expectedDay:24);
        store.SaveItem(null, RecurringItemKind.FixedCost,nov,"Other bills",443.10m);
        var salary = store.Profile.Items.Single(i=>i.Kind==RecurringItemKind.Income).Id;
        var rent = store.Profile.Items.Single(i=>i.At(nov)?.Name=="Rent").Id;
        store.SetFixedCostPaid(rent,nov,true);
        store.SetMainAccount(new("Checking",-998,payday));
        var spend = new Transaction { Date = payday, AmountChf = 343.28m, ReviewStatus = ReviewStatus.Approved };
        decimal Cash(DateOnly date) => MainAccountStatement.Build(store.Profile,[spend],new(),[],date)!.Balance;
        decimal Plan() => store.ForMonth(nov).Income-store.ForMonth(nov).FixedCosts-spend.AmountChf;
        check(Plan()==2549.57m && Cash(payday.AddDays(3))==-2551.28m,"an expected salary affects the monthly plan while the overdraft and paid rent affect cash");
        store.SetIncomeReceipt(salary,nov,null,4545.95m,payday.AddDays(2));
        var deposit = store.Profile.IncomeReceipts.Single();
        check(Cash(payday)==-1341.28m && Cash(payday.AddDays(3))==1994.67m && Plan()==2549.57m,
            "the screenshot's account reconciles on the actual deposit date and the monthly plan stays independent");
        throws(()=>store.SetIncomeReceipt(salary,nov,null,4545.95m,payday), "a second approval of the same salary cannot double credit it");
        throws(()=>store.SetIncomeReceipt(salary,nov,deposit,10,DateOnly.FromDateTime(DateTime.Today).AddDays(1)), "future cash deposits cannot be confirmed");
        throws(()=>store.EndItem(rent,nov), "archiving cannot hide rent already marked paid in the cutoff month");
        store.SaveIncomeMonth(nov,[new(salary,4500)]);
        store.EndItem(rent,dec); store.EndItem(salary,dec);
        check(Cash(dec)==1994.67m && store.ForMonth(dec).Income==0 && store.ForMonth(nov).Income==4500,
            "archiving preserves earlier monthly adjustments, paid rent and the original confirmed salary");
        store.SetIncomeReceipt(salary,nov,deposit,4300,dec);
        check(Cash(dec.AddDays(-1))==-2551.28m && Cash(dec)==1748.72m, "moving a deposit across months updates both cash balances once");
        store=new FinanceProfileStore(path,initial);
        check(Cash(dec)==1748.72m && store.Profile.IncomeReceipts.Count==1 && store.IsFixedCostPaid(rent,nov), "archive and edited deposit survive a restart");
        store.SetIncomeReceipt(salary,nov,store.Profile.IncomeReceipts.Single(),null,default);
        check(Cash(dec)==-2551.28m && store.ForMonth(nov).Income==4500, "undo confirmation removes the deposit only");
        store.SaveItem(salary,RecurringItemKind.Income,dec.AddMonths(1),"Salary",4600);
        check(store.ForMonth(dec).Income==0 && store.ForMonth(dec.AddMonths(1)).Income==4600, "restarting archived income preserves the gap");
        var payments = new PaymentPlanService(Path.Combine(root,"archive-bills.json"));
        var bill = new PaymentPlan { Name="Insurance", AmountChf=40, FirstDueDate=nov, RepeatMonths=1 };
        payments.Save(bill); var paid = payments.Pay(bill.Id,nov,nov);
        payments.Archive(bill.Id,dec.AddMonths(1)); payments.Archive(bill.Id,dec.AddDays(5));
        var archived = payments.Book.Plans.Single();
        check(archived.IsFinished && payments.Book.History.Single().Id==paid.Id && BillBudget(payments.Book,nov)==40 &&
            BillBudget(payments.Book,dec)==40 && BillBudget(payments.Book,dec.AddMonths(1))==0,
            "archived bill preserves paid and earlier scheduled months, stops at its cutoff and ignores repeat archival");
        throws(()=>payments.Pay(bill.Id,dec,dec), "archived bills cannot generate another expense");
        throws(()=>payments.Save(bill), "an older bill editor cannot silently reopen an archive");
        var standing=new FundTransfer(Guid.NewGuid(),null,Guid.NewGuid(),20,nov,true,null);
        var closed=standing with { ArchivedOn=dec };
        check(closed.InArchive(dec) && closed.CountThrough(dec.AddYears(1))==2 && closed.InMonth(dec.AddMonths(1))==0,
            "ending a standing order keeps both posted transfers and cancels subsequent occurrences");
    }
}
