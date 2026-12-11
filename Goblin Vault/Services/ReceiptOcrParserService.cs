using System.Globalization;
using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class ReceiptOcrParserService : IReceiptOcrParserService
{
    private static readonly Regex DateRegex = new(
        @"(?<!\d)(?<date>(\d{1,2}[./-]\d{1,2}[./-]\d{2,4})|(\d{4}[./-]\d{1,2}[./-]\d{1,2}))(?!\d)",
        RegexOptions.Compiled);

    private static readonly string[] MerchantNoise =
    {
        "receipt",
        "quittung",
        "beleg",
        "rechnung",
        "mwst",
        "vat",
        "total",
        "summe",
        "datum",
        "date",
        "time",
        "zeit",
        "terminal",
        "transaktion",
        "transaction",
        "kasse",
        "cashier"
    };

    public static IReceiptOcrParserService Instance { get; } = new ReceiptOcrParserService();

    public ReceiptOcrSuggestion BuildSuggestion(string ocrText, string fileName)
    {
        var lines = SplitLines(ocrText);
        var signals = new List<string>();
        var merchant = FindMerchant(lines);
        var date = FindDate(lines);
        var products = ReceiptLineParser.Parse(lines, merchant);
        var amount = products.Total;

        if (!string.IsNullOrWhiteSpace(merchant))
        {
            signals.Add("merchant");
        }
        else if (!string.IsNullOrWhiteSpace(fileName))
        {
            merchant = CleanFileName(fileName);

            if (!string.IsNullOrWhiteSpace(merchant))
            {
                signals.Add("file-name merchant");
            }
        }

        if (date.HasValue)
        {
            signals.Add("date");
        }

        if (amount.HasValue)
        {
            signals.Add("amount");
        }

        var confidence = CalculateConfidence(ocrText, merchant, date, amount);
        var summary = BuildSummary(merchant, date, amount, confidence);

        return new ReceiptOcrSuggestion
        {
            Merchant = merchant,
            Date = date,
            AmountChf = amount,
            Confidence = confidence,
            Summary = summary,
            Items = products.Items,
            Fees = products.Fees,
            HasFeeLines = products.HasFeeLines,
            SummaryCandidate = products.SummaryCandidate,
            RoundingChf = products.Rounding,
            HasRounding = products.HasRounding,
            Warnings = products.Warnings,
            Signals = signals
        };
    }

    private static IReadOnlyList<string> SplitLines(string ocrText)
    {
        return ocrText
            .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
    }

    private static string FindMerchant(IReadOnlyList<string> lines)
    {
        if (KnownMerchant(lines) is { } known) return known;
        for (var i = 1; i < Math.Min(lines.Count, 10); i++)
        {
            if (!ReceiptLineParser.OrderNumber.IsMatch(lines[i])) continue;
            var restaurant = NormalizeMerchantLine(lines[i - 1]);
            if (restaurant.Any(char.IsLetter) && !restaurant.Contains("receipt", StringComparison.OrdinalIgnoreCase))
                return ProductSpending.CleanName(restaurant);
        }
        foreach (var line in lines.Take(8))
        {
            var candidate = NormalizeMerchantLine(line);

            if (candidate.Length < 3 ||
                candidate.Any(char.IsDigit) ||
                MerchantNoise.Any(noise => candidate.Contains(noise, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            return candidate;
        }

        return string.Empty;
    }

    // A numbered branch header or the retailer's domain survives even when the
    // logo is unreadable. Valora also operates other shops.
    public static string? KnownMerchant(IReadOnlyList<string> lines)
    {
        if (lines.Any(line => Regex.IsMatch(line.Trim(),
            @"^(?:(?:www\.)?k[-.]?kiosk\.ch/?|k[\s.-]*k[i1l][o0]sk(?:\s+(?:[\p{L}\s-]*[-\s])?\d{3,6})?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))) return "kkiosk";
        if (lines.Any(line => Regex.IsMatch(line, @"\bDenn[ec][rv]\s+Team\b|^Denner$", RegexOptions.IgnoreCase))) return "Denner";
        if (lines.Any(line => Regex.IsMatch(line, @"\bCoop\s+Genossenschaft|^Für mich und dich\.?$", RegexOptions.IgnoreCase))) return "Coop";
        return null;
    }

    private static string NormalizeMerchantLine(string line)
    {
        return line
            .Replace("|", " ")
            .Replace("*", " ")
            .Replace("_", " ")
            .Trim(' ', '-', ':', '.', ',');
    }

    private static DateOnly? FindDate(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            var ordered = Regex.Match(line, @"(?:ordered\s+on|bestellt\s+am|ordinato\s+il|commandé\s+le)\s*[:.]?\s*(\d{1,2}\.?\s+\p{L}+\.?\s+\d{4})\b", RegexOptions.IgnoreCase);
            if (!ordered.Success) continue;
            foreach (var language in new[] { "en", "de", "it", "fr" })
                if (DateOnly.TryParse(ordered.Groups[1].Value, CultureInfo.GetCultureInfo(language), DateTimeStyles.AllowWhiteSpaces, out var date))
                    return date;
        }
        foreach (var line in lines)
        {
            var match = DateRegex.Match(line);

            if (!match.Success)
            {
                continue;
            }

            if (TryParseDate(match.Groups["date"].Value, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static bool TryParseDate(string value, out DateOnly date)
    {
        var formats = new[]
        {
            "d.M.yyyy",
            "dd.MM.yyyy",
            "d.M.yy",
            "dd.MM.yy",
            "d/M/yyyy",
            "dd/MM/yyyy",
            "d/M/yy",
            "dd/MM/yy",
            "d-M-yyyy",
            "dd-MM-yyyy",
            "yyyy-MM-dd",
            "yyyy/MM/dd",
            "yyyy.MM.dd"
        };

        foreach (var format in formats)
        {
            if (DateOnly.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                return true;
            }
        }

        return DateOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out date);
    }

    private static decimal CalculateConfidence(
        string ocrText,
        string merchant,
        DateOnly? date,
        decimal? amount)
    {
        var confidence = 0.10m;

        if (!string.IsNullOrWhiteSpace(ocrText))
        {
            confidence += 0.15m;
        }

        if (!string.IsNullOrWhiteSpace(merchant))
        {
            confidence += 0.20m;
        }

        if (date.HasValue)
        {
            confidence += 0.25m;
        }

        if (amount.HasValue)
        {
            confidence += 0.30m;
        }

        return Math.Min(0.95m, confidence);
    }

    private static string BuildSummary(
        string merchant,
        DateOnly? date,
        decimal? amount,
        decimal confidence)
    {
        var merchantDisplay = string.IsNullOrWhiteSpace(merchant) ? "merchant pending" : merchant;
        var dateDisplay = date?.ToString("yyyy-MM-dd") ?? "date pending";
        var amountDisplay = amount.HasValue ? $"CHF {amount.Value:N2}" : "amount pending";

        return $"{merchantDisplay} | {dateDisplay} | {amountDisplay} | {confidence:0.00}";
    }

    private static string CleanFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName)
            .Replace("_", " ")
            .Replace("-", " ")
            .Trim();

        return name.Length > 48 ? name[..48] : name;
    }
}
