using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

// Effective-month revisions preserve earlier months, including after restart or device transfer.
public sealed class FinanceProfileStore
{
    private readonly string _path;
    private bool _loadFailed;
    public FinanceProfile Profile { get; private set; }
    public string Error { get; private set; } = "";
    public event EventHandler? Changed;
    public void Reload()
    {
        var loaded = new FinanceProfileStore(_path, Profile);
        if (loaded.Error.Length > 0) throw new IOException(loaded.Error);
        Profile = loaded.Profile;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public FinanceProfileStore(string path, FinanceProfile initial)
    {
        _path = path;
        Profile = initial;
        try
        {
            if (File.Exists(path)) Profile = JsonSerializer.Deserialize<FinanceProfile>(File.ReadAllText(path))
                ?? throw new InvalidDataException(L.T("The profile file is empty."));
            Validate(Profile);
            if (!File.Exists(path)) Write(Profile);
        }
        catch (Exception ex) { Profile = initial; _loadFailed = true; Error = L.F($"Could not read your profile. The original file has been kept. {ex.Message}"); }
    }

    public MonthlyFinances ForMonth(DateOnly date) => ForMonth(Profile, date);

    public static MonthlyFinances ForMonth(FinanceProfile profile, DateOnly date)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var preferences = profile.Preferences.Where(p => p.FromMonth <= month).OrderByDescending(p => p.FromMonth).FirstOrDefault();
        return new(month, MonthlyIncome.ForMonth(profile, month).Sum(i => i.Amount), MonthlyFixedCosts.ForMonth(profile, month).Sum(i => i.Amount),
            (preferences?.GoalSavingChf ?? 0) + profile.HistoricalSavings.Where(s => !s.IsTarget && s.Month == month).Sum(s => s.AmountChf),
            preferences?.OptionalBudgetChf ?? 0);
    }

    public void SaveSharedAccountStyle(Guid room, AccountAppearance appearance)
    {
        var styles = Profile.SharedAccountStyles ?? [];
        Write(Profile with { SharedAccountStyles = Upsert(styles, new SharedAccountStyle(room, appearance), s => s.Id == room) });
    }

    public void MarkGuideSeen()
    {
        if (!Profile.SeenGettingStarted) Write(Profile with { SeenGettingStarted = true });
    }

    public void SetMainAccount(MainBankAccount? account, RegionalPreferences? openingRegion = null)
    {
        if (openingRegion != null && openingRegion.Currency != Profile.Region.Currency && HasFinancialRecords)
            throw new InvalidOperationException(L.T("This ledger already contains amounts in its base currency."));
        Write(Profile with { MainAccount = account, Region = openingRegion ?? Profile.Region });
    }

    public void SavePhysicalAsset(PhysicalAsset asset, PhysicalAsset? original)
    {
        if (Profile.PhysicalAssets.SingleOrDefault(a => a.Id == asset.Id) != original)
            throw new InvalidOperationException(L.T("This asset changed. Reopen it before saving."));
        Write(Profile with { PhysicalAssets = Upsert(Profile.PhysicalAssets, asset, a => a.Id == asset.Id) });
    }

    public void DeletePhysicalAsset(PhysicalAsset original)
    {
        if (!Profile.PhysicalAssets.Contains(original))
            throw new InvalidOperationException(L.T("This asset changed. Reopen it before saving."));
        Write(Profile with { PhysicalAssets = Profile.PhysicalAssets.Where(a => a.Id != original.Id).ToList() });
    }

    public CapitalCategory SaveAccountCategory(Guid? id, string name)
    {
        var category = new CapitalCategory(id ?? Guid.NewGuid(), name.Trim());
        if (id.HasValue && !Profile.AccountCategories.Any(c => c.Id == id))
            throw new ArgumentException(L.T("This account category is no longer available."));
        Write(Profile with { AccountCategories = Profile.AccountCategories.Where(c => c.Id != category.Id).Append(category).ToList() });
        return category;
    }

    public void DeleteAccountCategory(Guid id)
    {
        if (!Profile.AccountCategories.Any(c => c.Id == id)) return;
        Write(Profile with {
            AccountCategories = Profile.AccountCategories.Where(c => c.Id != id).ToList(),
            MainAccount = Profile.MainAccount is { } main && main.CategoryId == id ? main with { CategoryId = null } : Profile.MainAccount,
            FundAccounts = Profile.FundAccounts.Select(a => a.CategoryId == id ? a with { CategoryId = null } : a).ToList()
        });
    }

