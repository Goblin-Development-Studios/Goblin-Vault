using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed record MonthlyIncomeEntry(Guid ItemId, string Name, decimal DefaultAmount,
    decimal Amount, int? ExpectedDay, bool IsAdjusted, string Note);

public static class MonthlyIncome
{
    public static IReadOnlyList<MonthlyIncomeEntry> ForMonth(FinanceProfile profile, DateOnly date)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var rows = new List<MonthlyIncomeEntry>();
        foreach (var item in profile.Items.Where(i => i.Kind == RecurringItemKind.Income))
        {
            if (item.At(month) is not { Active: true } template) continue;
            var saved = profile.IncomeOverrides.SingleOrDefault(o => o.Id == MonthlyIncomeOverride.Key(item.Id, month));
            var adjusted = saved?.AmountChf is not null;
            rows.Add(new(item.Id, template.Name, template.AmountChf, saved?.AmountChf ?? template.AmountChf,
                template.ExpectedDay, adjusted, adjusted ? saved!.Note : ""));
        }
        return rows;
    }
}
