using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal sealed record ReceiptLines(decimal? Total, decimal Rounding, bool HasRounding, IReadOnlyList<ReceiptProductSuggestion> Items, IReadOnlyList<string> Warnings)
{
    internal ReceiptProductSuggestion? SummaryCandidate { get; init; }
    public OrderFees Fees { get; init; }
    public bool HasFeeLines { get; init; }
}

internal static class ReceiptLineParser
{
    internal static Func<bool>? SharedTotal { get; set; }
    internal static ReceiptModelUpdates? Models { get; set; }
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Currency = @"(?:CHF|SFr\.?|Fr\.?|EUR|USD|ARS|GBP|€|\$|£)";
    private const string Number = @"(?:\d{1,3}(?:[ '’.,]\d{3})+|\d+)[.,](?:\d{2}|-)";
    private static readonly Regex Price = new(@"(?<![\d.,])(?:" + Currency + @"\s*)?(?<negative>-|\()?\s*(?<amount>" + Number + @")(?<trailing>-|\))?(?:\s*" + Currency + @")?(?:\s*(?:[ABCD]\d?|[*#])|\s+[0-9])?\s*$", Options);
    // Use a compact key only for summary labels. Ordinary product names retain
    // their original spelling, even when a brand name starts with "Total".
    private static readonly Regex TotalLabel = new(@"^(?:grandtotal|total(?:e|betrag|amount|due|topay|dapagare|complessivo|ttc|apayer|àpayer|àpayeren|inkl(?:usiv[em]?)?(?:mwst|ust)|einkauf|achats)?|totaledapagare|amount(?:due|topay|payable)|balancedue|summe|endsumme|bonsumme|gesamt(?:summe|betrag)?|(?:zu)?bezahlen|zuzahlen|zahlbetrag|endbetrag|betrag(?:zuzahlen)?|importo(?:totale|dapagare)?|montant(?:total|àpayer|apayer))$", Options);
    private static readonly Regex SummaryCurrency = new(@"^(?:" + Currency + @")|(?:" + Currency + @")$", Options);
    private static readonly Regex AmountBeforeLabel = new(@"^(?<price>(?:" + Currency + @"\s*)?" + Number + @"(?:\s*" + Currency + @")?)\s+(?<label>.+)$", Options);
    private static readonly Regex FooterTotal = new(@"^(?:total(?:e)?[\s-]*(?:mwst|vat|tva|iva|tax|rabatt|savings|remise|eft)|(?:mwst|vat|tax|tva|iva)[\s-]*total)\b", Options);
    private static readonly Regex TaxPrefix = new(@"^[A-D]\s+", RegexOptions.CultureInvariant);
    private static readonly Regex RoundingLine = new(@"^(?:rundung|rundungsdifferenz|rounding|arrondi|arrotondamento)\b", Options);
    private static readonly Regex PaymentFooter = new(@"^(?:cardholder\s+receipt|kundenbeleg|total[\s-]*eft|anzahl gekaufter artikel)\b", Options);
    private static readonly Regex TaxSummary = new(@"^(?:nettobetrag|[A-D][\s-]+mwst)\b", Options);
    private static readonly Regex TenderLabel = new(@"^(?:visa(?:\s+(?:debit|credit))?|mastercard|maestro|twint|kreditkarte[n]?|debitkarte|kartenzahlung|card(?:\s+payment)?|cash|bar(?:zahlung)?|contanti)(?:\s+contactless)?$", Options);
    private static readonly Regex ItemCount = new(@"\s*(?:\[\s*\d{1,4}\s*\]|\(\s*\d{1,4}\s*\))\s*", Options);
    private static readonly Regex StandaloneUnitPrice = new(@"^" + Number + @"\s+" + Currency + "$", Options);
    private static readonly Regex QuantityDetail = new(@"^\d+(?:[.,]\d+)?\s*(?:kg|g|l)?\s*[x×*]\s*" + Number + @"(?:\s*" + Currency + @")?(?:\s*/\s*(?:kg|g|l))?$", Options);
    private static readonly Regex Discount = new(@"\b(?:rabatt|discount|sconto|remise|rabais|coupon|gutschein|buono|ersparnis|savings|retour|refund|reso)\b", Options);
    private static readonly Regex Noise = new(@"^(?:sub[ -]?total|subtotale|zwischensumme|sous.total|mwst|mehrwertsteuer|vat|tax|tva|iva|cash|bar|barzahlung|change|rückgeld|rueckgeld|wechselgeld|resto|rendu|visa|mastercard|maestro|twint|karte|kartenzahlung|card|carte|pagamento|pagato|contanti|bezahlt|paid|payment|betrag|tel|telefon|phone|www|https?|email|datum|date|data|zeit|time|ora|kasse|cassa|caisse|cashier|terminal|transaktion|transaction|beleg|bon|receipt|quittung|rechnung|adresse|address|filiale|store|uid|ust|n[°º]|danke|merci|grazie|thank)\b", Options);
    private static readonly Regex Header = new(@"^['|\s]*(?:[Mm]\s+)?(?:artikel|article|produkt|product|description|beschreibung|bezeichnung|descrizione|menge|quantity|qty|quantità|anzahl|preis|price|prezzo)\b", Options);
    private static readonly Regex Multiplier = new(@"(?:(?<quantity>\d+(?:[.,]\d+)?)\s*(?:kg|g|l)?\s*[x×*]\s*)$", Options);
    private static readonly Regex FeeLine = new(
        @"^(?:(?<service>service\s*(?:fees?|gebühr(?:en)?|kosten|charge)|frais de service|(?:costi|spese) di servizio)|delivery\s*(?:fees?|charge|costs?)|liefer(?:gebühr(?:en)?|kosten)|frais de livraison|(?:costi|spese) di consegna)\b\s*:?\s*(?<value>.*)$", Options);
    internal static readonly Regex OrderNumber = new(@"^(?:order\s*(?:no\b\.?|number\b|#)|bestellnummer\b|numero ordine\b)", Options);
    private static readonly Regex Free = new(@"^(?:free|gratis|kostenlos|gratuit[e]?|gratuit[ao])$", Options);
    private static readonly Regex OrderSubtotal = new(@"^(?:sub[\s-]?total[e]?|zwischensumme|sous.total)\b", Options);

