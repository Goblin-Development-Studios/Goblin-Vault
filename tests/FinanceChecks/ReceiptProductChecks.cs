using Goblin_Vault.Services;
using Goblin_Vault.Models;

internal static class ReceiptProductChecks
{
    public static void Run(Action<bool, string> check)
    {
        ReceiptOcrSuggestion Read(string body) => ReceiptOcrParserService.Instance.BuildSuggestion(body, "");
        const string order = """
            19:48
            Your receipt
            Sample Kitchen
            Order no. ABC
            1 Crispy Duck – Fried Duck, Crispy  CHF 28.50
            Duck – Fried Duck
            Disposable Chopsticks  + CHF 0.50
            Sweet and Sour – Crispy Duck
            Brown Rice White Rice
            1 Mini Cheesecake Yuzu, Mini  CHF 6.50
            Cheesecake Yuzu
            1 Crispy Duck – Fried Duck, Crispy  CHF 28.50
            Duck – Fried Duck
            Szechuan – Sichuan Fried Duck
            Brown Rice White Rice
            Subtotal  CHF 64.00
            Service fee  CHF 3.84
            Delivery Fee  Free
            Total paid  CHF 67.84
            To be paid by  Twint
            Ordered on 10 December 2026
            """;
        var delivered = Read(order);
        check(delivered.Merchant == "Sample Kitchen" && delivered.Date == new DateOnly(2026, 12, 10)
            && delivered.AmountChf == 67.84m && delivered.Fees == new OrderFees(3.84m, 0) && delivered.RoundingChf == 0
            && delivered.ItemsMatchTotal && delivered.Warnings.Count == 0 &&
            delivered.Items.Select(i => (i.ProductName, i.AmountChf)).SequenceEqual(new (string, decimal?)[] {
                ("Crispy Duck - Fried Duck",28.50m), ("Disposable Chopsticks",.50m),
                ("Mini Cheesecake Yuzu",6.50m), ("Crispy Duck - Fried Duck",28.50m) }),
            "delivery receipt keeps paid extras and repeated dishes without billing menu options, subtotal or fees as products");
        var withDelivery = Read(order.Replace("Free", "CHF 2.50").Replace("67.84", "70.34"));
        var splitExtra = Read(order.Replace("  + CHF", "\n+ CHF"));
        check(splitExtra.ItemsMatchTotal && splitExtra.Items[1].ProductName == "Disposable Chopsticks",
            "a detached positive add-on price still matches the preceding item");
        check(withDelivery.ItemsMatchTotal && withDelivery.Fees == new OrderFees(3.84m, 2.5m) && withDelivery.Items.Count == 4,
            "delivery plus service fee reconcile to total paid");
        var splitFee = Read("Shop\nPizza 12.00\nZwischensumme 12.00\nServicegebühr\nCHF 1.00\nLieferkosten 2,50\nGesamt bezahlt CHF 15.50");
        check(splitFee.ItemsMatchTotal && splitFee.Items.Count == 1 && splitFee.Fees == new OrderFees(1,2.5m),
            "German delivery charges can have a detached service fee price");
        var unclearFee = Read(order.Replace("3.84", "?.84"));
        check(unclearFee.Warnings.Count > 0 && !unclearFee.ItemsMatchTotal && unclearFee.Items.Count == 4,
            "an unreadable fee needs review and is never inferred from the remaining balance");
        foreach (var label in new[] { "T O T A L   C H F", "Total amount", "GESAMT", "T0TA1 CHF", "Total inkl. MWST", "Betrag zu zahlen", "Totale da pagare" })
        {
            var receipt = Read($"Shop\nTotal Care shampoo 2.50\nBread 1.25\n{label} 3.75\nCard 3.75");
            check(receipt.AmountChf == 3.75m && receipt.Items.Count == 2 && receipt.ItemsMatchTotal, $"summary label {label} never becomes a product");
        }
        const string kioskItems = "k kiosk\nK KIOSK BUSBAHNHOF-00042\nValora Schweiz AG\nCHF\nLEMON SODA 25CL DOSE 3.35 B\n2 x 3.35 CHF\nKALTTEE PFIRSICH 33CL 6.70 B";
        const string kioskFooter = "\nVISA CHF 10.05\nkkiosk 00042\nNeues Shop.-Center\n*** Kundenbeleg ***\nBuchung\nVisa Debit contactless\n15.03.2025\nTotal-EFT CHF: 10.05\nNettobetrag CHF 9.80\nB-MwSt 2.6% 0.25";
        foreach (var label in new[] { "TOTAL [3] CHF 10.05", "TOTAL ( 3 ) CHF 10,05", "T0TA1 [31 CHF 10.05", "TOTAL\n[3] CHF\n10.05" })
        {
            var k = Read(kioskItems + "\n" + label + kioskFooter);
            check(k.Merchant == "kkiosk" && k.AmountChf == 10.05m && k.Date == new DateOnly(2025,3,15)
                && k.ItemsMatchTotal && k.Warnings.Count == 0
                && k.Items.Select(p => (p.ProductName,p.AmountChf)).SequenceEqual(new (string,decimal?)[] {
                    ("LEMON SODA 25CL DOSE",3.35m), ("KALTTEE PFIRSICH 33CL",6.70m) }),
                $"full kkiosk receipt with counted total {label} yields only its two priced products");
        }
        foreach (var boundary in new[] { "VISA CHF 10.O5", "*** Kundenbeleg ***", "B-MwSt 2.6% 0.25", "Mastercard 10.05", "Total-EFT CHF: 10.05" })
        {
            var damaged = Read(kioskItems + "\n" + boundary + "\nPrinted footer 9.80\nValora 0.25");
            check(damaged.AmountChf is null && damaged.Items.Count == 2, "payment or tax block closes products even without store total: " + boundary);
        }
        var summaryAfterTax = Read("Shop\nTea 2.00\nNettobetrag CHF 1.95\nB-MwSt 0.05\nTOTAL CHF 2.00\nVISA 2.00");
        check(summaryAfterTax.ItemsMatchTotal && summaryAfterTax.Items.Count == 1, "a register total after the VAT breakdown is still recognized");
        var slipOnly = Read("Valora Schweiz AG\nTea 2.00\nTOTAL [1] CHF 2.00\nVISA 2.00\nkkiosk 00042");
        check(slipOnly.Merchant == "kkiosk" && Read("K KIOSK BUSBAHNHOF-00042\nTea 2.00\nTOTAL 2.00").Merchant == "kkiosk"
            && Read("Valora Schweiz AG\nTea 2.00\nTOTAL 2.00").Merchant != "kkiosk", "branch and terminal branding identify kkiosk without treating all Valora stores as kkiosk");
        var tenderOnly = Read("Shop\nMilk\nCHF 2.50\nVISA CHF 2.50\nShop footer 2.50");
        check(tenderOnly.AmountChf is null && tenderOnly.Items.Single().AmountChf == 2.50m, "a detached product price and equal tender are not mistaken for a printed total");
        var unitColumn = ReceiptTextLayout.ReadRows([new("First drink",5,10,60,10),new("3.36 CHF",120,23,50,10),
            new("Second drink",5,36,80,10),new("6.70",240,36,30,10)]);
        check(!unitColumn.Contains("3.36 CHF") && unitColumn.Contains("Second drink"), "an isolated amount in the unit-price column is not assigned to the previous product");
        var reversed = Read("Shop\nMilk 2.50\nCHF 2.50   TOTAL\nVAT 0.08");
        check(reversed.ItemsMatchTotal && reversed.Items.Count == 1, "a total amount preceding its label stays out of the basket");
        var splitTotal = Read("Shop\nMilk 2.50\nGRAND TOTAL\nCHF\n2.50\nVAT 0.08");
        check(splitTotal.ItemsMatchTotal && splitTotal.Items.Single().ProductName == "Milk", "detached total currency and amount");
        var unknown = Read("Shop\nMilk 2.50\nTOTAL CHF 2.S0\nTotal MWST 0.08");
        check(unknown.AmountChf is null && unknown.Items.Count == 1, "illegible total and tax summary stay out of the products");
        var simple = Read("VOLG\nHauptstrasse 4\n8000 Zürich\n15.10.2026 12:30\nCoca-Cola Zero 500 ml 2.85 A\nGipfeli 1.20 A\nTOTAL CHF 4.05\nBAR 10.00\nRückgeld 5.95\nMWST 2.6% 0.10");
        check(simple.AmountChf == 4.05m && simple.Items.Count == 2 && simple.ItemsMatchTotal,
            "receipt products reconcile without including address, payment, change or VAT");
        check(simple.Items[0].ProductName == "Coca-Cola Zero 500 ml" && simple.Items[0].AmountChf == 2.85m,
            "receipt product retains package size and drops tax code");
        var coop = Read("Coop\nFür mich und dich.\nMusterstadt\nArtikel Menge Preis Aktion Total\nBio Apfelsaft 1 1.75 1.75 0\nTOTAL CHF 1.75\nVisa Debit 1.75\nTotal-EFT CHF 1.75\n0 2.60 1.75 0.04");
        check(coop.ItemsMatchTotal && coop.Items.Single().ProductName == "Bio Apfelsaft", "Coop extended price and tax column, excluding EFT and VAT");
        var denner = Read("ZH Musterstadt Marktplatz\nM Bezeichnung Betrag\nB Frisches Sandwich Ei 150g 2.50\nB Frucht Drink Mango 500ml 1.95\nB Bio Birnen offen\n0.116 kg x 2.75 CHF/kg 0.32\nA Rundung CHF 4.77 -0.02 *\nTotal CHF 4.75\nKreditkarten 4.75\nAuf Wiedersehen, Ihr Denner Team.");
        check(denner.ItemsMatchTotal && denner.RoundingChf == -.02m && denner.Merchant == "Denner"
            && denner.Items.Select(i => i.ProductName).SequenceEqual(["Frisches Sandwich Ei 150g","Frucht Drink Mango 500ml","Bio Birnen offen"])
            && denner.Items.Last().AmountChf == .32m, "Denner weighted bananas retain their price and VAT prefixes are excluded");
        var promo = Read("Denner\nM Bezeichnung Betrag\nB Grillgemuese Mix 200g 1.75 #\nRabatt 30% von 1.75 -0.53\nB Erbsen in Salzwasser 6x155g\n2 x 6.45 CHF 12.90\nA Rundung CHF 14.12 -0.02 *\nTotal CHF 14.10");
        check(promo.ItemsMatchTotal && promo.Items.Count == 2 && promo.Items[0].AmountChf == 1.22m && promo.Items[1].AmountChf == 12.90m
            && promo.Items[1].ProductName == "Erbsen in Salzwasser 6x155g", "Denner explicit item discount and quantity extension reconcile with printed rounding");
        var stability = new ReceiptScanStability();
        check(stability.Observe(coop) == 1 && stability.Observe(coop) == 2 && stability.Observe(coop) == 3
            && stability.Observe(denner) == 1 && stability.Observe(Read("SHOP\\nTOTAL 5.00")) == 0
            && stability.Observe(denner) == 1, "automatic capture requires consecutive reconciled frames with unchanged products and signed adjustments");
        var comma = Read("NEGOZIO\nLatte 1,50\nPane 2,00\nTOTALE 3,50\nCONTANTI 10,00\nRESTO 6,50");
        check(comma.Items.Count == 2 && comma.ItemsMatchTotal && comma.AmountChf == 3.50m,
            "Italian receipt uses printed decimal commas independently of app number format");
        var quantities = Read("SHOP\nMilk 2 x 1.50 3.00\nBread 3 x 2.00\nSUMME 9.00");
        check(quantities.ItemsMatchTotal && quantities.Items[0].ProductName == "Milk" && quantities.Items[1].ProductName == "Bread"
            && quantities.Items[0].AmountChf == 3 && quantities.Items[1].AmountChf == 6,
            "quantity rows prefer printed line total and multiply only when no line total is printed");
        var wrapped = Read("COOP\nBeschreibung Menge Preis\nCoca-Cola Zero\n500 ml 2.85\nBananas\n0.345 kg x 4.50 1.55\nTOTAL 4.40");
        check(wrapped.ItemsMatchTotal && wrapped.Items[0].ProductName == "Coca-Cola Zero 500 ml" && wrapped.Items[1].ProductName == "Bananas",
            "wrapped product names and weighed lines are paired with their printed prices");
        var separate = Read("SHOP\nMilk\n2.50\nBread\n3.00\nTOTAL\n5.50");
        check(separate.ItemsMatchTotal && separate.Items.Count == 2, "standalone price rows and a wrapped total are supported");
        var code = Read("SHOP\n1234567890123 Water 1.20\n2 x Cola 2.80\nTOTAL 4.00");
        check(code.ItemsMatchTotal && code.Items[0].ProductName == "Water" && code.Items[1].ProductName == "Cola",
            "product codes and explicit quantity prefixes do not become part of a product name");
        var discount = Read("SHOP\nMilk 5.00\nBread 3.00\nZwischensumme 8.00\nRabatt -1.00\nTOTAL 7.00\nCASH 20.00");
        check(discount.AmountChf == 7 && discount.Items.Count == 2 && !discount.ItemsMatchTotal && discount.Warnings.Any(w => w.Contains("discount or refund")),
            "discount stays flagged for review instead of being assigned to an arbitrary product or choosing the subtotal");
        var refund = Read("SHOP\nMilk 3.00\nRefund 1.00-\nTOTAL 2.00");
        check(refund.Items.Count == 1 && refund.Items[0].AmountChf == 3 && !refund.ItemsMatchTotal,
            "trailing-negative refund does not turn into positive product spending");
        var subtotal = Read("SHOP\nTea 2.50\nSubtotal 2.50\nTOTAL 2.50\nTOTAL SAVINGS 1.00\nVISA 2.50");
        check(subtotal.ItemsMatchTotal && subtotal.AmountChf == 2.50m && subtotal.Items.Count == 1,
            "subtotal, savings and card-payment repetitions do not create duplicate products");
        var priceMissing = Read("SHOP\nProduct Qty Price\nMilk 2.50\nBread\nTOTAL 5.50");
        check(priceMissing.Items.Count == 2 && priceMissing.Items[1].AmountChf is null && !priceMissing.ItemsMatchTotal,
            "a missing product price stays blank for review rather than being fabricated as zero");
        var partial = Read("SHOP\nMilk 2.50\nTOTAL 12.50");
        check(partial.Items.Single().AmountChf == 2.50m && !partial.ItemsMatchTotal,
            "one detected line never absorbs the unmatched part of a larger receipt");
        var noTotal = Read("SHOP\nMilk 2.50\nBread 3.00\nCASH 20.00\nCHANGE 14.50");
        check(noTotal.AmountChf is null && noTotal.Items.Count == 2, "cash tendered is not guessed as a missing receipt total");
        check(Read("SHOP\nTOTAL 10.00\nVAT 0.26").Items.Count == 0 && Read("").AmountChf is null,
            "total-only and empty OCR results do not invent products");
        var big = Read("SHOP\nCamera 1'234.50\nTOTAL CHF 1'234.50");
        check(big.ItemsMatchTotal && big.Items.Single().AmountChf == 1234.50m, "Swiss thousands separator is parsed in product prices");
        var euro = Read("SHOP\nCamera 1.234,50\nTOTALE EUR 1.234,50");
        check(euro.ItemsMatchTotal && euro.AmountChf == 1234.50m, "European grouping and comma decimals are parsed without using the selected currency");
        check(Read("SHOP\nMilk 2.-\nTOTAL 2.-").ItemsMatchTotal, "whole-franc dash notation is supported");
        var zero = Read("SHOP\nSample 0.00\nMilk 2.50\nTOTAL 2.50");
        check(zero.ItemsMatchTotal && zero.Items.Count == 2 && zero.Items[0].AmountChf == 0, "free sample remains a zero-price product");
        var brand = Read("SHOP\nTotal Care shampoo 4.50\n7 Up 2.00\nTOTAL 6.50");
        check(brand.ItemsMatchTotal && brand.Items.Count == 2 && brand.Items[1].ProductName == "7 Up", "product names beginning with Total or a number are retained");
        var layout = ReceiptTextLayout.ReadRows([
            new("SHOP", 0, 0, 80, 20), new("Milk", 0, 40, 80, 20), new("Bread", 0, 80, 80, 20),
            new("2.50", 400, 42, 60, 18), new("3.00", 400, 81, 60, 20), new("TOTAL", 0, 130, 80, 25), new("5.50", 400, 131, 60, 23)]);
        check(Read(layout).ItemsMatchTotal && Read(layout).Items.Count == 2, "spatial OCR reconstruction joins separate product and price blocks by receipt row");
        var scrambled = ReceiptTextLayout.ReadRows([
            new("2.85", 400, 41, 60, 20), new("500", 120, 40, 35, 20), new("Cola", 0, 40, 50, 20),
            new("ml", 165, 39, 20, 20), new("Zero", 60, 41, 50, 20), new("TOTAL", 0, 90, 100, 20), new("2.85", 400, 90, 60, 20)]);
        check(Read(scrambled).Items.Single().ProductName == "Cola Zero 500 ml", "out-of-order OCR words retain product name word order");
        ReceiptTextBox Tilt(ReceiptTextBox b)
        {
            var a = 12 * Math.PI / 180; var c = Math.Cos(a); var s = Math.Sin(a);
            var x = b.Left + b.Width / 2; var y = b.Top + b.Height / 2;
            var w = b.Width * c + b.Height * s; var h = b.Height * c + b.Width * s;
            return b with { Left = x * c - y * s - w / 2, Top = x * s + y * c - h / 2, Width = w, Height = h };
        }
        var tilted = ReceiptTextLayout.ReadRows(new ReceiptTextBox[] {
            new("SHOP", 0, 0, 80, 20), new("Milk", 0, 50, 80, 20), new("Bread", 0, 90, 80, 20),
            new("2.50", 400, 50, 60, 20), new("3.00", 400, 90, 60, 20), new("TOTAL", 0, 140, 80, 20), new("5.50", 400, 140, 60, 20)
        }.Select(Tilt), 12);
        check(Read(tilted).ItemsMatchTotal && Read(tilted).Items.Count == 2, "angled Android OCR boxes are straightened before matching products to prices");
        var unclear = Read("SHOP\nDescription\nMilk 2.50\nBread 3.OO\nTOTAL 5.50");
        check(unclear.Items.Count == 2 && unclear.Items[1].ProductName == "Bread" && unclear.Items[1].AmountChf is null,
            "unclear price characters are left for review without polluting the product name");
    }
}