    public void SaveFund(FundAccount account, FundTransfer? firstTransfer = null, IReadOnlyList<InvestmentHolding>? openingHoldings = null)
    {
        var next = Profile with {
            FundAccounts = Upsert(Profile.FundAccounts, account, a => a.Id == account.Id),
            FundTransfers = firstTransfer is null ? Profile.FundTransfers : Upsert(Profile.FundTransfers, firstTransfer, t => t.Id == firstTransfer.Id)
        };
        foreach (var holding in openingHoldings ?? [])
        {
            if (!account.Investment || holding.AccountId != account.Id || holding.Cost != 0 ||
                Profile.Holdings.Any(h => h.Id == holding.Id && h.AccountId != account.Id))
                throw new ArgumentException(L.T("Check the opening holdings for this account."));
            next = WithHolding(next, holding);
        }
        Write(next);
    }
    public void DeleteFund(Guid id)
    {
        if (Profile.Items.Any(i => i.Revisions.Any(r => r.AccountId == id)) || Profile.FixedCostStatuses.Any(s => s.Paid && s.AccountId == id)
            || Profile.FixedCostOverrides.Any(o => o.OverridesAccount && o.AccountId == id))
            throw new ArgumentException(L.T("This account is used by expenses."));
        if (Profile.IncomingPayments.Any(p => p.AccountId == id))
            throw new ArgumentException(L.T("This account is used by incoming payments."));
        if (Profile.HoldingSales.Any(s => s.AccountId == id)) throw new ArgumentException(L.T("This account has investment sales."));
        if (Profile.FundTransfers.Any(t => t.From == id || t.To == id))
            throw new ArgumentException(L.T("Remove the transfers for this account first."));
        Write(Profile with { FundAccounts = Profile.FundAccounts.Where(a => a.Id != id).ToList() });
    }
    public void SaveBudget(PeriodBudget budget, PeriodBudgets ledger)
    {
        var next = Upsert(Profile.Budgets,budget,b => b.Id == budget.Id);
        if (budget.Month != ledger.Month || (budget.AccountId is null && Profile.MainAccount is null) || !FundBalances.IsSpending(Profile, budget.AccountId))
            throw new ArgumentException(L.T("Choose a spending account for this period."));
        ledger.CheckAllocation(next);
        Write(Profile with { Budgets = next });
    }

    public void RemoveBudget(Guid id) => Write(Profile with { Budgets = Profile.Budgets.Where(b => b.Id != id).ToList() });

    public void SaveMoneyIn(IncomingPayment payment, IncomingPayment? expected)
    {
        if (Profile.IncomingPayments.SingleOrDefault(p => p.Id == payment.Id) != expected)
            throw new InvalidOperationException(L.T("This deposit changed. Reopen it to see the latest entry."));
        if (payment.Date > DateOnly.FromDateTime(DateTime.Today))
            throw new ArgumentException(L.T("Choose today or an earlier deposit date."));
        if (payment.ShareId is Guid shareId && (payment.Kind != MoneyInKind.Repayment ||
            !Profile.OwedShares.Any(s => s.Id == shareId && s.ExpenseId == payment.ExpenseId)))
            throw new ArgumentException(L.T("Choose a current share for this repayment."));
        Write(Profile with { IncomingPayments = Upsert(Profile.IncomingPayments, payment, p => p.Id == payment.Id) });
    }

    public void SaveShare(OwedShare share, OwedShare? expected)
    {
        if (Profile.OwedShares.SingleOrDefault(s => s.Id == share.Id) != expected)
            throw new InvalidOperationException(L.T("This share changed. Reopen it to see the latest details."));
        if (expected != null && expected.ExpenseId != share.ExpenseId)
            throw new ArgumentException(L.T("The linked purchase has changed."));
        Write(Profile with { OwedShares = Upsert(Profile.OwedShares, share, s => s.Id == share.Id) });
    }

    public void DeleteShare(OwedShare expected)
    {
        if (!Profile.OwedShares.Contains(expected))
            throw new InvalidOperationException(L.T("This share changed. Reopen it to see the latest details."));
        Write(Profile with {
            OwedShares = Profile.OwedShares.Where(s => s.Id != expected.Id).ToList(),
            IncomingPayments = Profile.IncomingPayments.Select(p => p.ShareId == expected.Id ? p with { ShareId = null } : p).ToList()
        });
    }

    public void DeleteMoneyIn(IncomingPayment expected)
    {
        if (!Profile.IncomingPayments.Contains(expected))
            throw new InvalidOperationException(L.T("This deposit changed. Reopen it to see the latest entry."));
        Write(Profile with { IncomingPayments = Profile.IncomingPayments.Where(p => p.Id != expected.Id).ToList() });
    }

    // Preserve RTDB list positions so an edit changes only the affected encrypted fields.
    private static List<T> Upsert<T>(List<T> source, T value, Predicate<T> matches)
    {
        var next = new List<T>(source);
        var index = next.FindIndex(matches);
        if (index < 0) next.Add(value); else next[index] = value;
        return next;
    }

    private static FinanceProfile WithHolding(FinanceProfile profile, InvestmentHolding holding) => profile with {
        Holdings = Upsert(profile.Holdings, holding, h => h.Id == holding.Id),
        HoldingMarks = Upsert(profile.HoldingMarks, new(holding.Id, holding.AsOf, holding.UnitValue, profile.Region.Currency),
            m => m.HoldingId == holding.Id && m.Date == holding.AsOf)
    };

    public void SaveHolding(InvestmentHolding holding) => Write(WithHolding(Profile, holding));

