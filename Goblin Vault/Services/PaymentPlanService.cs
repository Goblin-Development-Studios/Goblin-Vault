using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class PaymentPlanService
{
    public static PaymentPlanService Instance => AccountData.Get(() => new PaymentPlanService(Path.Combine(AccountData.DirectoryPath, "payments.json")));
    private readonly string _path;
    private bool _loadFailed;
    public PaymentBook Book { get; private set; } = new();
    public string Error { get; private set; } = "";
    public event EventHandler? Changed;
    public void Reload()
    {
        var loaded = new PaymentPlanService(_path);
        Book = loaded.Book; Error = loaded.Error; _loadFailed = loaded._loadFailed;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public PaymentPlanService(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) Book = JsonSerializer.Deserialize<PaymentBook>(File.ReadAllText(path))
                ?? throw new InvalidDataException(L.T("The payments file is empty."));
            Validate(Book);
        }
        catch (Exception ex) { Book = new(); _loadFailed = true; Error = L.F($"Could not read saved payments. Your file has been kept. {ex.Message}"); }
    }

    public void Save(PaymentPlan plan)
    {
        if (Book.Plans.Any(p => p.Id == plan.Id && p.ArchivedFrom.HasValue))
            throw new InvalidOperationException(L.T("This payment plan has been archived."));
        if (string.IsNullOrWhiteSpace(plan.Name) || plan.AmountChf <= 0 || plan.SavedChf < 0 || plan.SavedChf > plan.AmountChf
            || plan.PaidOccurrences < 0 || plan.RepeatMonths is not (0 or 1 or 3 or 12)) throw new ArgumentException(L.T("Check the payment name, amount and saved balance."));
        Write(new PaymentBook { Plans = Book.Plans.Where(p => p.Id != plan.Id).Append(plan).ToList(), History = Book.History });
    }

    public void Archive(Guid id, DateOnly from)
    {
        var plan = Book.Plans.Single(p => p.Id == id);
        if (plan.ArchivedFrom.HasValue) return;
        Save(plan with { ArchivedFrom = from });
    }

    public void SetAside(PaymentPlan expected, FinanceProfile profile, Guid operationId, decimal amount, DateOnly date, Guid? from, BillReserve reserve)
    {
        var plan = Book.Plans.Single(p => p.Id == expected.Id);
        if (plan.SetAsides.Any(s => s.Id == operationId)) return;
        if (plan != expected || plan.IsFinished) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
        if (reserve.AccountId == from || plan.Funded > 0 && plan.Reserve != null && reserve != plan.Reserve
            || !(reserve.AccountId is Guid target ? profile.FundAccounts.Any(a => a.Id == target && !a.Investment) : profile.MainAccount != null)
            || (from is Guid source ? !profile.FundAccounts.Any(a => a.Id == source) : profile.MainAccount == null))
            throw new InvalidOperationException(L.T("Choose two different accounts for this transfer."));
        if (amount <= 0 || amount != decimal.Round(amount, 2) || amount + plan.Funded > plan.AmountChf || date > DateOnly.FromDateTime(DateTime.Today))
            throw new ArgumentException(L.T("Check the payment name, amount and saved balance."));
        var movement = new BillSetAside(operationId, plan.FundingCycle, from, reserve.AccountId, date, amount);
        Save(plan with { Reserve = reserve, SetAsides = [..plan.SetAsides, movement] });
    }

    public void UndoSetAside(PaymentPlan expected, Guid id)
    {
        var plan = Book.Plans.Single(p => p.Id == expected.Id);
        if (plan != expected || !plan.SetAsides.Any(s => s.Id == id && s.Cycle == plan.FundingCycle))
            throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
        Write(new PaymentBook { Plans = Book.Plans.Select(p => p.Id == plan.Id
            ? plan with { SetAsides = plan.SetAsides.Where(s => s.Id != id).ToList() } : p).ToList(), History = Book.History });
    }

    public void ReplaceFromCloud(PaymentBook book)
    {
        Validate(book);
        if (File.Exists(_path)) File.Copy(_path, _path + ".before-sync", true);
        Write(book);
    }

    public static void Validate(PaymentBook book)
    {
        if (book.Plans is null || book.History is null
            || book.Plans.Select(p => p.Id).Distinct().Count() != book.Plans.Count
            || book.History.Select(p => p.Id).Distinct().Count() != book.History.Count
            || book.Plans.Any(p => p.Id == Guid.Empty || string.IsNullOrWhiteSpace(p.Name) || p.AmountChf <= 0 || p.SavedChf < 0
                || p.SetAsides == null || p.SetAsides.Any(s => s.Id == Guid.Empty || s.From == s.To || s.Amount <= 0 || decimal.Round(s.Amount, 2) != s.Amount || s.Date == default)
                || p.SetAsides.Select(s => s.Id).Distinct().Count() != p.SetAsides.Count || p.Funded > p.AmountChf
                || p.SetAsides.Any(s => s.Cycle == p.FundingCycle && (p.Reserve == null || p.Reserve.AccountId != s.To))
                || p.PaidOccurrences < 0 || p.FirstDueDate == default
                || p.Pattern is { } pattern && (!pattern.Valid() || p.RepeatMonths != 0 || p.DueMonthOnly)
                || (p.DueMonthOnly && p.FirstDueDate.Day != 1) || p.RepeatMonths is not (0 or 1 or 3 or 12))
            || book.History.Any(h => h.Id == Guid.Empty || h.AmountChf <= 0 || h.FromSavingsChf < 0 || h.FromSavingsChf > h.AmountChf))
            throw new InvalidDataException(L.T("Payment data is invalid. The saved file has been kept."));
        foreach (var plan in book.Plans)
        {
            _ = plan.NextDueDate;
            foreach (var payment in book.History.Where(h => h.PlanId == plan.Id && h.FromSetAsides.HasValue))
                if (payment.FromSetAsides != plan.SetAsides.Where(s => s.Cycle == payment.FundingCycle).Sum(s => s.Amount)
                    || payment.FromSetAsides > payment.FromSavingsChf)
                    throw new InvalidDataException(L.T("Payment data is invalid. The saved file has been kept."));
        }
    }

    public PaymentRecord Pay(Guid id, DateOnly expectedDueDate, DateOnly today)
    {
        var plan = Book.Plans.Single(p => p.Id == id);
        if (plan.IsFinished || plan.NextDueDate != expectedDueDate) throw new InvalidOperationException(L.T("This payment has already changed. Refresh and try again."));
        var paid = new PaymentRecord { AccountId = plan.AccountId, PlanId = id, Name = plan.Name, DueDate = expectedDueDate, PaidDate = today,
            AmountChf = plan.AmountChf, FromSavingsChf = plan.Funded, Reserve = plan.Reserve, FundingCycle = plan.FundingCycle,
            FromSetAsides = plan.Funded - plan.SavedChf, DueMonthOnly = plan.DueMonthOnly };
        Write(new PaymentBook {
            Plans = Book.Plans.Select(p => p.Id == id ? p with { PaidOccurrences = p.PaidOccurrences + 1, SavedChf = 0, FundingCycle = Guid.NewGuid() } : p).ToList(),
            History = Book.History.Append(paid).ToList()
        });
        return paid;
    }

    public void DeleteRecord(Guid id) => Write(new PaymentBook {
        Plans = Book.Plans, History = Book.History.Where(p => p.Id != id).ToList()
    });

    public void UndoPayment(Guid id)
    {
        var paid = Book.History.Single(p => p.Id == id);
        var last = Book.History.Last(p => p.PlanId == paid.PlanId);
        if (last.Id != id) throw new InvalidOperationException(L.T("Undo the most recent payment for this bill first."));
        var plan = Book.Plans.SingleOrDefault(p => p.Id == paid.PlanId)
            ?? throw new InvalidOperationException(L.T("This bill was deleted; its payment history has been retained."));
        if (plan.PaidOccurrences == 0 || plan.DueAt(plan.PaidOccurrences - 1) != paid.DueDate)
            throw new InvalidOperationException(L.T("This payment's schedule has since been edited. Its history has been retained."));
        if (plan.Funded != 0) throw new InvalidOperationException(L.T("Set the next bill's saved balance to zero before undoing this payment."));
        Write(new PaymentBook {
            Plans = Book.Plans.Select(p => p.Id == plan.Id ? p with { PaidOccurrences = p.PaidOccurrences - 1,
                SavedChf = paid.FromSavingsChf - p.SetAsides.Where(s => s.Cycle == paid.FundingCycle).Sum(s => s.Amount),
                Reserve = paid.Reserve, FundingCycle = paid.FundingCycle } : p).ToList(),
            History = Book.History.Where(p => p.Id != id).ToList()
        });
    }

    public void EnsureExpenseRecords(IFinanceWorkspaceService workspace)
    {
        // Stable IDs make retries safe if the app closes between writing a bill and writing its expense.
        if (Book.History.Count == 0) return;
        var existing = workspace.Transactions.Select(t => t.Id).ToHashSet();
        var missing = Book.History.Where(p => !existing.Contains(p.Id)).Select(p => new Transaction {
            Id = p.Id, AccountId = p.Reserve != null && p.FromSavingsChf == p.AmountChf ? p.Reserve.AccountId : p.AccountId,
            Date = p.PaidDate, Description = p.Name, Merchant = p.Name, AmountChf = p.AmountChf,
            Category = StarterExpenseCategories.Other(workspace.Categories),
            ReviewStatus = ReviewStatus.Approved, IsPlannedPayment = true, OriginalSourceRef = L.T("Scheduled payment")
        }).ToArray();
        if (missing.Length > 0) workspace.AddImportedTransactions(missing);
    }

    private void Write(PaymentBook book)
    {
        if (_loadFailed) throw new IOException(Error);
        Validate(book);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(book, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, _path, true);
        Book = book;
        Error = "";
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
