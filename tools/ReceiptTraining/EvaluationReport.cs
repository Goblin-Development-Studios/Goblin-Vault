using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Role = Goblin_Vault.Services.ReceiptLineRole;

internal sealed class EvaluationReport
{
    private readonly List<(string Shop, Role Actual, Role Predicted)> predictions = [];

    internal void Add(string shop, Role actual, Role predicted) => predictions.Add((shop, actual, predicted));

    internal void Write(string path, string[] labeledLines, int receipts, int trainingOnly)
    {
        var correct = predictions.Count(p => p.Predicted == p.Actual);
        var totals = predictions.Where(p => p.Actual == Role.Total).ToArray();
        var mistakenTotals = totals.Count(p => p.Predicted == Role.Product);
        var shops = predictions.GroupBy(p => p.Shop).ToArray();
        var report = new StringBuilder();
        report.AppendLine("# Receipt scanner evaluation").AppendLine();
        report.AppendLine(FormattableString.Invariant(
            $"**{correct} of {predictions.Count} lines classified correctly ({(double)correct / predictions.Count:P1}).**"));
        report.AppendLine().AppendLine($"Each of the {shops.Length} shops was tested with a model trained on the other shops. The {receipts} example receipts in `examples.tsv` measure how well the model labels text lines. Phone scans and camera recognition are outside this benchmark.").AppendLine();
        report.AppendLine($"Each training fold also includes {trainingOnly} synthetic lines from `retail-patterns.tsv`. These are excluded from all reported scores.").AppendLine();
        report.AppendLine($"**{mistakenTotals} of {totals.Length} printed totals** were classified as products.").AppendLine();

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", labeledLines))));
        using var baselineFile = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "examples.baseline.json"));
        using var baselineJson = JsonDocument.Parse(baselineFile);
        var baseline = baselineJson.RootElement;
        if (hash == baseline.GetProperty("datasetSha256").GetString() && predictions.Count == baseline.GetProperty("lines").GetInt32())
        {
            var release = baseline.GetProperty("release").GetString();
            report.AppendLine($"| On the same benchmark | Beta {release} | Current trainer |")
                .AppendLine("|---|---:|---:|")
                .AppendLine($"| Correct line labels | {baseline.GetProperty("correct").GetInt32()} / {predictions.Count} | {correct} / {predictions.Count} |")
                .AppendLine($"| Printed totals counted as products | {baseline.GetProperty("totalsAsProducts").GetInt32()} | {mistakenTotals} |").AppendLine();
        }
        else report.AppendLine("The example dataset has changed since the beta baseline. A direct comparison requires the same labeled lines.").AppendLine();

        report.AppendLine("## Results by shop").AppendLine()
            .AppendLine("| Held-out shop | Correct / tested | Accuracy |").AppendLine("|---|---:|---:|");
        foreach (var shop in shops)
        {
            var hits = shop.Count(p => p.Actual == p.Predicted);
            var tested = shop.Count();
            var name = shop.Key.Replace("|", "\\|");
            report.AppendLine(FormattableString.Invariant($"| {name} | {hits} / {tested} | {(double)hits / tested:P1} |"));
        }

        var roles = Enum.GetValues<Role>();
        report.AppendLine().AppendLine("## Which lines were confused?").AppendLine()
            .AppendLine("Read across a row to see how the model classified that kind of line. Bold numbers are correct predictions. A dash means there were no examples in that cell.").AppendLine()
            .AppendLine("| Printed role ↓ / Predicted role → | " + string.Join(" | ", roles) + " |")
            .AppendLine("|---|" + string.Concat(roles.Select(_ => "---:|")));
        foreach (var actual in roles)
        {
            report.Append($"| {actual} |");
            foreach (var predicted in roles)
            {
                var count = predictions.Count(p => p.Actual == actual && p.Predicted == predicted);
                var value = count == 0 ? "—" : actual == predicted ? $"**{count}**" : count.ToString();
                report.Append($" {value} |");
            }
            report.AppendLine();
        }
        File.WriteAllText(path, report.ToString());
    }
}
