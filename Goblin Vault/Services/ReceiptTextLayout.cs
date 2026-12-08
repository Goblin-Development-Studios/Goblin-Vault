namespace Goblin_Vault.Services;

public sealed record ReceiptTextBox(string Text, double Left, double Top, double Width, double Height);

public static class ReceiptTextLayout
{
    // OCR engines often return a price column as a separate block. Rebuild rows
    // from word positions before interpreting any amounts.
    public static string ReadRows(IEnumerable<ReceiptTextBox> boxes, double clockwiseDegrees = 0) =>
        string.Join("\n", ReadLayout(boxes, clockwiseDegrees).Select(r => r.Text));

    public static ReceiptTextBox[] ReadLayout(IEnumerable<ReceiptTextBox> boxes, double clockwiseDegrees = 0)
    {
        var words = boxes.Where(b => !string.IsNullOrWhiteSpace(b.Text) && b.Height > 0 && b.Width > 0)
            .Select(b => (Original: b, Flat: Straighten(b, clockwiseDegrees))).ToArray();
        var originals = words.ToLookup(w => w.Flat, w => w.Original);
        var ordered = words.Select(w => w.Flat)
            .OrderBy(b => b.Top + b.Height / 2).ThenBy(b => b.Left).ToArray();
        var rows = new List<List<ReceiptTextBox>>();
        foreach (var word in ordered)
        {
            var row = rows.LastOrDefault(r => Math.Abs(r.Average(w => w.Top + w.Height / 2) - (word.Top + word.Height / 2))
                <= Math.Min(r.Average(w => w.Height), word.Height) * 0.55);
            if (row is null) rows.Add([word]); else row.Add(word);
        }
        var result = rows.Select(row =>
        {
            var sorted = row.OrderBy(w => w.Left).ToArray();
            var line = sorted[0].Text;
            for (var i = 1; i < sorted.Length; i++)
            {
                var gap = sorted[i].Left - sorted[i - 1].Left - sorted[i - 1].Width;
                line += (gap > sorted[i].Height * 1.5 ? "  " : " ") + sorted[i].Text;
            }
            var bounds = sorted.Select(w => originals[w].First()).ToArray();
            var left = bounds.Min(b => b.Left); var top = bounds.Min(b => b.Top);
            return new ReceiptTextBox(line, left, top, bounds.Max(b => b.Left + b.Width) - left, bounds.Max(b => b.Top + b.Height) - top);
        }).ToArray();
        return result.Where((row, i) => i + 1 == result.Length ||
            !ReceiptLineParser.IsUnitPriceBeforeItem(row, result[i + 1])).ToArray();
    }

    private static ReceiptTextBox Straighten(ReceiptTextBox box, double degrees)
    {
        if (!double.IsFinite(degrees) || Math.Abs(degrees) < 0.01) return box;
        var angle = degrees * Math.PI / 180;
        var cos = Math.Cos(angle); var sin = Math.Sin(angle);
        var x = box.Left + box.Width / 2; var y = box.Top + box.Height / 2;
        var divisor = cos * cos - sin * sin;
        var width = Math.Abs(divisor) > 0.15 ? Math.Max(1, (box.Width * Math.Abs(cos) - box.Height * Math.Abs(sin)) / divisor) : box.Width;
        var height = Math.Abs(divisor) > 0.15 ? Math.Max(1, (box.Height * Math.Abs(cos) - box.Width * Math.Abs(sin)) / divisor) : Math.Min(box.Width, box.Height) * 0.3;
        return box with { Left = x * cos + y * sin - width / 2, Top = -x * sin + y * cos - height / 2, Width = width, Height = height };
    }
}
