using System.Text.Json;
using System.Text.RegularExpressions;

namespace Goblin_Vault.Services;

internal enum ReceiptLineRole { Other = 1, Product, Detail, Discount, Rounding, Total }

// Format 1 fixes both the feature order and the class order. Training and
// inference share this type so a phone scores exactly the same inputs as ML.NET.
internal sealed class ReceiptLineModel
{
    internal const int FeatureCount = 13;
    internal const int MaxBytes = 16384;
    internal const string FileName = "receipt-model-v1.json";
    private readonly float[][] weights;
    private readonly float[] biases;
    internal int Revision { get; }

    private ReceiptLineModel(int revision, float[][] weights, float[] biases)
        => (Revision, this.weights, this.biases) = (revision, weights, biases);

    internal static ReceiptLineModel Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Receipt model is too large.");
        using var json = JsonDocument.Parse(bytes);
        var root = json.RootElement;
        var revision = root.GetProperty("revision").GetInt32();
        if (root.GetProperty("format").GetInt32() != 1 || revision < 1)
            throw new InvalidDataException("Unsupported receipt model.");
        static float[] Vector(JsonElement array, int size)
        {
            if (array.GetArrayLength() != size) throw new InvalidDataException("Invalid model shape.");
            var result = array.EnumerateArray().Select(value => value.GetSingle()).ToArray();
            if (result.Any(value => !float.IsFinite(value) || Math.Abs(value) > 1000))
                throw new InvalidDataException("Invalid coefficient.");
            return result;
        }
        var rows = root.GetProperty("weights");
        if (rows.GetArrayLength() != 6) throw new InvalidDataException("Invalid class count.");
        return new(revision, rows.EnumerateArray().Select(row => Vector(row, FeatureCount)).ToArray(), Vector(root.GetProperty("biases"), 6));
    }

    internal static ReceiptLineModel Bundled => Starter.Value;
    private static readonly Lazy<ReceiptLineModel> Starter = new(() => {
        using var source = typeof(ReceiptLineModel).Assembly.GetManifestResourceStream("Goblin_Vault." + FileName)
            ?? throw new InvalidDataException("Bundled receipt model is missing.");
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return Read(buffer.ToArray());
    });

    internal static float[] Encode(string text, int index, int lineCount)
    {
        var row = text.ToLowerInvariant();
        float Has(string pattern) => Regex.IsMatch(row, pattern, RegexOptions.CultureInvariant) ? 1 : 0;
        return [
            (float)index / Math.Max(1, lineCount - 1), Math.Min(row.Length / 60f, 1),
            Math.Min(Regex.Matches(row, @"\d+[.,]\d{2}\b").Count, 4) / 4f,
            Has(@"\d[.,]\d{2}\s*(?:[*#]|\d)?$"), Has(@"^[a-d]\s"), Has(@"^\d"),
            Has(@"\b(?:x|kg|stk)\b"), Has(@"\b(?:total|summe|gesamt|montant|totale)\b"),
            Has(@"\b(?:rundung|arrondi|rounding|arrotondamento)\b"), Has(@"\b(?:rabatt|discount|sconto|remise)\b"),
            Has(@"\b(?:mwst|tva|iva|vat|eft|debit|visa|kreditkarten)\b"), Has(@"-\s*\d"), Has(@"\b(?:chf|eur|fr)\b")
        ];
    }

    internal ReceiptLineRole Predict(float[] features)
    {
        float best = float.NegativeInfinity;
        int label = 0;
        for (int row = 0; row < weights.Length; row++)
        {
            var score = biases[row];
            for (int i = 0; i < FeatureCount; i++) score += weights[row][i] * features[i];
            if (score > best) { best = score; label = row; }
        }
        return (ReceiptLineRole)(label + 1);
    }
}
