using Goblin_Vault.Models;
using Goblin_Vault.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class BillReserveChecks
{
    internal static void Run(string root, Action<bool, string> check, Action<Action, string> throws)
    {
        var first = new DateOnly(2025, 8, 1);
        var reserve = new FundAccount(Guid.NewGuid(), "Bills account", 10, false);
        var savings = new FundAccount(Guid.NewGuid(), "Savings", 850, false);
        var profile = new FinanceProfile { MainAccount = new("Everyday", 500, first), FundAccounts = [reserve, savings],
            Categories = [new() { Name = "Other" }] };
        var store = new FinanceProfileStore(Path.Combine(root, "reserve-profile.json"), profile);
        var path = Path.Combine(root, "bill-reserve.json");
        var service = new PaymentPlanService(path);
        service.Save(new() { Name = "Insurance", AmountChf = 150, FirstDueDate = first.AddMonths(3), DueMonthOnly = true,
            Reserve = new(reserve.Id) });
        PaymentPlan Plan() => service.Book.Plans.Single();
        decimal Main(DateOnly on) => MainAccountStatement.Build(profile, [], service.Book, [], on)!.Balance;
        decimal Bills(DateOnly on) => FundBalances.Value(profile, reserve, on, [], service.Book);
        decimal Left(DateOnly on) => MonthlySpendingMoney.Build(profile, [], service.Book, [], on).Left;
        var old = Plan();
        check(PaydayPlanning.ForBill(old with { DueMonthOnly = false }, profile, first).MonthlyAmount == 50,
            "a CHF 150 bill due exactly three months from today suggests CHF 50 each month");
        static JsonObject Snapshot(params PaymentPlan[] plans) => new() {
            ["paymentBook"] = JsonSerializer.SerializeToNode(new PaymentBook { Plans = [..plans] }), ["transactions"] = new JsonObject()
        };
        var left = new BillSetAside(Guid.NewGuid(), old.FundingCycle, null, reserve.Id, first, 100);
        var right = left with { Id = Guid.NewGuid() };
        var unrelated = old with { Id = Guid.NewGuid(), Name = "Another bill" };
        var local = Snapshot(old with { SetAsides = [left] });
        var remote = Snapshot(old with { SetAsides = [right] });
        var merged = Snapshot(old with { SetAsides = [left, right] }, unrelated);
        throws(() => AccountSync.ResolveReserveConflicts(merged, local, remote, null), "overfunding from concurrent offline transfers requires resolving the bill");
        AccountSync.ResolveReserveConflicts(merged, local, remote, "remote");
        var resolved = merged["paymentBook"]!.Deserialize<PaymentBook>()!;
        check(resolved.Plans.Count == 2 && resolved.Plans.Single(p => p.Id == old.Id).SetAsides.Single().Id == right.Id,
            "resolving a reserve conflict preserves unrelated bills and selects the correct transfer");
        throws(() => service.SetAside(old, profile, Guid.NewGuid(), 50, first, reserve.Id, new(reserve.Id)), "a set-aside requires two distinct accounts");
        var operation = Guid.NewGuid();
        var before = Left(first);
        service.SetAside(old, profile, operation, 50, first, null, new(reserve.Id));
        service.SetAside(old, profile, operation, 50, first, null, new(reserve.Id));
        check(Main(first) == 450 && Bills(first) == 60 && FundBalances.Value(profile, savings, first, [], service.Book) == 850
            && Plan().Funded == 50 && before == -50 && Left(first) == before, "the first CHF 50 moves once, with no change to total capital or double reservation on Home");
        service.UndoSetAside(Plan(), operation);
        check(Main(first) == 500 && Bills(first) == 10 && Plan().Funded == 0, "undoing a contribution reverses both accounts and the reserved amount");
        for (int i = 0; i < 3; i++)
            service.SetAside(Plan(), profile, Guid.NewGuid(), 50, first.AddMonths(i), null, new(reserve.Id));
        service = new(path);
        var due = Plan().NextDueDate;
        check(Plan().Funded == 150 && Main(due) == 350 && Bills(due) == 160 && Bills(first) == 60, "three dated contributions survive restart without changing historical balances");
        var history = service.Pay(Plan().Id, due, due);
        throws(() => PaymentPlanService.Validate(new() { Plans = [Plan() with { SetAsides = [] }], History = [history] }),
            "a payment cannot silently lose the transfers it used on another device");
        var workspace = new FakeWorkspace();
        service.EnsureExpenseRecords(workspace);
        check(workspace.Rows.Single().AccountId == reserve.Id && workspace.Rows.Single().AmountChf == 150
            && Main(due) == 350 && Bills(due) == 10 && Left(due) == 0, "a fully funded bill creates one expense on the reserve account and uses no additional period money");
        var months = YearReport.MonthEnds(store, service.Book, workspace.Rows, due.Year);
        check(months[first].Commitments == 50 && months[first.AddMonths(2)].Commitments == 50 && months[due].Commitments == 0,
            "Year accounts for each funded instalment in its own month");
        service.UndoPayment(history.Id);
        check(Plan().Funded == 150 && Bills(due) == 160, "undoing payment restores the same funded occurrence and its cash");
        service.UndoSetAside(Plan(), Plan().SetAsides.Last().Id);
        var partial = service.Pay(Plan().Id, due, due);
        check(partial.Debit(null) == 50 && partial.Debit(reserve.Id) == 100 && Main(due) == 350 && Bills(due) == 10
            && Left(due) == -50, "partial funding debits the reserve and the paying account for their exact shares");
        service.DeleteRecord(partial.Id);
        check(Bills(due) == 110 && Main(due) == 400, "deleting a payment keeps the actual transfers that preceded it");
        var cancelled = old with { Id = Guid.NewGuid(), Name = "Cancelled trip" };
        service.Save(cancelled);
        var transfer = Guid.NewGuid();
        service.SetAside(cancelled, profile, transfer, 20, first, null, new(reserve.Id));
        service.Archive(cancelled.Id, due);
        service.UndoSetAside(service.Book.Plans.Single(p => p.Id == cancelled.Id), transfer);
        check(service.Book.Plans.Single(p => p.Id == cancelled.Id).IsFinished && Bills(due) == 110 && Main(due) == 400,
            "reversing a cancelled bill's transfer keeps the schedule archived");
    }
}
