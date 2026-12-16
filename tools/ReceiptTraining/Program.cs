using Microsoft.ML;
using Microsoft.ML.Data;
using System.Text.Json;
using Goblin_Vault.Services;
using Role = Goblin_Vault.Services.ReceiptLineRole;

// Train on explicitly labeled receipt lines. Keep whole shops out of each
// evaluation fold, so repeated scans and store-specific layouts cannot leak.
var path = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "examples.tsv");
var labeledLines = File.ReadLines(path).Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
var raw = Parse(labeledLines);
var rows = Encode(raw);
// These generic register formats cover rare labels even if the only shop
// with discounts or rounding is held out.
// Encode separately so receipt positions and evaluation counts cannot mix.
var patterns = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "retail-patterns.tsv")).Skip(1).ToArray();
var supplemental = Encode(Parse(patterns)).Select(r => r.Input).ToArray();
Console.WriteLine($"Training only: {supplemental.Length} synthetic lines. Benchmark: {rows.Length} lines.");

static (string Shop, string Receipt, Role Role, string Text)[] Parse(string[] lines) => lines
    .Select((l, index) => {
        var fields = l.Split('\t');
        if (fields.Length != 4 || !Enum.TryParse<Role>(fields[2], out var role) || !Enum.IsDefined(role))
            throw new InvalidDataException($"Invalid training row {index + 2}.");
        return (Shop: fields[0], Receipt: fields[1], Role: role, Text: fields[3]);
    }).ToArray();
static (string Shop, TrainingLine Input)[] Encode((string Shop, string Receipt, Role Role, string Text)[] raw) =>
    raw.GroupBy(r => (r.Shop, r.Receipt)).SelectMany(g => g.Select((r, i) =>
        (r.Shop, Input: new TrainingLine { Label = (uint)r.Role, Features = ReceiptLineModel.Encode(r.Text, i, g.Count()) }))).ToArray();

var shops = rows.Select(r => r.Shop).Distinct().ToArray();
if (shops.Length < 2) throw new InvalidDataException("Use examples from at least two shops for evaluation.");
var ml = new MLContext(seed: 23);
// Materialize an explicit class vocabulary, including rare roles which can
// be absent from the shops used to fit a particular evaluation fold.
var vocabulary = ml.Data.LoadFromEnumerable(Enum.GetValues<Role>().Select(r => new TrainingLine { Label = (uint)r }));
var keys = ml.Transforms.Conversion.MapValueToKey("RoleKey", nameof(TrainingLine.Label),
    keyOrdinality: Microsoft.ML.Transforms.ValueToKeyMappingEstimator.KeyOrdinality.ByValue).Fit(vocabulary);
var trainer = ml.MulticlassClassification.Trainers.LbfgsMaximumEntropy(new Microsoft.ML.Trainers.LbfgsMaximumEntropyMulticlassTrainer.Options {
    LabelColumnName = "RoleKey", NumberOfThreads = 1, MaximumNumberOfIterations = 350, L2Regularization = 0.1f, L1Regularization = 0
});
IDataView TrainingData(string? heldOut = null) => keys.Transform(ml.Data.LoadFromEnumerable(
    rows.Where(r => r.Shop != heldOut).Select(r => r.Input).Concat(supplemental)));

var benchmark = new EvaluationReport();
foreach (var heldOut in shops)
{
    var train = TrainingData(heldOut);
    var test = rows.Where(r => r.Shop == heldOut).Select(r => r.Input).ToArray();
    var model = trainer.Fit(train);
    var predictions = ml.Data.CreateEnumerable<Prediction>(model.Transform(keys.Transform(ml.Data.LoadFromEnumerable(test))), false).ToArray();
    for (var i = 0; i < test.Length; i++)
        benchmark.Add(heldOut, (Role)test[i].Label, (Role)predictions[i].PredictedLabel);
    var correct = predictions.Where((p, i) => p.PredictedLabel == test[i].Label).Count();
    var falseTotals = predictions.Where((p, i) => p.PredictedLabel == (uint)Role.Product && test[i].Label == (uint)Role.Total).Count();
    Console.WriteLine($"Held out {heldOut}: {correct}/{test.Length} correct line roles. Totals labeled as products: {falseTotals}.");
}

if (args.Length == 0)
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ReceiptTraining.csproj")))
        directory = directory.Parent;
    var reportPath = Path.Combine(directory?.FullName ?? AppContext.BaseDirectory, "Scanner results.md");
    benchmark.Write(reportPath, labeledLines, raw.Select(r => (r.Shop, r.Receipt)).Distinct().Count(), supplemental.Length);
    Console.WriteLine($"Open the evaluation in Visual Studio: {reportPath}");
}

if (args.Length >= 2)
{
    var all = TrainingData();
    var trained = trainer.Fit(all);
    if (Path.GetExtension(args[1]).Equals(".json", StringComparison.OrdinalIgnoreCase))
    {
        if (args.Length != 3 || !int.TryParse(args[2], out var revision) || revision <= 0)
            throw new ArgumentException("Supply a positive model revision after the JSON filename.");
        VBuffer<float>[] vectors = [];
        trained.Model.GetWeights(ref vectors, out var count);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new {
            format = 1, revision, weights = vectors.Take(count).Select(v => v.DenseValues().ToArray()),
            biases = trained.Model.GetBiases().ToArray()
        });
        var exported = ReceiptLineModel.Read(bytes);
        var predictions = ml.Data.CreateEnumerable<Prediction>(trained.Transform(all), false).ToArray();
        if (rows.Select(r => r.Input).Concat(supplemental)
            .Where((r, i) => (uint)exported.Predict(r.Features) != predictions[i].PredictedLabel).Any())
            throw new InvalidDataException("Export and ML.NET predictions disagree.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
        File.WriteAllBytes(args[1], bytes);
    }
    else
    {
        using var output = File.Create(args[1]);
        ml.Model.ConvertToOnnx(trained, all, output);
    }
    Console.WriteLine($"Exported receipt model to {args[1]}.");
}

sealed class Prediction { public uint PredictedLabel { get; set; } }
sealed class TrainingLine
{
    public uint Label { get; set; }
    [VectorType(ReceiptLineModel.FeatureCount)] public float[] Features { get; set; } = [];
}