    public int ApplyMarketValues(IEnumerable<(InvestmentHolding Before, decimal Price, DateOnly Date)> values,
        IReadOnlyDictionary<Guid, string>? resolvedListings = null,
        IReadOnlyList<(PhysicalAsset Before, PhysicalAsset After)>? metals = null, IReadOnlyDictionary<Guid, NativeQuote>? quotes = null)
    {
        var next = Profile;
        var checkedCount = 0;
        foreach (var (before, price, date) in values)
        {
            if (date < before.AsOf || !next.Holdings.Contains(before)) continue;
            checkedCount++;
            var quoteId = before.QuoteId ?? resolvedListings?.GetValueOrDefault(before.Id);
            var native = quotes?.GetValueOrDefault(before.Id) ?? before.NativePrice;
            if (price != before.UnitValue || date != before.AsOf || quoteId != before.QuoteId || native != before.NativePrice)
                next = WithHolding(next, before with { UnitValue = price, AsOf = date, QuoteId = quoteId, NativePrice = native });
        }
        foreach (var (before, after) in metals ?? [])
        {
            if (after.ValuedOn < before.ValuedOn || !next.PhysicalAssets.Contains(before)) continue;
            checkedCount++;
            if (after != before)
                next = next with { PhysicalAssets = Upsert(next.PhysicalAssets, after, a => a.Id == before.Id) };
        }
        if (!ReferenceEquals(next, Profile)) Write(next);
        return checkedCount;
    }

    public void SellHolding(InvestmentHolding expected, decimal units, decimal gross, decimal fees, DateOnly date)
    {
        if (!Profile.Holdings.Contains(expected)) throw new InvalidOperationException(L.T("This holding changed. Reopen it before selling."));
        if (units <= 0 || units > expected.Units || gross <= 0 || fees < 0 || fees > gross ||
            decimal.Round(gross, 2) != gross || decimal.Round(fees, 2) != fees || date < expected.PurchasedOn || date == default || date > DateOnly.FromDateTime(DateTime.Today))
            throw new ArgumentException(L.T("Check the units, proceeds, fees and sale date."));
        var cost = units == expected.Units ? expected.Cost : decimal.Round(expected.Cost * (units / expected.Units), 2, MidpointRounding.AwayFromZero);
        var remaining = Profile.Holdings.Where(h => h.Id != expected.Id).ToList();
        if (units < expected.Units) remaining.Add(expected with { Units = expected.Units - units, Cost = expected.Cost - cost });
        Write(Profile with { Holdings = remaining,
            HoldingMarks = units == expected.Units ? Profile.HoldingMarks.Where(m => m.HoldingId != expected.Id).ToList() : Profile.HoldingMarks,
            HoldingSales = [.. Profile.HoldingSales, new(Guid.NewGuid(), expected.AccountId, expected.Id, expected.Name, date, units, gross, fees, cost) { PurchasedOn = expected.PurchasedOn }] });
    }

    public void RemoveHolding(Guid id) => Write(Profile with { Holdings = Profile.Holdings.Where(h => h.Id != id).ToList(), HoldingMarks = Profile.HoldingMarks.Where(x => x.HoldingId != id).ToList() });

    public void SaveTransfer(FundTransfer transfer)
    {
        if (Profile.FundTransfers.Any(t => t.Id == transfer.Id && t.ArchivedOn.HasValue))
            throw new InvalidOperationException(L.T("This transfer has been archived."));
        Write(Profile with { FundTransfers = Profile.FundTransfers.Where(t => t.Id != transfer.Id).Append(transfer).ToList() });
    }

    public void ArchiveTransfer(Guid id, DateOnly today)
    {
        var transfer = Profile.FundTransfers.Single(t => t.Id == id);
        if (!transfer.ArchivedOn.HasValue) SaveTransfer(transfer with { ArchivedOn = today });
    }
    public void DeleteTransfer(Guid id) => Write(Profile with { FundTransfers = Profile.FundTransfers.Where(t => t.Id != id).ToList() });

    public void SaveSpendingCycle(SpendingCycleSettings settings, DateOnly? effectiveFrom = null)
    {
        if (settings.SalaryId is Guid id && !Profile.Items.Any(i => i.Kind == RecurringItemKind.Income && i.Id == id))
            throw new ArgumentException(L.T("Choose a salary for this period."));
        var history = new List<PastSpendingCycle>();
        if (effectiveFrom is DateOnly from && from > DateOnly.MinValue)
        {
            var until = from.AddDays(-1);
            if (SpendingPeriod.For(Profile with { SpendingCycle = settings, PastCycles = [] }, from).ReportMonth <
                SpendingPeriod.For(Profile, until).ReportMonth)
                throw new ArgumentException(L.T("Choose a later start date to keep the reporting months in order."));
            history.AddRange(Profile.PastCycles.Where(c => c.Until < until));
            history.Add(new(until, Profile.CycleOn(until)));
        }
        Write(Profile with { SpendingCycle = settings, PastCycles = history });
    }

    public void RememberShop(string name)
    {
        var shop = ShopNames.Record(name);
        if (!Profile.Shops.Any(s => s.Id == shop.Id))
            Write(Profile with { Shops = [.. Profile.Shops, shop] });
    }

    public void SaveName(string name) => Write(Profile with { DisplayName = name.Trim() });
    public bool HasFinancialRecords => Profile.MainAccount != null || Profile.FundAccounts.Count + Profile.Items.Count +
        Profile.PhysicalAssets.Count + Profile.IncomingPayments.Count + Profile.OwedShares.Count + Profile.HistoricalSavings.Count + Profile.IncomeReceipts.Count +
        Profile.Preferences.Count + Profile.Budgets.Count > 0;
    public void SaveRegion(RegionalPreferences preferences)
    {
        if (preferences.Currency != Profile.Region.Currency && HasFinancialRecords)
            throw new InvalidOperationException(L.T("This ledger already contains amounts in its base currency."));
        Write(Profile with { Region = preferences });
    }

