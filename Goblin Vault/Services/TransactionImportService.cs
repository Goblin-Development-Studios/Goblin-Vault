using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class TransactionImportService : ITransactionImportService
{
    private readonly ICategoryLearningService _categoryLearningService;

    private static readonly IReadOnlyList<ImportSourcePreset> ImportPresets = new[]
    {
        new ImportSourcePreset
        {
            Name = "Auto detect",
            Description = "Reads common CSV headers and picks the delimiter automatically."
        },
        new ImportSourcePreset
        {
            Name = "Goblin CSV",
            Description = "Date, Description, Merchant, Amount, Category.",
            Delimiter = ',',
            DateIndex = 0,
            DescriptionIndex = 1,
            MerchantIndex = 2,
            AmountIndex = 3,
            CategoryIndex = 4
        },
        new ImportSourcePreset
        {
            Name = "Swiss bank CSV",
            Description = "Generic Swiss semicolon export with Betrag/Belastung/Gutschrift columns.",
            Delimiter = ';',
            DateAliases = new[] { "datum", "buchungstag", "buchungsdatum", "valutadatum", "valuta" },
            DescriptionAliases = new[] { "buchungstext", "beschreibung", "mitteilung", "verwendungszweck", "details" },
            MerchantAliases = new[] { "gegenpartei", "empfaenger", "empfanger", "name", "partner" },
            AmountAliases = new[] { "betrag", "betragchf", "umsatz" },
            DebitAliases = new[] { "belastung", "belastungchf", "soll" },
            CreditAliases = new[] { "gutschrift", "gutschriftchf", "haben" }
        },
        new ImportSourcePreset
        {
            Name = "PostFinance CSV",
            Description = "PostFinance-style semicolon export.",
            Delimiter = ';',
            DateAliases = new[] { "buchungstag", "valuta", "datum" },
            DescriptionAliases = new[] { "avisierungstext", "buchungstext", "details" },
            MerchantAliases = new[] { "auftraggeber", "beguenstigter", "begunstigter", "gegenpartei" },
            AmountAliases = new[] { "betrag", "betragchf" },
            DebitAliases = new[] { "belastung", "belastungchf" },
            CreditAliases = new[] { "gutschrift", "gutschriftchf" }
        },
        new ImportSourcePreset
        {
            Name = "Revolut CSV",
            Description = "Revolut card/account export.",
            Delimiter = ',',
            DateAliases = new[] { "completeddate", "starteddate", "date" },
            DescriptionAliases = new[] { "description", "reference", "type" },
            MerchantAliases = new[] { "description", "merchant" },
            AmountAliases = new[] { "amount", "paidout", "fee" },
            CreditAliases = new[] { "paidin" }
        },
        new ImportSourcePreset
        {
            Name = "Neon CSV",
            Description = "Neon-style Swiss card/account export.",
            Delimiter = ';',
            DateAliases = new[] { "datum", "buchungsdatum", "valutadatum" },
            DescriptionAliases = new[] { "beschreibung", "details", "referenz" },
            MerchantAliases = new[] { "haendler", "handler", "händler", "gegenpartei", "name" },
            AmountAliases = new[] { "betrag", "betragchf", "amount" }
        }
    };

    public static ITransactionImportService Instance { get; } = new TransactionImportService(
        CategoryLearningService.Instance);

    public TransactionImportService(ICategoryLearningService categoryLearningService)
    {
        _categoryLearningService = categoryLearningService;
    }

    public IReadOnlyList<ImportSourcePreset> Presets => ImportPresets;

    public async Task<TransactionImportResult> ImportCsvAsync(
        Stream stream,
        string sourceName,
        ImportSourcePreset preset,
        IReadOnlyList<Category> categories,
        IReadOnlyCollection<Transaction> existingTransactions)
    {
        try
        {
            var batchId = Guid.NewGuid();
            var startedAt = DateTimeOffset.Now;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var text = await reader.ReadToEndAsync();

            if (string.IsNullOrWhiteSpace(text))
            {
                return Error(sourceName, "The import file is empty.");
            }

            var lines = text
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n')
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToArray();

            if (lines.Length == 0)
            {
                return Error(sourceName, "The import file has no readable rows.");
            }

            var delimiter = preset.Delimiter ?? DetectDelimiter(lines[0]);
            var rows = lines
                .Select(line => ParseCsvLine(line, delimiter))
                .Where(row => row.Count > 0)
                .ToArray();

            if (rows.Length == 0)
            {
                return Error(sourceName, "The import file has no readable rows.");
            }

            var map = ColumnMap.FromHeader(rows[0], preset);
            var startIndex = map.HasRequiredColumns ? 1 : 0;

            if (!map.HasRequiredColumns)
            {
                map = preset.HasPositionalColumns
                    ? ColumnMap.FromPreset(preset)
                    : ColumnMap.Positional();
            }

            var duplicateKeys = existingTransactions
                .SelectMany(CreateDuplicateKeys)
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .ToHashSet(StringComparer.Ordinal);
            var imported = new List<Transaction>();
            var importedCount = 0;
            var duplicateCount = 0;
            var invalidCount = 0;
            var flaggedCount = 0;
            var rowsRead = 0;

            for (var index = startIndex; index < rows.Length; index++)
            {
                rowsRead++;

                if (!TryCreateTransaction(
                        rows[index],
                        map,
                        sourceName,
                        batchId,
                        categories,
                        out var transaction,
                        out var duplicateKey))
                {
                    invalidCount++;
                    continue;
                }

                if (!duplicateKeys.Add(duplicateKey))
                {
                    duplicateCount++;
                    continue;
                }

                imported.Add(transaction);
                importedCount++;

                if (transaction.ReviewStatus == ReviewStatus.NeedsReview)
                {
                    flaggedCount++;
                }
            }

            return new TransactionImportResult
            {
                BatchId = batchId,
                SourceName = sourceName,
                SourcePresetName = preset.Name,
                StartedAt = startedAt,
                CompletedAt = DateTimeOffset.Now,
                RowsRead = rowsRead,
                RowsImported = importedCount,
                RowsSkippedDuplicate = duplicateCount,
                RowsSkippedInvalid = invalidCount,
                RowsFlaggedReview = flaggedCount,
                Transactions = imported
            };
        }
        catch (Exception ex)
        {
            return Error(sourceName, $"Import failed: {ex.Message}");
        }
    }

    private static TransactionImportResult Error(string sourceName, string message)
    {
        return new TransactionImportResult
        {
            SourceName = sourceName,
            ErrorMessage = message
        };
    }

    private bool TryCreateTransaction(
        IReadOnlyList<string> row,
        ColumnMap map,
        string sourceName,
        Guid batchId,
        IReadOnlyList<Category> categories,
        out Transaction transaction,
        out string duplicateKey)
    {
        transaction = new Transaction();
        duplicateKey = string.Empty;

        if (!TryParseDate(Get(row, map.DateIndex), out var date))
        {
            return false;
        }

        if (!TryParseAmount(row, map, out var amountChf) || amountChf <= 0)
        {
            return false;
        }

        var description = CleanText(Get(row, map.DescriptionIndex));
        var merchant = CleanText(Get(row, map.MerchantIndex));

        if (string.IsNullOrWhiteSpace(description) && string.IsNullOrWhiteSpace(merchant))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            description = merchant;
        }

        if (string.IsNullOrWhiteSpace(merchant))
        {
            merchant = GuessMerchant(description);
        }

        var rowCategory = CleanText(Get(row, map.CategoryIndex));
        var suggestion = _categoryLearningService.SuggestCategory(rowCategory, description, merchant, categories);
        duplicateKey = CreateDuplicateKey(date, amountChf, description, merchant);

        transaction = new Transaction
        {
            Date = date,
            Description = description,
            Merchant = merchant,
            AmountChf = amountChf,
            Category = suggestion.Category,
            PaymentType = PaymentType.Unknown,
            SourceType = SourceType.CsvImport,
            ReviewStatus = suggestion.Confidence >= 0.78m
                ? ReviewStatus.Pending
                : ReviewStatus.NeedsReview,
            Confidence = suggestion.Confidence,
            ImportBatchId = batchId,
            OriginalSourceRef = sourceName,
            OriginalRowHash = duplicateKey
        };

        return true;
    }

    private static char DetectDelimiter(string header)
    {
        var candidates = new[] { ';', ',', '\t' };
        return candidates
            .Select(delimiter => new
            {
                Delimiter = delimiter,
                Count = ParseCsvLine(header, delimiter).Count
            })
            .OrderByDescending(candidate => candidate.Count)
            .First()
            .Delimiter;
    }

    private static IReadOnlyList<string> ParseCsvLine(string line, char delimiter)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var current = line[i];

            if (current == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    value.Append('"');
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (current == delimiter && !inQuotes)
            {
                fields.Add(value.ToString().Trim());
                value.Clear();
                continue;
            }

            value.Append(current);
        }

        fields.Add(value.ToString().Trim());
        return fields;
    }

    private static bool TryParseDate(string value, out DateOnly date)
    {
        value = CleanText(value);

        if (DateOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out date) ||
            DateOnly.TryParse(value, CultureInfo.GetCultureInfo("de-CH"), DateTimeStyles.None, out date) ||
            DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        var formats = new[]
        {
            "yyyy-MM-dd",
            "dd.MM.yyyy",
            "d.M.yyyy",
            "dd/MM/yyyy",
            "d/M/yyyy",
            "MM/dd/yyyy",
            "M/d/yyyy",
            "yyyyMMdd"
        };

        if (DateTime.TryParseExact(
                value,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDateTime))
        {
            date = DateOnly.FromDateTime(parsedDateTime);
            return true;
        }

        date = default;
        return false;
    }

    // Reconciliation reads signed bank postings without creating expenses or altering the vault.
    public static async Task<(List<BankEntry> Entries, int Skipped)> ReadStatement(Stream stream, ImportSourcePreset preset)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, true, leaveOpen: true);
        var first = await reader.ReadLineAsync() ?? throw new InvalidDataException(L.T("The file is empty."));
        var delimiter = preset.Delimiter ?? DetectDelimiter(first);
        var header = ParseCsvLine(first, delimiter);
        var map = ColumnMap.FromHeader(header, preset);
        var currencyColumn = Array.FindIndex(header.ToArray(), c =>
            new[] { "currency", "währung", "waehrung", "valuta", "devise" }.Contains(c.Trim(), StringComparer.OrdinalIgnoreCase));
        if (!map.HasRequiredColumns) throw new InvalidDataException(L.T("Choose a statement with date, description and amount columns."));
        var entries = new List<BankEntry>();
        var skipped = 0;
        while (await reader.ReadLineAsync() is string line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = ParseCsvLine(line, delimiter);
            var debit = Get(row, map.DebitIndex);
            var credit = Get(row, map.CreditIndex);
            var amount = Get(row, map.AmountIndex);
            var currency = Get(row, currencyColumn);
            if (!string.IsNullOrWhiteSpace(currency) && !currency.Equals(L.Currency, StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                continue;
            }
            if (!TryParseDate(Get(row, map.DateIndex), out var day)) { skipped++; continue; }
            decimal signed;
            if (!string.IsNullOrWhiteSpace(amount))
            {
                if (!TryParseAmount(amount, out signed, preserveSign: true)) { skipped++; continue; }
            }
            else
            {
                decimal outgoing = 0, incoming = 0;
                if (string.IsNullOrWhiteSpace(debit) && string.IsNullOrWhiteSpace(credit) ||
                    !string.IsNullOrWhiteSpace(debit) && !TryParseAmount(debit, out outgoing) ||
                    !string.IsNullOrWhiteSpace(credit) && !TryParseAmount(credit, out incoming) ||
                    outgoing != 0 && incoming != 0) { skipped++; continue; }
                signed = incoming - outgoing;
            }
            var description = Get(row, map.DescriptionIndex);
            entries.Add(new(day, string.IsNullOrWhiteSpace(description) ? Get(row, map.MerchantIndex) : description, signed));
        }
        return (entries, skipped);
    }

    private static bool TryParseAmount(
        IReadOnlyList<string> row,
        ColumnMap map,
        out decimal amount)
    {
        var amountText = Get(row, map.AmountIndex);

        if (string.IsNullOrWhiteSpace(amountText) &&
            !string.IsNullOrWhiteSpace(Get(row, map.DebitIndex)))
        {
            amountText = Get(row, map.DebitIndex);
        }

        if (string.IsNullOrWhiteSpace(amountText) &&
            !string.IsNullOrWhiteSpace(Get(row, map.CreditIndex)))
        {
            amountText = Get(row, map.CreditIndex);
        }

        return TryParseAmount(amountText, out amount);
    }

    private static bool TryParseAmount(string value, out decimal amount, bool preserveSign = false)
    {
        var normalized = CleanText(value)
            .Replace(preserveSign ? L.Currency : "CHF", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("’", string.Empty)
            .Replace("'", string.Empty)
            .Replace(" ", string.Empty);

        var isNegative = normalized.StartsWith('-') ||
            normalized.StartsWith('(') && normalized.EndsWith(')');
        normalized = normalized.Trim('-', '(', ')');

        if (normalized.Contains(',') && normalized.Contains('.'))
        {
            var lastComma = normalized.LastIndexOf(',');
            var lastDot = normalized.LastIndexOf('.');
            normalized = lastComma > lastDot
                ? normalized.Replace(".", string.Empty).Replace(',', '.')
                : normalized.Replace(",", string.Empty);
        }
        else if (normalized.Contains(','))
        {
            normalized = normalized.Replace(',', '.');
        }

        if (decimal.TryParse(
                normalized,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out amount))
        {
            amount = preserveSign && isNegative ? -Math.Abs(amount) : Math.Abs(amount);
            return true;
        }

        amount = default;
        return false;
    }

    private static CategorySuggestion SuggestCategory(
        string rowCategory,
        string description,
        string merchant,
        IReadOnlyList<Category> categories)
    {
        if (!string.IsNullOrWhiteSpace(rowCategory))
        {
            var exactCategory = StarterExpenseCategories.ByName(categories.Where(c => c.IsActive), rowCategory);

            if (exactCategory is not null)
            {
                return new CategorySuggestion(exactCategory, 1m);
            }
        }

        var text = NormalizeSearchText($"{merchant} {description} {rowCategory}");
        var rules = new (string CategoryToken, decimal Confidence, string[] Keywords)[]
        {
            ("Lebensmittel", 0.90m, new[] { "migros", "coop", "aldi", "lidl", "denner", "spar", "avec", "volg" }),
            ("Essen", 0.86m, new[] { "restaurant", "cafe", "pizza", "burger", "kebab", "mcdonald", "subway", "takeaway" }),
            ("Alkohol", 0.90m, new[] { "snus", "snushus", "tabak", "cigarette" }),
            ("Auto", 0.86m, new[] { "parking", "parkhaus", "garage", "tank", "shell", "bp", "avia", "migrol", "bussen" }),
            ("Transportmittel", 0.86m, new[] { "sbb", "zvv", "ticket", "bahn", "bus", "tram" }),
            ("Taxi", 0.92m, new[] { "uber", "bolt", "taxi" }),
            ("Gesundheit", 0.86m, new[] { "apotheke", "pharmacy", "arzt", "doctor", "zahnarzt", "clinic" }),
            ("Hygiene", 0.80m, new[] { "dm", "coiffeur", "barber", "hair", "rasur" }),
            ("Spiele", 0.92m, new[] { "steam", "playstation", "xbox", "nintendo", "game" }),
            ("Kleider", 0.86m, new[] { "zalando", "h&m", "uniqlo", "clothes", "fashion" }),
            ("Elektr", 0.84m, new[] { "digitec", "apple", "mediamarkt", "interdiscount", "electronics" }),
            ("Haushalt", 0.80m, new[] { "ikea", "jumbo", "obi", "hornbach", "haushalt" }),
            ("Sport", 0.86m, new[] { "fitness", "gym", "sport" }),
            ("Bucher", 0.82m, new[] { "book", "buch", "orell", "thalia" }),
            ("Geschenke", 0.80m, new[] { "gift", "geschenk" })
        };

        foreach (var rule in rules)
        {
            if (!rule.Keywords.Any(text.Contains))
            {
                continue;
            }

            var category = StarterExpenseCategories.ForKeyword(categories, rule.CategoryToken, NormalizeSearchText);

            if (category is not null)
            {
                return new CategorySuggestion(category, rule.Confidence);
            }
        }

        return new CategorySuggestion(
            StarterExpenseCategories.Other(categories) ?? categories.First(),
            0.35m);
    }

    private static IEnumerable<string> CreateDuplicateKeys(Transaction transaction)
    {
        if (!string.IsNullOrWhiteSpace(transaction.OriginalRowHash))
        {
            yield return transaction.OriginalRowHash;
        }

        yield return CreateDuplicateKey(
            transaction.Date,
            transaction.AmountChf,
            transaction.Description,
            transaction.Merchant);
    }

    private static string CreateDuplicateKey(
        DateOnly date,
        decimal amountChf,
        string description,
        string merchant)
    {
        var raw = $"{date:yyyyMMdd}|{amountChf:0.00}|{NormalizeSearchText(merchant)}|{NormalizeSearchText(description)}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }

    private static string GuessMerchant(string description)
    {
        var separators = new[] { '-', '|', '/', ',' };
        var firstPart = description.Split(separators, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

        if (string.IsNullOrWhiteSpace(firstPart))
        {
            return description.Length > 48
                ? description[..48]
                : description;
        }

        return firstPart.Trim();
    }

    private static string CleanText(string value)
    {
        return value.Trim().Trim('"');
    }

    private static string NormalizeSearchText(string value)
    {
        var builder = new StringBuilder();

        foreach (var current in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(current))
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }

    private static string Get(IReadOnlyList<string> row, int index)
    {
        return index >= 0 && index < row.Count
            ? row[index]
            : string.Empty;
    }

    private sealed record CategorySuggestion(Category Category, decimal Confidence);

    private sealed class ColumnMap
    {
        public int DateIndex { get; private init; } = -1;
        public int DescriptionIndex { get; private init; } = -1;
        public int MerchantIndex { get; private init; } = -1;
        public int AmountIndex { get; private init; } = -1;
        public int DebitIndex { get; private init; } = -1;
        public int CreditIndex { get; private init; } = -1;
        public int CategoryIndex { get; private init; } = -1;

        public bool HasRequiredColumns =>
            DateIndex >= 0 &&
            (DescriptionIndex >= 0 || MerchantIndex >= 0) &&
            (AmountIndex >= 0 || DebitIndex >= 0 || CreditIndex >= 0);

        public static ColumnMap FromHeader(IReadOnlyList<string> header, ImportSourcePreset preset)
        {
            var normalized = header.Select(NormalizeSearchText).ToArray();

            return new ColumnMap
            {
                DateIndex = Find(normalized, preset.DateAliases, "date", "datum", "bookingdate", "buchungstag", "transactiondate"),
                DescriptionIndex = Find(normalized, preset.DescriptionAliases, "description", "beschreibung", "text", "details", "verwendungszweck", "purpose", "title"),
                MerchantIndex = Find(normalized, preset.MerchantAliases, "merchant", "handler", "haendler", "händler", "payee", "empfanger", "empfaenger", "gegenpartei", "partner", "name"),
                AmountIndex = Find(normalized, preset.AmountAliases, "amount", "betrag", "amountchf", "value", "umsatz"),
                DebitIndex = Find(normalized, preset.DebitAliases, "debit", "belastung", "expense", "ausgabe", "soll"),
                CreditIndex = Find(normalized, preset.CreditAliases, "credit", "gutschrift", "income", "haben"),
                CategoryIndex = Find(normalized, preset.CategoryAliases, "category", "kategorie")
            };
        }

        public static ColumnMap FromPreset(ImportSourcePreset preset)
        {
            return new ColumnMap
            {
                DateIndex = preset.DateIndex ?? -1,
                DescriptionIndex = preset.DescriptionIndex ?? -1,
                MerchantIndex = preset.MerchantIndex ?? -1,
                AmountIndex = preset.AmountIndex ?? -1,
                DebitIndex = preset.DebitIndex ?? -1,
                CreditIndex = preset.CreditIndex ?? -1,
                CategoryIndex = preset.CategoryIndex ?? -1
            };
        }

        public static ColumnMap Positional()
        {
            return new ColumnMap
            {
                DateIndex = 0,
                DescriptionIndex = 1,
                MerchantIndex = 2,
                AmountIndex = 3,
                CategoryIndex = 4
            };
        }

        private static int Find(
            IReadOnlyList<string> headers,
            IReadOnlyList<string> presetCandidates,
            params string[] defaultCandidates)
        {
            var candidates = presetCandidates
                .Concat(defaultCandidates)
                .Select(NormalizeSearchText)
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            for (var i = 0; i < headers.Count; i++)
            {
                if (candidates.Any(candidate => headers[i].Contains(candidate)))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