    // Keep the original row numbers for scanner feedback. Blank the consumed
    // lines so a detached fee price cannot be assigned to a menu item.
    private static (OrderFees Fees, bool Found) ReadFees(string[] lines, int end, List<string> warnings)
    {
        decimal service = 0, delivery = 0;
        bool found = false;
        for (int i = 0; i < end; i++)
        {
            var fee = FeeLine.Match(Regex.Replace(lines[i], @"\s+", " "));
            if (!fee.Success) continue;
            var value = fee.Groups["value"].Value.TrimStart('+', ' ');
            bool TryAmount(string text, out decimal amount)
            {
                amount = 0;
                return Free.IsMatch(text) || TryPrice(text, out var label, out amount) && label.Length == 0 && amount >= 0;
            }
            if ((value.Length == 0 || Regex.IsMatch(value, "^" + Currency + "$", Options)) && i + 1 < end &&
                TryAmount(lines[i + 1], out _))
            {
                value = lines[i + 1];
                lines[i + 1] = "";
            }
            found = true;
            lines[i] = "";
            if (!TryAmount(value, out var cost)) { warnings.Add("Check the service and delivery fees against the receipt."); continue; }
            if (fee.Groups["service"].Success) service += cost;
            else delivery += cost;
        }
        return (new(service, delivery), found);
    }
    private static readonly Regex UnitPrice = new(@"\s+(?:\d+(?:[.,]\d+)?\s*(?:kg|g|l)?\s*[x×*]\s*" + Number + @"|\d+\s+" + Number + @"|" + Number + @"\s+\d+|" + Number + @")\s*$", Options);

