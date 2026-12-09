using System.Text.Json;
using Desk;
using Desk.Data;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Reporting;

var writeBaseline = args.Any(arg => arg == "--write-baseline");
var output = args.FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal)) ?? "artifacts";
Directory.CreateDirectory(output);

var book = SyntheticBookGenerator.Generate();
Console.WriteLine($"Book seed {book.Seed}. Flows {book.Flows.Count}. Net {book.NetCash:F2}. As of {book.AsOf:yyyy-MM-dd}.");
foreach (var fund in book.Funds)
{
    var view = BookView.Build(book);
    var index = book.Funds.ToList().IndexOf(fund);
    Console.WriteLine($"  {fund.Id}: cash {view.CashAt(index, book.AsOfIndex):F0}, buffer {fund.Buffer:F0}, idle {fund.IdleThreshold:F0}");
}

var watch = System.Diagnostics.Stopwatch.StartNew();
var report = WalkForwardBacktest.Run(book);
watch.Stop();
Console.WriteLine($"Backtest {watch.Elapsed.TotalSeconds:F1}s. Champion {report.Champion}.");
foreach (var model in report.Models)
{
    Console.WriteLine($"  {model.Name}: MAE {model.Mae:F2}  pinball {model.Pinball:F2}  coverage {model.Coverage:P2}");
}

foreach (var promotion in report.Promotions)
{
    Console.WriteLine($"  {promotion.Challenger} vs {promotion.Against}: {promotion.Outcome} ({promotion.MaeImprovement:P2})");
}

Console.WriteLine($"Drift PSI {report.Drift.MaxPsi:F3} {report.Drift.PsiBand}. Retrain {report.Drift.RetrainRecommended}. Origins {report.Drift.Origins.Count}. {report.Drift.Reason}");

var jsonPath = Path.Combine(output, "backtest-report.json");
var mdPath = Path.Combine(output, "backtest-report.md");
File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, JsonDefaults.Options));
File.WriteAllText(mdPath, ReportMarkdown.Render(report));
ReportStore.Save(jsonPath, report);
Console.WriteLine($"Wrote {jsonPath}");

var live = LiveDesk.Create(book, report.ProductionPin);
Console.WriteLine($"Pin {report.ProductionPin}. Flags {live.Flags.Count}.");
foreach (var flag in live.Flags)
{
    Console.WriteLine($"  {flag.Kind} {flag.FundId} {flag.ValueDate:yyyy-MM-dd} amount {flag.ActionAmount:F0} p50 context {flag.Context.ClosingP50:F0}");
}

var baselinePath = Path.GetFullPath(Path.Combine(output, "..", "baselines", "champion-metrics.json"));
if (writeBaseline)
{
    var champion = report.Models.Single(model => model.Name == report.Champion);
    var baseline = new ChampionBaseline
    {
        Champion = report.Champion,
        Mae = champion.Mae,
        Pinball = champion.Pinball,
        Coverage = champion.Coverage,
        MaeToleranceRatio = 0.05,
        PinballToleranceRatio = 0.05,
        CoverageTolerance = 0.03,
        FlowCount = book.Flows.Count,
        NetCash = book.NetCash,
        Seed = book.Seed,
    };
    Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
    File.WriteAllText(baselinePath, JsonSerializer.Serialize(baseline, JsonDefaults.Options));
    Console.WriteLine($"Wrote {baselinePath}");
}
else if (File.Exists(RepoPaths.BaselineFile()))
{
    var baseline = JsonSerializer.Deserialize<ChampionBaseline>(File.ReadAllText(RepoPaths.BaselineFile()), JsonDefaults.Options)
        ?? throw new InvalidOperationException("Baseline file is empty.");
    var failures = RegressionGate.Evaluate(report, book, baseline);
    foreach (var failure in failures)
    {
        Console.Error.WriteLine(failure);
    }

    if (failures.Count > 0)
    {
        return 1;
    }
}

return 0;
