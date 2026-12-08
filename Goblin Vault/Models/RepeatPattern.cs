namespace Goblin_Vault.Models;

public sealed record RepeatPattern(ExpenseFrequency Unit, int Interval = 1, int Weekdays = 0)
{
    // Monday is bit zero. An empty mask follows the weekday of the original date.
    public bool Valid() => Enum.IsDefined(Unit) && Interval is >= 1 and <= 999
        && Weekdays is >= 0 and < 128 && (Unit == ExpenseFrequency.Weekly || Weekdays == 0);

    public static int Weekday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    public DateOnly? At(DateOnly first, int index)
    {
        if (!Valid() || index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        long offset = (long)index * Interval;
        if (Unit is ExpenseFrequency.Monthly or ExpenseFrequency.Yearly)
        {
            var months = offset * (Unit == ExpenseFrequency.Yearly ? 12 : 1);
            return months <= (9999 - first.Year) * 12 + 12 - first.Month ? first.AddMonths((int)months) : null;
        }
        if (Unit == ExpenseFrequency.Weekly)
        {
            var anchor = Weekday(first);
            var mask = Weekdays == 0 ? 1 << anchor : Weekdays;
            var selected = Enumerable.Range(0, 7).Where(i => (mask & (1 << i)) != 0).ToArray();
            var partial = selected.Where(i => i >= anchor).ToArray();
            if (index < partial.Length) offset = partial[index] - anchor;
            else
            {
                var remaining = index - partial.Length;
                offset = (1L + remaining / selected.Length) * Interval * 7 + selected[remaining % selected.Length] - anchor;
            }
        }
        return offset <= DateOnly.MaxValue.DayNumber - first.DayNumber ? first.AddDays((int)offset) : null;
    }

    public int CountThrough(DateOnly first, DateOnly through)
    {
        // There can be at most one occurrence per day.
        int low = 0, high = Math.Max(0, through.DayNumber - first.DayNumber + 1);
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (At(first, mid) is DateOnly date && date <= through) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    public IEnumerable<DateOnly> Dates(DateOnly first, DateOnly from, DateOnly until)
    {
        var index = from <= first ? 0 : CountThrough(first, from.AddDays(-1));
        while (At(first, index++) is DateOnly due && due <= until) yield return due;
    }
}
