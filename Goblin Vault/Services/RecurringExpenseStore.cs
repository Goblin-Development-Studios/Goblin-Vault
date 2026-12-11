using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal sealed class RecurringExpenseStore
{
    internal const string FileName = "recurring-expenses.json";
    public static RecurringExpenseStore Current => AccountData.Get(() => new RecurringExpenseStore(Path.Combine(AccountData.DirectoryPath, FileName)));
    private readonly string _path;
    private Dictionary<string, RecurringExpense> _plans = [];
    public IReadOnlyCollection<RecurringExpense> Plans => _plans.Values;
    public event EventHandler? Changed;
    public string Error { get; private set; } = "";

    internal RecurringExpenseStore(string path)
    {
        _path = path;
        try { Reload(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        { Error = L.T("Could not read recurring expenses."); }
    }

    public void Reload()
    {
        var plans = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, RecurringExpense>>(File.ReadAllText(_path))
            ?? throw new InvalidDataException(L.T("Could not read recurring expenses.")) : [];
        Validate(plans);
        _plans = plans;
        Error = "";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static void Validate(Dictionary<string, RecurringExpense> plans)
    {
        foreach (var (key, plan) in plans)
        {
            if (plan is null || plan.Id == Guid.Empty || key != plan.Id.ToString("N") || plan.First == default || plan.OriginalDate == default
                || plan.Pattern is { } pattern && (!pattern.Valid() || pattern.Unit != plan.Frequency)
                || !Enum.IsDefined(plan.Frequency) || plan.CategoryId == Guid.Empty || string.IsNullOrWhiteSpace(plan.Merchant)
                || plan.AmountChf <= 0 || decimal.Round(plan.AmountChf, 2) != plan.AmountChf || plan.Items is null)
                throw new InvalidDataException(L.T("Check the recurring expense details."));
            ProductSpending.Validate(plan.Items, plan.AmountChf, plan.ReceiptAdjustment - plan.Fees.Total, plan.Fees);
        }
    }

    public RecurringExpense? ForExpense(Transaction expense) =>
        Plans.FirstOrDefault(p => p.Id == expense.Id || p.SourceRef() == expense.OriginalSourceRef);

    // A normal entry or scan can fulfil today's purchase even if the price changed.
    // Leave ambiguous baskets and total-only receipts for the user to confirm in the manager.
    public RecurringExpense? MatchPurchase(DateOnly day, string merchant, IReadOnlyList<ExpenseItem> items, IEnumerable<Transaction> expenses, Guid? accountId = null)
    {
        if (Plans.Count == 0 || items.Count == 0) return null;
        var shop = ProductSpending.Key(merchant);
        var names = items.Select(i => ProductSpending.Key(i.ProductName)).Order(StringComparer.Ordinal).ToArray();
        var logged = RecurringExpense.LoggedIds(expenses);
        var matches = Plans.Where(p => p.AccountId == accountId && ProductSpending.Key(p.Merchant) == shop && p.Items.Count == items.Count
            && p.Dates(day, day).Any() && !logged.Contains(p.ExpenseId(day))
            && p.Items.Select(i => ProductSpending.Key(i.ProductName)).Order(StringComparer.Ordinal).SequenceEqual(names)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public void CheckCurrent(RecurringExpense expected)
    {
        if (_plans.GetValueOrDefault(expected.Id.ToString("N")) != expected)
            throw new InvalidOperationException(L.T("This schedule changed. Reopen it and try again."));
    }

    public void Change(RecurringExpense? expected, RecurringExpense? replacement)
    {
        if (Error.Length > 0) throw new IOException(Error);
        var key = (expected ?? replacement)!.Id.ToString("N");
        if (expected is not null) CheckCurrent(expected);
        else if (_plans.ContainsKey(key)) throw new InvalidOperationException(L.T("This schedule changed. Reopen it and try again."));
        var next = new Dictionary<string, RecurringExpense>(_plans);
        if (replacement is null) next.Remove(key); else next[key] = replacement;
        Validate(next);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(next));
        File.Move(_path + ".tmp", _path, true);
        _plans = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
