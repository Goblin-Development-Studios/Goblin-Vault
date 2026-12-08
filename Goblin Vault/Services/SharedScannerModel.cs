using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

// Each bucket has a fixed meaning across all clients. Only the bucket index and a vote leave the editor.
internal static class SharedScannerModel
{
    internal const int TotalPattern = 4;
    internal const int Patterns = 5;
    internal const int Weeks = 4;
    internal static long Week(DateTimeOffset utc)
    {
        var monday = utc.UtcDateTime.Date.AddDays(-(((int)utc.UtcDateTime.DayOfWeek + 6) % 7));
        return new DateTimeOffset(monday).ToUnixTimeMilliseconds();
    }
    internal const long WeekMs = 7 * 24 * 3600 * 1000L;
    internal static readonly string[] Keys = ["unit", "zero", "letterO", "letterL", "total"];
    private static readonly Regex[] Shapes = [
        new(@"(?<=\d)(\s*[mc])[1I]\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"(?<=\d)[Oo](?=\d)", RegexOptions.CultureInvariant),
        new(@"(?<=\p{L})0(?=\p{L})", RegexOptions.CultureInvariant),
        new(@"(?<=\p{L})1(?=\p{L})", RegexOptions.CultureInvariant)
    ];

    // A coincidentally equal product price is insufficient evidence for a learned total.
    internal static bool SummaryShape(string line) => Regex.IsMatch(line,
        @"\b(?:total\w*|somme|solde|balance|payable|betrag|importo|montant)\b|[\[(]\s*\d{1,3}\s*[\])]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string Candidate(string raw, int index) => Shapes[index].Replace(raw, m => index switch {
        0 => m.Groups[1].Value + "l", 1 => "0", 2 => char.IsUpper(raw[m.Index - 1]) && char.IsUpper(raw[m.Index + 1]) ? "O" : "o",
        _ => char.IsUpper(raw[m.Index - 1]) && char.IsUpper(raw[m.Index + 1]) ? "L" : "l"
    });
    internal static string Suggest(string name, int active)
    {
        for (var i = 0; i < Shapes.Length; i++)
            if ((active & (1 << i)) != 0) name = Candidate(name, i);
        return name;
    }

    // Infer a vote only where the user's final spelling resolves this specific ambiguity.
    internal static IEnumerable<(int Index, bool Yes)> Votes(string raw, string reviewed)
    {
        var equal = StringComparer.OrdinalIgnoreCase;
        for (var i = 0; i < Shapes.Length; i++)
        {
            var candidate = Candidate(raw, i);
            if (equal.Equals(candidate, raw)) continue;
            if (equal.Equals(reviewed, candidate)) yield return (i, true);
            else if (equal.Equals(reviewed, raw)) yield return (i, false);
        }
    }

    internal sealed record ShownProduct(string Raw, string Displayed, decimal? Price, bool Personal, int FinalIndex, bool Summary);

    internal static ScanFeedback Review(IReadOnlyList<ShownProduct> shown, IReadOnlyList<ExpenseItem> saved,
        bool headerChanged, ReceiptProductSuggestion? summary, decimal total, decimal rounding, DateTimeOffset confirmed)
    {
        bool edited = headerChanged || shown.Count != saved.Count;
        int yes = 0, no = 0;
        void Vote(int index, bool positive) { if (positive) yes |= 1 << index; else no |= 1 << index; }
        foreach (var original in shown)
        {
            if (original.FinalIndex < 0 || original.FinalIndex >= saved.Count) { edited = true; continue; }
            var final = saved[original.FinalIndex];
            edited |= original.Displayed != final.ProductName || original.Price != final.AmountChf;
            if (!original.Personal)
                foreach (var vote in Votes(original.Raw, final.ProductName)) Vote(vote.Index, vote.Yes);
        }
        if (summary is { AmountChf: decimal candidate })
        {
            if (shown.Any(s => s.Summary && s.FinalIndex >= 0) || saved.Any(i => i.ProductName == summary.ProductName))
                Vote(TotalPattern, false);
            else if (total == candidate && saved.Sum(i => i.AmountChf) + rounding == total)
                Vote(TotalPattern, true);
        }
        return new(Guid.NewGuid().ToString("N"), Week(confirmed), edited, yes & ~no, no & ~yes);
    }

    internal static int Fit(IEnumerable<Dictionary<string,int>> weeks)
    {
        var data = weeks.Where(w => w.GetValueOrDefault("members") >= 3).ToArray();
        var mask = 0;
        for (int i = 0; i < Patterns; i++)
        {
            var key = Keys[i];
            // Three supporters in the SAME week guarantees three different accounts.
            if (!data.Any(w => w.GetValueOrDefault(key + "Y") >= 3)) continue;
            var yes = data.Sum(w => (long)w.GetValueOrDefault(key + "Y"));
            var no = data.Sum(w => (long)w.GetValueOrDefault(key + "N"));
            if (yes * 5 >= (yes + no) * 4) mask |= 1 << i;
        }
        return mask;
    }
}

internal sealed record ScanFeedback(string Id, long Week, bool Edited, int Yes, int No);