    public static ReceiptLines Parse(IReadOnlyList<string> rawLines, string merchant)
    {
        var lines = rawLines.Select(l => Regex.Replace(l.Normalize(NormalizationForm.FormKC)
            .Replace('−', '-').Replace('–', '-').Replace('—', '-').Trim(), @"(?<=\d)([.,])\s+(?=\d{2}(?!\d))", "$1")).ToArray();
        var items = new List<ReceiptProductSuggestion>();
        var warnings = new List<string>();
        decimal? total = null;
        decimal rounding = 0;
        var hasRounding = false;
        var end = lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim(' ', '*', '#', '=', '|', ':');
            var hasPrice = TryPrice(line, out var prefix, out var price);
            if (StartsPaymentSection(line, hasPrice ? prefix : line))
            {
                end = Math.Min(end, i);
                break;
            }
            if (TaxSummary.IsMatch(line)) { end = Math.Min(end, i); continue; }
            if (Header.IsMatch(line) || FooterTotal.IsMatch(line)) continue;
            var currencyTotal = hasPrice && prefix.Length == 0 && Regex.IsMatch(line, "^" + Currency + @"\s+", Options)
                && i > 0 && i + 1 < lines.Length && IsFollowingTender(lines[i + 1], price)
                && TryPrice(lines[i - 1], out _, out _);
            var label = hasPrice ? prefix : line;
            if (!hasPrice && AmountBeforeLabel.Match(line) is { Success: true } reversed && IsTotalLabel(reversed.Groups["label"].Value))
            {
                label = reversed.Groups["label"].Value;
                hasPrice = TryPrice(reversed.Groups["price"].Value, out _, out price);
            }
            if (!currencyTotal && !IsTotalLabel(label))
            {
                // Keep a printed total with an unreadable price out of products.
                var unclear = Regex.Match(line, @"^(?<label>.+?)\s+[\dOIlSB][\dOIlSB.,\s]{0,12}$", Options);
                if (!unclear.Success || !IsTotalLabel(unclear.Groups["label"].Value)) continue;
                hasPrice = false;
            }
            // "Betrag" on its own also occurs above a column of item prices.
            if (!hasPrice && label.Equals("Betrag", StringComparison.OrdinalIgnoreCase)) continue;
            end = Math.Min(end, i);
            if (!hasPrice)
            {
                for (var next = i + 1; next < Math.Min(i + 4, lines.Length); next++)
                {
                    var continuation = ItemCount.Replace(lines[next], "").Trim();
                    if (continuation.Length == 0 || Regex.IsMatch(continuation, "^" + Currency + "$", Options)) continue;
                    hasPrice = TryPrice(continuation, out prefix, out price) && prefix.Length == 0;
                    break;
                }
            }
            if (!hasPrice || price <= 0) continue;
            if (total.HasValue && total != price) warnings.Add("More than one receipt total was found. Check the total.");
            total ??= price;
        }
        var (fees, hasFeeLines) = ReadFees(lines, end, warnings);
        var orderHeader = Array.FindIndex(lines, 0, Math.Min(end, 10), line => OrderNumber.IsMatch(line));
        var order = hasFeeLines || orderHeader >= 0 || lines.Any(line => Regex.IsMatch(line, @"^(?:ordered on|total paid)\b", Options));
        string? pending = null;
        var pendingIndex = -1;
        var header = Array.FindIndex(lines, 0, end, line => Header.IsMatch(line) && !TryPrice(line, out _, out _));
        var wideTable = header >= 0 && Regex.IsMatch(lines[header], @"\b(?:menge|quantity|preis|price)\b", Options);
        var hasTaxColumn = lines.Take(end).Any(line => Regex.IsMatch(line, @"^M\s+(?:Bezeichnung|Description|Descrizione)\b", Options));
        var started = header >= 0;
        void Unpriced()
        {
            if (pending is not null && started && !order)
            {
                var name = Regex.Replace(pending, @"\s+[\dOIl]+[.,][\dOIlSB]{2}\s*$", "");
                items.Add(new() { ProductName = CleanName(name), SourceText = pending, SourceRows = [pendingIndex] });
                warnings.Add("Some product prices could not be read. Check the highlighted lines.");
            }
            pending = null;
        }
        for (var i = Math.Max(orderHeader, header) + 1; i < end; i++)
        {
            var line = hasTaxColumn ? TaxPrefix.Replace(lines[i], "") : lines[i];
            if (order && OrderSubtotal.IsMatch(line))
            {
                pending = null;
                if (!TryPrice(line, out _, out _) && i + 1 < end && TryPrice(lines[i + 1], out var caption, out _) && caption.Length == 0) i++;
                continue;
            }
            // The register can print quantity × unit price above a fully priced product.
            if (pending is null && QuantityDetail.IsMatch(line)) continue;
            if (line.Length == 0 || line == merchant || !line.Any(char.IsLetter) && !line.Any(char.IsDigit)) continue;
            if (Header.IsMatch(line) && !TryPrice(line, out _, out _)) { pending = null; started = true; continue; }
            if (!started && Regex.IsMatch(line, "^" + Currency + "$", Options) && i + 1 < end
                && lines[i + 1].Any(char.IsLetter))
            { pending = null; started = true; continue; }
            if (IsNoise(line)) { Unpriced(); continue; }
            if (RoundingLine.IsMatch(line))
            {
                hasRounding = true;
                if (!TryPrice(line, out _, out _)) { Unpriced(); warnings.Add("Check the printed rounding amount."); continue; }
            }
            if (TryPrice(line, out var name, out var price))
            {
                if (RoundingLine.IsMatch(name))
                {
                    Unpriced();
                    // When only the pre-rounding subtotal was read (e.g. "Rundung CHF 14.12"),
                    // leave the adjustment for review instead of recording the subtotal as rounding.
                    if (Math.Abs(price) < 1 || Regex.IsMatch(name, Number)) rounding += price;
                    else warnings.Add("Check the printed rounding amount.");
                    continue;
                }
                // A discount with an explicit reference price belongs to the preceding item.
                if (price < 0 && Discount.IsMatch(name) && Regex.IsMatch(name, @"\b(?:von|of|sur|su)\s+", Options)
                    && TryPrice(name, out _, out var basis) && basis + price >= 0)
                {
                    if (pending is not null && started)
                    {
                        // The discount repeats its reference price even if the item price was illegible.
                        items.Add(new() { ProductName = CleanName(pending), AmountChf = basis + price,
                            SourceText = pending + "\n" + line, SourceRows = [pendingIndex, i] });
                        pending = null; continue;
                    }
                    if (items.LastOrDefault() is { AmountChf: decimal previous } last && previous == basis)
                    {
                        items[^1] = last with { AmountChf = previous + price, SourceText = last.SourceText + "\n" + line, SourceRows = [.. last.SourceRows, i] };
                        continue;
                    }
                }
                if (price < 0 || Discount.IsMatch(name))
                {
                    Unpriced();
                    warnings.Add("A discount or refund was found. Check the product amounts against the receipt total.");
                    continue;
                }
                if (pending is not null && (QuantityDetail.IsMatch(name) || Regex.IsMatch(name, @"^[\dOo][\dOo., ]*\s*(?:kg|g|l)\b.*?/\s*(?:kg|g|l)$", Options))) name = "";
                var multiplier = Multiplier.Match(name);
                if (multiplier.Success)
                {
                    var quantity = decimal.Parse(multiplier.Groups["quantity"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                    price = decimal.Round(price * quantity, 2, MidpointRounding.AwayFromZero);
                    name = name[..multiplier.Index].Trim();
                }
                else name = UnitPrice.Replace(" " + name, "").Trim();
                name = CleanName(order ? name.TrimEnd('+', ' ') : name);
                var source = line;
                int[] positions = [i];
                if (pending is not null && (name.Length == 0 || Regex.IsMatch(name, @"^\d+(?:[.,]\d+)?\s*(?:ml|cl|dl|l|g|kg)\b", Options)))
                {
                    source = pending + "\n" + line;
                    positions = [pendingIndex, i];
                    name = CleanName(pending + " " + name); pending = null;
                }
                else Unpriced();
                if (order)
                {
                    // App receipts print the extended price, then repeat the dish
                    // name below it. Keep paid extras and repeated dishes distinct.
                    name = Regex.Replace(name, @"^1\s+(?=\p{L})", "");
                    var comma = name.IndexOf(',');
                    if (comma > 0 && comma + 1 < name.Length && name[..comma].StartsWith(name[(comma + 1)..].Trim(), StringComparison.OrdinalIgnoreCase))
                        name = name[..comma];
                }
                if (name.Length == 0 || !name.Any(char.IsLetter))
                {
                    warnings.Add("Some prices could not be matched to a product. Check the receipt photo.");
                    continue;
                }
                items.Add(new() { ProductName = name, AmountChf = price, SourceText = source, SourceRows = positions });
                started = true;
            }
            else if (line.Any(char.IsLetter))
            {
                Unpriced();
                // A double gap is a spatial column break inserted by ReceiptTextLayout.
                var columns = Regex.Split(line, @"\s{2,}");
                pending = wideTable && columns.Length > 1 && columns.Skip(1).Any(c => c.Any(char.IsDigit)) ? columns[0] : line;
                pendingIndex = i;
            }
        }
        Unpriced();
        // A shop-specific summary can look like another priced product. Only
        // promote it when the classifier, the tender and the basket all agree.
        ReceiptProductSuggestion? summaryCandidate = null;
        if (total is null && end < lines.Length && items.Count >= 2
            && items[^1] is { AmountChf: decimal candidate, SourceRows: [var row] }
            && candidate > 0 && row == end - 1 && IsFollowingTender(lines[end], candidate)
            && items.Take(items.Count - 1).All(item => item.AmountChf.HasValue)
            && items.Take(items.Count - 1).Sum(item => item.AmountChf!.Value) + rounding + fees.Total == candidate)
        {
            if (SharedScannerModel.SummaryShape(lines[row])) summaryCandidate = items[^1];
            if ((Models?.Current ?? ReceiptLineModel.Bundled).Predict(ReceiptLineModel.Encode(lines[row], row, lines.Length)) == ReceiptLineRole.Total || summaryCandidate != null && SharedTotal?.Invoke() == true)
            {
                total = candidate;
                items.RemoveAt(items.Count - 1);
            }
        }
        if (!total.HasValue) warnings.Add("The receipt total could not be read. Enter the printed total before saving.");
        if (items.Count == 0) warnings.Add("No products could be read. Try a clearer photo or add the products manually.");
        else if (total.HasValue && items.All(p => p.AmountChf.HasValue) && items.Sum(p => p.AmountChf!.Value) + rounding + fees.Total != total.Value)
            warnings.Add("The detected products do not match the receipt total. Check missing items, prices and discounts.");
        return new(total, rounding, hasRounding, items, warnings.Distinct().ToArray()) {
            SummaryCandidate = summaryCandidate, Fees = fees, HasFeeLines = hasFeeLines };
    }

    // A second OCR pass may resolve a digit in a printed discount reference.
    // Reuse it only for a unique matching discount and a fully reconciled basket.
    internal static string? WithDiscountEvidence(string original, string alternate)
    {
        var rows = original.Split('\n');
        bool DiscountAmount(string line, out decimal value)
        {
            value = 0;
            return Discount.IsMatch(line) && Regex.IsMatch(line, @"\b(?:von|of|sur|su)\s+", Options)
                && TryPrice(line.Replace('—', '-').Replace('−', '-'), out _, out value) && value < 0;
        }
        foreach (var row in alternate.Split('\n'))
        {
            if (!DiscountAmount(row, out var value)) continue;
            var matches = Enumerable.Range(0, rows.Length).Where(i => DiscountAmount(rows[i], out var v) && v == value).ToArray();
            if (matches.Length != 1 || rows[matches[0]] == row) continue;
            var copy = (string[])rows.Clone();
            copy[matches[0]] = Regex.Replace(row, @"(?<=\d)\s+(?=[.,]\d{2}\b)", "");
            var text = string.Join("\n", copy);
            var suggestion = ReceiptOcrParserService.Instance.BuildSuggestion(text, "");
            if (suggestion.ItemsMatchTotal && suggestion.Warnings.Count == 0) return text;
        }
        return null;
    }

    internal static bool IsUnitPriceBeforeItem(ReceiptTextBox row, ReceiptTextBox next)
    {
        // A faint multiplier can leave just "3.35 CHF" in the unit-price column.
        // A wrapped line price would align with the other amounts on the right.
        return next.Left + next.Width - row.Left - row.Width > 3 * row.Height
            && next.Left < row.Left && next.Top - row.Top < 3 * Math.Max(next.Height, row.Height)
            && StandaloneUnitPrice.IsMatch(row.Text)
            && TryPrice(next.Text, out var product, out _) && product.Any(char.IsLetter)
            && !IsTotalLabel(product) && !StartsPaymentSection(next.Text, product);
    }

    private static bool StartsPaymentSection(string line, string prefix)
    {
        var clean = line.Trim(' ', '*', '#', '=', '|', ':');
        if (PaymentFooter.IsMatch(clean) || TenderLabel.IsMatch(prefix.Trim(' ', '*', '#', '=', '|', ':'))) return true;
        var currency = Regex.Match(clean, @"\s+" + Currency + @"(?:\s|$)", Options);
        return currency.Success && TenderLabel.IsMatch(clean[..currency.Index]);
    }

    private static bool IsFollowingTender(string line, decimal amount) =>
        TryPrice(line, out var prefix, out var tendered) && tendered == amount && TenderLabel.IsMatch(prefix);

    private static bool IsTotalLabel(string label)
    {
        var compact = Regex.Replace(ItemCount.Replace(label, ""), @"[\s:*#=|._()/\-]", "").Replace('0', 'O');
        compact = SummaryCurrency.Replace(compact, "");
        compact = Regex.Replace(compact, @"(?:incl|inkl)(?:usive?)?(?:mwst|vat|tva|iva)$", "", Options);
        compact = SummaryCurrency.Replace(compact, "");
        compact = Regex.Replace(compact, @"^to[ti7][aä][l1i]", "total", Options);
        compact = Regex.Replace(compact, @"^(total)\[\d{1,4}[il]?$", "$1", Options);
        return TotalLabel.IsMatch(compact) || Regex.IsMatch(compact, @"^(?:totalpaid|amountpaid|gesamtbezahlt|bezahlterbetrag|totalepagato|totalpayé)$", Options);
    }

    private static bool IsNoise(string line) => Noise.IsMatch(line) || FooterTotal.IsMatch(line)
        || Regex.IsMatch(line, @"^\d{1,4}[./-]\d{1,2}[./-]\d{2,4}(?:\s|$)")
        || Regex.IsMatch(line, @"^\d{1,2}:\d{2}")
        || Regex.IsMatch(line, @"^\d{4,5}\s+\p{L}")
        || Regex.IsMatch(line, @"\b(?:strasse|straße|str\.|street|road|rue|via)\s+\d", Options)
        || Regex.IsMatch(line, @"^[A-D]?\s*\d+[.,]\d+\s*%", Options);

    private static string CleanName(string name)
    {
        name = Regex.Replace(name, @"^\s*\d{6,}\s+", ""); // Product codes, not package sizes.
        name = Regex.Replace(name, @"^\s*\d+\s*[x×*]\s*", "", Options);
        return ProductSpending.CleanName(name.Trim(' ', ':', '|', '*'));
    }

    private static bool TryPrice(string line, out string name, out decimal amount)
    {
        name = ""; amount = 0;
        var match = Price.Match(line);
        if (!match.Success) return false;
        var number = match.Groups["amount"].Value.Replace("'", "").Replace("’", "").Replace(" ", "");
        if (number.EndsWith('-')) number = number[..^1] + "00";
        var decimalAt = Math.Max(number.LastIndexOf('.'), number.LastIndexOf(','));
        number = number[..decimalAt].Replace(".", "").Replace(",", "") + "." + number[(decimalAt + 1)..];
        if (!decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)) return false;
        if (match.Groups["negative"].Success || match.Groups["trailing"].Success) amount = -amount;
        name = line[..match.Index].Trim().TrimEnd(':').Trim();
        return true;
    }
}