    public void SetIncomeReceipt(Guid itemId, DateOnly date, IncomeReceipt? expected, decimal? amount, DateOnly receivedOn)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var key = MonthlyIncomeOverride.Key(itemId, month);
        var current = Profile.IncomeReceipts.SingleOrDefault(r => r.Id == key);
        if (current != expected)
            throw new InvalidOperationException(L.T("This deposit changed. Reopen it to see the latest entry."));
        var receipts = Profile.IncomeReceipts.Where(r => r.Id != key).ToList();
        if (amount.HasValue)
        {
            var name = current?.Name ?? MonthlyIncome.ForMonth(Profile, month).SingleOrDefault(i => i.ItemId == itemId)?.Name
                ?? throw new ArgumentException(L.T("This income is not active in that month."));
            if (receivedOn > DateOnly.FromDateTime(DateTime.Today) || receivedOn == default)
                throw new ArgumentException(L.T("Choose today or an earlier deposit date."));
            receipts.Add(new(itemId, month, name, amount.Value, receivedOn));
        }
        Write(Profile with { IncomeReceipts = receipts });
    }

    public void SaveIncomeMonth(DateOnly date, IEnumerable<IncomeMonthChange> changes)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var edits = changes.ToArray();
        if (edits.Select(e => e.ItemId).Distinct().Count() != edits.Length
            || edits.Any(e => !Profile.Items.Any(i => i.Id == e.ItemId && i.Kind == RecurringItemKind.Income && i.At(month) is { Active: true })))
            throw new ArgumentException(L.T("This income is not active in that month."));
        if (edits.Length == 0) return;
        var entries = edits.Select(e => new MonthlyIncomeOverride {
            Id = MonthlyIncomeOverride.Key(e.ItemId, month), ItemId = e.ItemId, Month = month,
            AmountChf = e.AmountChf, Note = e.AmountChf.HasValue ? e.Note.Trim() : ""
        }).ToArray();
        var ids = entries.Select(e => e.Id).ToHashSet();
        Write(Profile with { IncomeOverrides = Profile.IncomeOverrides.Where(o => !ids.Contains(o.Id)).Concat(entries).ToList() });
    }

    public void SaveFixedCostMonth(DateOnly date, IEnumerable<FixedCostMonthChange> changes)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var edits = changes.ToArray();
        if (edits.Select(e => e.ItemId).Distinct().Count() != edits.Length
            || edits.Any(e => !Profile.Items.Any(i => i.Id == e.ItemId && i.Kind == RecurringItemKind.FixedCost && i.At(month)?.ChargesIn(month) == true)))
            throw new ArgumentException(L.T("This fixed cost is not active in that month."));
        if (edits.Length == 0) return;
        var accounts = edits.Where(e => e.ChangeAccount).ToDictionary(e => e.ItemId, e => e.AccountId);
        if (accounts.Values.Any(id => id.HasValue && !Profile.FundAccounts.Any(a => a.Id == id)))
            throw new ArgumentException(L.T("Choose an account."));
        var entries = edits.Select(e => {
            var id = MonthlyFixedCostOverride.Key(e.ItemId, month);
            var prior = Profile.FixedCostOverrides.SingleOrDefault(o => o.Id == id) ?? new MonthlyFixedCostOverride { Id = id, ItemId = e.ItemId, Month = month };
            if (e.ChangeAccount)
            {
                var usual = Profile.Items.Single(i => i.Id == e.ItemId).At(month)!.AccountId;
                prior = prior with { OverridesAccount = usual != e.AccountId, AccountId = usual == e.AccountId ? null : e.AccountId };
            }
            return prior with { AmountChf = e.AmountChf, Note = e.AmountChf.HasValue ? e.Note.Trim() : "" };
        }).ToArray();
        var ids = entries.Select(e => e.Id).ToHashSet();
        var skipped = entries.Where(e => e.AmountChf == 0).Select(e => e.ItemId).ToHashSet();
        Write(Profile with {
            FixedCostOverrides = Profile.FixedCostOverrides.Where(o => !ids.Contains(o.Id)).Concat(entries).ToList(),
            FixedCostStatuses = Profile.FixedCostStatuses.Select(s => s.Month == month && skipped.Contains(s.ItemId)
                ? s with { Paid = false, PaidOn = null, AccountId = null } : s.Paid && s.Month == month && accounts.TryGetValue(s.ItemId, out var account)
                ? s with { AccountId = account } : s).ToList()
        });
    }

    public void SetFixedCostCarryFrom(DateOnly date)
    {
        if (Profile.FixedCostCarryFrom != date) Write(Profile with { FixedCostCarryFrom = date });
    }

    public void MoveSubscription(Guid id, bool subscription)
    {
        var item = Profile.Items.Single(i => i.Id == id && i.Kind == RecurringItemKind.FixedCost);
        if (item.IsSubscription == subscription) return;
        // Only regroup the existing item. Invoice keys and all dated revisions stay intact.
        Write(Profile with { Items = Profile.Items.Select(i => i.Id == id ? i with { IsSubscription = subscription } : i).ToList() });
    }

    public void SaveItem(Guid? id, RecurringItemKind kind, DateOnly from, string name, decimal amount, bool active = true, int? expectedDay = null,
        Guid? accountId = null, bool? billsPreviousMonth = null, SubscriptionBilling? billing = null)
    {
        var item = id.HasValue ? Profile.Items.Single(i => i.Id == id.Value) : new RecurringItem { Kind = kind, IsSubscription = billing != null };
        var month = new DateOnly(from.Year, from.Month, 1);
        if (accountId.HasValue && (kind != RecurringItemKind.FixedCost || !Profile.FundAccounts.Any(a => a.Id == accountId)))
            throw new ArgumentException(L.T("Choose an account."));
        var revision = new RecurringRevision { FromMonth = month, Name = name.Trim(), AmountChf = amount, Active = active, ExpectedDay = expectedDay, AccountId = accountId,
            Billing = billing ?? item.At(month)?.Billing,
            BillsPreviousMonth = kind == RecurringItemKind.FixedCost ? billsPreviousMonth ?? item.At(month)?.BillsPreviousMonth : null };
        var updated = item with { Revisions = item.Revisions.Where(r => r.FromMonth != month).Append(revision).OrderBy(r => r.FromMonth).ToList() };
        if (billing != null && Profile.FixedCostStatuses.Any(s => s.ItemId == item.Id && s.Paid && updated.At(s.Month)?.ChargesIn(s.Month) != true))
            throw new ArgumentException(L.T("This schedule would remove a paid invoice. Choose a later start month."));
        var carryFrom = Profile.FixedCostCarryFrom;
        if (carryFrom == null && kind == RecurringItemKind.FixedCost && !Profile.Items.Any(i => i.Kind == kind))
        {
            var periodStart = SpendingPeriod.For(Profile, DateOnly.FromDateTime(DateTime.Today)).Start;
            carryFrom = month < periodStart ? month : periodStart;
        }
        Write(Profile with { Items = Profile.Items.Where(i => i.Id != item.Id).Append(updated).ToList(), FixedCostCarryFrom = carryFrom });
    }

    public DateOnly? EarliestArchiveMonth(Guid itemId)
    {
        var last = Profile.FixedCostStatuses.Where(s => s.ItemId == itemId && s.Paid).Select(s => (DateOnly?)s.Month)
            .Concat(Profile.IncomeReceipts.Where(r => r.ItemId == itemId).Select(r => (DateOnly?)r.Month)).Max();
        return last?.AddMonths(1);
    }

    public void EndItem(Guid id, DateOnly from)
    {
        var month = new DateOnly(from.Year, from.Month, 1);
        var item = Profile.Items.Single(i => i.Id == id);
        if (EarliestArchiveMonth(id) is DateOnly earliest && month < earliest)
            throw new ArgumentException(L.F($"This item has a recorded payment. Choose {L.Month(earliest)} or later."));
        var previous = item.At(month) ?? item.Revisions.MinBy(r => r.FromMonth)!;
        var stopped = previous with { FromMonth = month, Active = false };
        Write(Profile with { Items = Profile.Items.Select(i => i.Id != id ? i : i with {
            Revisions = i.Revisions.Where(r => r.FromMonth < month).Append(stopped).ToList()
        }).ToList() });
    }

    public bool IsFixedCostPaid(Guid itemId, DateOnly month) => Profile.FixedCostStatuses
        .Any(s => s.Id == FixedCostStatus.Key(itemId, month) && s.Paid);

    public void SetFixedCostPaid(Guid itemId, DateOnly date, bool paid, DateOnly? paidOn = null)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        if (!Profile.Items.Any(i => i.Id == itemId && i.Kind == RecurringItemKind.FixedCost && i.At(month)?.ChargesIn(month) == true))
            throw new ArgumentException(L.T("This fixed cost is not active in that month."));
        var id = FixedCostStatus.Key(itemId, month);
        var previous = Profile.FixedCostStatuses.FirstOrDefault(s => s.Id == id);
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (paid && paidOn.HasValue && (paidOn.Value == default || paidOn.Value > today))
            throw new ArgumentException(L.T("Choose today or an earlier payment date."));
        if (previous?.Paid == paid && (!paid || paidOn == null || previous.PaidOn == paidOn)) return;
        var cost = MonthlyFixedCosts.ForMonth(Profile, month).Single(r => r.ItemId == itemId);
        if (paid && cost.Amount <= 0) throw new ArgumentException(L.T("This charge was removed for this month."));
        var status = new FixedCostStatus { Id = id, ItemId = itemId, Month = month, Paid = paid,
            AccountId = paid ? cost.AccountId : null,
            PaidOn = paid ? paidOn ?? (PersonalFinanceMath.SameMonth(today, month) ? today : null) : null };
        Write(Profile with { FixedCostStatuses = Profile.FixedCostStatuses.Where(s => s.Id != status.Id).Append(status).ToList() });
    }

    public void RemoveRevision(Guid id, DateOnly from)
    {
        var item = Profile.Items.Single(i => i.Id == id);
        var revisions = item.Revisions.Where(r => r.FromMonth != from).ToList();
        var items = Profile.Items.Where(i => i.Id != id).ToList();
        if (revisions.Count > 0) items.Add(item with { Revisions = revisions });
        var cycle = revisions.Count == 0 && Profile.SpendingCycle.SalaryId == id
            ? Profile.SpendingCycle with { SalaryId = null, StartDay = 1 } : Profile.SpendingCycle;
        Write(Profile with { Items = items, SpendingCycle = cycle });
    }

    public void SavePreferences(DateOnly from, decimal saving, decimal budget)
    {
        var month = new DateOnly(from.Year, from.Month, 1);
        Write(Profile with { Preferences = Profile.Preferences.Where(p => p.FromMonth != month)
            .Append(new SpendingPreferences { FromMonth = month, GoalSavingChf = saving, OptionalBudgetChf = budget }).OrderBy(p => p.FromMonth).ToList() });
    }

    public void SaveCategory(Guid? id, string name)
    {
        var original = Profile.Categories.SingleOrDefault(c => c.Id == id);
        var entered = name.Trim();
        var storedName = original is not null && entered == original.DisplayName ? original.Name : entered;
        if (StarterExpenseCategories.ByName(Profile.Categories.Where(c => c.Id != id), storedName) is not null)
            throw new ArgumentException(L.T("That name belongs to another category or its history. Restore that category instead."));
        var aliases = original is null ? [] : storedName == original.Name ? original.FormerNames :
            StarterExpenseCategories.Names(original).Where(n => !n.Equals(storedName, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var category = new Category { Id = original?.Id ?? Guid.NewGuid(), Name = storedName, IsActive = true,
            FormerNames = aliases, BudgetChf = original?.BudgetChf,
            Group = original?.Group, SortOrder = original?.SortOrder ?? Profile.Categories.Count + 1,
            CreatedAt = original?.CreatedAt ?? DateTimeOffset.Now };
        Write(Profile with { Categories = Profile.Categories.Where(c => c.Id != category.Id).Append(category).OrderBy(c => c.SortOrder).ToList() });
    }

    // Deletion removes a category from entry choices; retained identity keeps older expenses intact.
    public void DeleteCategory(Guid id)
    {
        _ = Profile.Categories.Single(c => c.Id == id);
        if (Profile.Categories.Count(c => c.IsActive) <= 1) throw new ArgumentException(L.T("Keep at least one expense category."));
        Write(Profile with { Categories = Profile.Categories.Select(c => c.Id != id ? c : new Category {
            Id = c.Id, Name = c.Name, FormerNames = c.FormerNames, Group = c.Group, BudgetChf = c.BudgetChf, SortOrder = c.SortOrder, IsActive = false, CreatedAt = c.CreatedAt }).ToList() });
    }

    public void ReplaceFromCloud(FinanceProfile profile)
    {
        Validate(profile);
        if (File.Exists(_path)) File.Copy(_path, _path + ".before-sync", true);
        Write(profile);
    }

    public static void Validate(FinanceProfile profile)
    {
        L.Validate(profile.Region);
        static bool ValidCycle(SpendingCycleSettings? cycle) => cycle is { StartDay: >= 1 and <= 31 }
            && (cycle.Pattern is not IncomePattern pattern || Enum.IsDefined(pattern))
            && !(cycle.SalaryId.HasValue && cycle.IncludeMainBalance);
        if (profile.PastCycles == null || profile.PastCycles.DistinctBy(c => c.Until).Count() != profile.PastCycles.Count ||
            profile.PastCycles.Any(c => c.Until == default || !ValidCycle(c.Settings)))
            throw new ArgumentException(L.T("Check the spending period dates."));
        if (profile.HoldingSales == null || profile.HoldingSales.Select(s => s.Id).Distinct().Count() != profile.HoldingSales.Count ||
            profile.HoldingSales.Any(s => s.Units <= 0 || s.Gross <= 0 || s.Fees < 0 || s.Fees > s.Gross || s.ReleasedCost < 0 ||
                !profile.FundAccounts.Any(a => a.Id == s.AccountId && a.Investment)))
            throw new ArgumentException(L.T("Check the units, proceeds, fees and sale date."));
        if (!ValidCycle(profile.SpendingCycle))
            throw new ArgumentException(L.T("Check the spending period dates."));
        if (profile.Shops is null || profile.Shops.Any(s => string.IsNullOrWhiteSpace(s.Name) || s.Id != ShopNames.Record(s.Name).Id)
            || profile.Shops.DistinctBy(s => s.Id).Count() != profile.Shops.Count)
            throw new ArgumentException(L.T("Check the saved shop names."));
        static bool Money(decimal value) => value >= 0 && decimal.Round(value, 2) == value;
        static bool Month(DateOnly date) => date != default && date.Day == 1;
        if (profile.IncomeReceipts is null || profile.IncomeReceipts.DistinctBy(r => r.Id).Count() != profile.IncomeReceipts.Count
            || profile.IncomeReceipts.Any(r => r.ItemId == Guid.Empty || !Month(r.Month) || r.ReceivedOn == default
                || string.IsNullOrWhiteSpace(r.Name) || r.Amount <= 0 || !Money(r.Amount)))
            throw new ArgumentException(L.T("Check the deposit month, date and amount."));
        if (profile.AccountCategories is null || profile.AccountCategories.Any(c => c.Id == Guid.Empty || string.IsNullOrWhiteSpace(c.Name))
            || CapitalCategory.BuiltIn.Concat(profile.AccountCategories).DistinctBy(c => c.Id).Count() != CapitalCategory.BuiltIn.Count + profile.AccountCategories.Count
            || CapitalCategory.BuiltIn.Concat(profile.AccountCategories).DistinctBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase).Count() != CapitalCategory.BuiltIn.Count + profile.AccountCategories.Count)
            throw new ArgumentException(L.T("Use a unique name for each account category."));
        if (profile.MainAccount is { } main &&
            (string.IsNullOrWhiteSpace(main.Name) || main.OpeningDate == default || decimal.Round(main.OpeningBalance, 2) != main.OpeningBalance
            || profile.FundAccounts?.Any(a => a.Name.Equals(main.Name, StringComparison.OrdinalIgnoreCase)) == true))
            throw new ArgumentException(L.T("Check the main account name, opening date and balance. Each account needs its own name."));
        if (profile.FundAccounts is null || profile.FundTransfers is null ||
            profile.FundAccounts.Any(a => a.Id == Guid.Empty || string.IsNullOrWhiteSpace(a.Name) || decimal.Round(a.OpeningBalance, 2) != a.OpeningBalance)
            || profile.FundAccounts.DistinctBy(a => a.Id).Count() != profile.FundAccounts.Count
            || profile.FundAccounts.DistinctBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase).Count() != profile.FundAccounts.Count
            || profile.FundTransfers.DistinctBy(t => t.Id).Count() != profile.FundTransfers.Count
            || profile.FundTransfers.Any(t => t.Id == Guid.Empty || t.From == t.To || t.First == default || t.Until < t.First ||
                t.Amount <= 0 || !Money(t.Amount) || t.From.HasValue && !profile.FundAccounts.Any(a => a.Id == t.From) ||
                t.To.HasValue && !profile.FundAccounts.Any(a => a.Id == t.To)))
            throw new ArgumentException(L.T("Check account names, transfer accounts, dates and amounts."));
        if (profile.FundAccounts.Any(a => a.Spending && a.Investment) || profile.FundTransfers.Any(t => t.Pattern?.Valid() == false))
            throw new ArgumentException(L.T("Check the account type and transfer schedule."));
        void CheckStatement(ForeignStatement? snapshot, decimal opening)
        {
            if (snapshot != null && (!L.Currencies.Contains(snapshot.Currency) || snapshot.Currency == profile.Region.Currency ||
                snapshot.LedgerRate <= 0 || snapshot.RateDate == default || snapshot.Converted != opening))
                throw new ArgumentException(L.T("Check the original balance, currency and exchange rate."));
        }
        if (profile.MainAccount is { } primary) CheckStatement(primary.StatementCurrency, primary.OpeningBalance);
        foreach (var fund in profile.FundAccounts) CheckStatement(fund.StatementCurrency, fund.OpeningBalance);
        PeriodBudgets.Validate(profile);
        if (profile.PhysicalAssets is null || profile.PhysicalAssets.DistinctBy(a => a.Id).Count() != profile.PhysicalAssets.Count ||
            profile.PhysicalAssets.Any(a => a.Id == Guid.Empty || !Enum.IsDefined(a.Kind) || string.IsNullOrWhiteSpace(a.Name) ||
                a.ValuedOn == default || a.Value < 0 || !Money(a.Value) || a.FineGrams is <= 0 ||
                a.FineGrams.HasValue && PhysicalAsset.SpotId(a.Kind) == null ||
                a.SpotPerGram is decimal spot && (spot <= 0 || a.FineGrams is not decimal grams || PhysicalAsset.MetalValue(grams, spot) != a.Value)))
            throw new ArgumentException(L.T("Check the asset name, value and valuation date."));
        if (profile.OwedShares is null || profile.OwedShares.DistinctBy(s => s.Id).Count() != profile.OwedShares.Count ||
            profile.OwedShares.Any(s => s.Id == Guid.Empty || string.IsNullOrWhiteSpace(s.Person) || s.Person.Length > 100 ||
                string.IsNullOrWhiteSpace(s.Reason) || s.Reason.Length > 300 || !Money(s.Amount) || s.Amount <= 0))
            throw new ArgumentException(L.T("Enter a person, a reason and a positive share amount."));
        if (profile.IncomingPayments is null || profile.IncomingPayments.DistinctBy(p => p.Id).Count() != profile.IncomingPayments.Count ||
            profile.IncomingPayments.Any(p => p.Id == Guid.Empty || p.Date == default || !Money(p.Amount) || p.Amount <= 0 ||
                !Enum.IsDefined(p.Kind) || p.IsEarnings && p.Kind != MoneyInKind.Other ||
                p.Note is null || p.Note.Length > 300 || p.ExpenseId.HasValue && p.Kind != MoneyInKind.Repayment ||
                p.AccountId.HasValue && !profile.FundAccounts.Any(a => a.Id == p.AccountId)))
            throw new ArgumentException(L.T("Check the receiving account, date and amount."));
        if (profile.HoldingMarks is null || profile.HoldingMarks.DistinctBy(x => x.Id).Count() != profile.HoldingMarks.Count
            || profile.HoldingMarks.Any(x => x.UnitValue < 0 || x.Date == default || string.IsNullOrWhiteSpace(x.Currency)))
            throw new ArgumentException(L.T("Check the saved valuation."));
        if (profile.Holdings is null || profile.Holdings.DistinctBy(h => h.Id).Count() != profile.Holdings.Count ||
            profile.Holdings.Any(h => h.Id == Guid.Empty || !profile.FundAccounts.Any(a => a.Id == h.AccountId && a.Investment)
                || !Enum.IsDefined(h.Kind) || string.IsNullOrWhiteSpace(h.Name) || h.Units <= 0 || h.Cost < 0 || h.UnitValue < 0 || h.AsOf == default))
            throw new ArgumentException(L.T("Check the holding, units, cost and valuation."));
        if (profile.Items is null || profile.Preferences is null || profile.Categories is null || profile.FixedCostStatuses is null || profile.IncomeOverrides is null || profile.FixedCostOverrides is null
            || profile.HistoricalSavings is null
            || profile.HistoricalSavings.Select(s => s.Id).Distinct().Count() != profile.HistoricalSavings.Count
            || profile.HistoricalSavings.Any(s => s.Id == Guid.Empty || !Month(s.Month) || string.IsNullOrWhiteSpace(s.Name)
                || !Money(s.AmountChf) || s.OpenChf is decimal open && !Money(open))
            || profile.FixedCostOverrides.Select(o => o.Id).Distinct().Count() != profile.FixedCostOverrides.Count
            || profile.FixedCostOverrides.Any(o => o.ItemId == Guid.Empty || !Month(o.Month) || o.Id != MonthlyFixedCostOverride.Key(o.ItemId, o.Month)
                || (o.AmountChf is decimal cost && !Money(cost)) || o.Note is null || o.Note.Length > 300)
            || profile.IncomeOverrides.Select(o => o.Id).Distinct().Count() != profile.IncomeOverrides.Count
            || profile.IncomeOverrides.Any(o => o.ItemId == Guid.Empty || !Month(o.Month) || o.Id != MonthlyIncomeOverride.Key(o.ItemId, o.Month)
                || (o.AmountChf is decimal amount && !Money(amount)) || o.Note is null || o.Note.Length > 300)
            || profile.FixedCostStatuses.Select(s => s.Id).Distinct().Count() != profile.FixedCostStatuses.Count
            || profile.FixedCostStatuses.Any(s => s.ItemId == Guid.Empty || !Month(s.Month) || s.Id != FixedCostStatus.Key(s.ItemId, s.Month))
            || profile.Items.Select(i => i.Id).Distinct().Count() != profile.Items.Count
            || profile.Items.Any(i => i.Id == Guid.Empty || !Enum.IsDefined(i.Kind) || i.Revisions is null || i.Revisions.Count == 0
                || i.IsSubscription && i.Kind != RecurringItemKind.FixedCost
                || i.Revisions.Any(r => r.Billing is { } b && (i.Kind != RecurringItemKind.FixedCost
                    || b.AnnualMonth is < 1 or > 12 || b.NoticeDays is < 0 or > 365
                    || b.FirstCharge is DateOnly first && (first.Day != r.ExpectedDay || b.AnnualMonth is int annual && first.Month != annual)
                    || b.OriginalCurrency != null && (!L.Currencies.Contains(b.OriginalCurrency) || b.OriginalAmount is not > 0 || b.RateDate == null)))
                || i.Revisions.Select(r => r.FromMonth).Distinct().Count() != i.Revisions.Count
                || i.Revisions.Any(r => !Month(r.FromMonth) || string.IsNullOrWhiteSpace(r.Name) || !Money(r.AmountChf) || r.ExpectedDay is < 1 or > 31))
            || profile.Preferences.Select(p => p.FromMonth).Distinct().Count() != profile.Preferences.Count
            || profile.Preferences.Any(p => !Month(p.FromMonth) || !Money(p.GoalSavingChf) || !Money(p.OptionalBudgetChf))
            || !profile.Categories.Any(c => c.IsActive)
            || profile.Categories.Any(c => c.Id == Guid.Empty || string.IsNullOrWhiteSpace(c.Name) || c.FormerNames is null)
            || profile.Categories.Select(c => c.Id).Distinct().Count() != profile.Categories.Count
            || profile.Categories.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.Categories.Count)
            throw new ArgumentException(L.T("Check names, unique categories, effective months and amounts (maximum two decimal places)."));
        var names = profile.Categories.SelectMany(c => c.FormerNames.Append(c.Name).Select(n => (Name: n.Trim(), c.Id)));
        if (names.GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Select(n => n.Id).Distinct().Count() > 1))
            throw new ArgumentException(L.T("That name belongs to another category or its history. Restore that category instead."));
    }

    private void Write(FinanceProfile profile)
    {
        if (_loadFailed) throw new IOException(Error);
        Validate(profile);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(_path + ".tmp", _path, true);
        Profile = profile; Error = ""; Changed?.Invoke(this, EventArgs.Empty);
    }
}
