using System.Globalization;
using System.Text;
using System.Text.Json;
using Desk.Explain;
using Desk.Forecasting;

namespace Desk.Reporting;

public sealed record ChampionBaseline
{
    public string Champion { get; init; } = "";
    public double Mae { get; init; }
    public double Pinball { get; init; }
    public double Coverage { get; init; }
    public double MaeToleranceRatio { get; init; } = 0.05;
    public double PinballToleranceRatio { get; init; } = 0.05;
    public double CoverageTolerance { get; init; } = 0.03;
    public int FlowCount { get; init; }
    public decimal NetCash { get; init; }
    public int Seed { get; init; }
}

public static class RepoPaths
{
    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Desk.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return AppContext.BaseDirectory;
    }

    public static string ReportFile()
    {
        var env = Environment.GetEnvironmentVariable("BACKTEST_REPORT");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        var rooted = Path.Combine(Root(), "artifacts", "backtest-report.json");
        if (File.Exists(rooted) || File.Exists(Path.Combine(Root(), "Desk.sln")))
        {
            return rooted;
        }

        return Path.Combine(AppContext.BaseDirectory, "artifacts", "backtest-report.json");
    }

    public static string BaselineFile() => Path.Combine(Root(), "baselines", "champion-metrics.json");
}

public static class ReportStore
{
    private static readonly object Gate = new();
    private static BacktestReport? _cached;

    public static BacktestReport LoadOrCompute(SyntheticBook book, string? path = null)
    {
        path ??= RepoPaths.ReportFile();
        lock (Gate)
        {
            if (_cached is not null
                && _cached.Fingerprint == book.Fingerprint
                && _cached.PipelineVersion == book.PipelineVersion)
            {
                return _cached;
            }

            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<BacktestReport>(File.ReadAllText(path), JsonDefaults.Options);
                if (loaded is not null
                    && loaded.Fingerprint == book.Fingerprint
                    && loaded.PipelineVersion == book.PipelineVersion
                    && !string.IsNullOrWhiteSpace(loaded.Champion))
                {
                    _cached = loaded;
                    return loaded;
                }
            }

            var report = WalkForwardBacktest.Run(book);
            _cached = report;
            TryWrite(path, report);
            return report;
        }
    }

    public static void Save(string path, BacktestReport report)
    {
        TryWrite(path, report);
        lock (Gate)
        {
            _cached = report;
        }
    }

    private static void TryWrite(string path, BacktestReport report)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(report, JsonDefaults.Options));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public static class RegressionGate
{
    public static IReadOnlyList<string> Evaluate(BacktestReport report, SyntheticBook book, ChampionBaseline baseline)
    {
        var failures = new List<string>();
        var champion = report.Models.SingleOrDefault(m => m.Name == report.Champion);
        if (champion is null)
        {
            failures.Add("The report has no score row for the champion.");
            return failures;
        }

        if (!string.Equals(report.Champion, baseline.Champion, StringComparison.Ordinal))
        {
            failures.Add($"Champion changed from {baseline.Champion} to {report.Champion}.");
        }

        if (book.Seed != baseline.Seed)
        {
            failures.Add($"Generator seed changed from {baseline.Seed} to {book.Seed}.");
        }

        if (book.Flows.Count != baseline.FlowCount)
        {
            failures.Add($"Flow count changed from {baseline.FlowCount} to {book.Flows.Count}.");
        }

        if (Math.Abs(book.NetCash - baseline.NetCash) > 0.01m)
        {
            failures.Add($"Net cash changed from {baseline.NetCash} to {book.NetCash}.");
        }

        var maeLimit = baseline.Mae * (1.0 + baseline.MaeToleranceRatio);
        if (champion.Mae > maeLimit)
        {
            failures.Add(
                $"Champion MAE {champion.Mae.ToString("F2", CultureInfo.InvariantCulture)} is above the tolerance limit {maeLimit.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        var pinballLimit = baseline.Pinball * (1.0 + baseline.PinballToleranceRatio);
        if (champion.Pinball > pinballLimit)
        {
            failures.Add(
                $"Champion pinball {champion.Pinball.ToString("F2", CultureInfo.InvariantCulture)} is above the tolerance limit {pinballLimit.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        if (champion.Coverage < baseline.Coverage - baseline.CoverageTolerance)
        {
            failures.Add(
                $"Champion coverage {champion.Coverage.ToString("F3", CultureInfo.InvariantCulture)} fell by more than the tolerance.");
        }

        return failures;
    }
}

public static class ReportMarkdown
{
    public static string Render(BacktestReport report)
    {
        var text = new StringBuilder();
        text.AppendLine("# Walk-forward backtest");
        text.AppendLine();
        text.AppendLine(ProductInfo.Disclaimer);
        text.AppendLine();
        text.AppendLine(report.PrimaryMetric);
        text.AppendLine();
        text.AppendLine($"Pipeline `{report.PipelineVersion}`. Seed `{report.Seed}`. Origins scored `{report.OriginsScored}`. Points scored `{report.PointsScored}`. Refit stride `{report.RefitStride}` business days.");
        text.AppendLine();
        text.AppendLine($"Nominal interval `{report.NominalCoverage:P0}`. Promotion margin `{report.MaeMargin:P0}` MAE. Minimum coverage `{report.MinCoverage:P0}`.");
        text.AppendLine();
        text.AppendLine($"Metric leader: `{report.Champion}` (`{report.ChampionVersion}`). Production pin: `{report.ProductionPin}` (`{report.ProductionPinVersion}`).");
        text.AppendLine();
        text.AppendLine(report.ExampleSignOff.Label);
        text.AppendLine();
        text.AppendLine("| Model | MAE | Pinball before | Coverage before | Pinball after | Coverage after |");
        text.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: |");
        foreach (var model in report.Models)
        {
            text.AppendLine($"| {model.DisplayName} | {model.Mae:F2} | {model.PinballBefore:F2} | {model.CoverageBefore:P2} | {model.PinballAfter:F2} | {model.CoverageAfter:P2} |");
        }

        text.AppendLine();
        text.AppendLine("## Interval calibration");
        text.AppendLine();
        text.AppendLine("Before is the residual 10th/90th percentile band. After adds the split-conformal adjustment. The served band stays the before band until a person signs a calibration that cleared the margin.");
        text.AppendLine();
        foreach (var interval in report.Intervals)
        {
            text.AppendLine($"- `{interval.Model}`: outcome `{interval.Outcome}`. {interval.Reason}");
        }

        text.AppendLine();
        text.AppendLine("## Promotion");
        text.AppendLine();
        text.AppendLine(WalkForwardBacktest.SignOffPolicy);
        text.AppendLine();
        foreach (var promotion in report.Promotions)
        {
            text.AppendLine($"- `{promotion.Challenger}` against `{promotion.Against}`: outcome `{promotion.Outcome}`, MAE improvement `{promotion.MaeImprovement:P2}`, margin met `{promotion.MarginMet}`, signed off `{promotion.SignedOff}`. {promotion.Reason}");
        }

        text.AppendLine();
        text.AppendLine("## Champion by horizon");
        text.AppendLine();
        foreach (var horizon in report.ChampionByHorizon)
        {
            text.AppendLine($"- Horizon {horizon.Horizon}: MAE {horizon.Mae:F2} over {horizon.Points} points.");
        }

        text.AppendLine();
        text.AppendLine("## Champion by fund");
        text.AppendLine();
        foreach (var fund in report.ChampionByFund)
        {
            text.AppendLine($"- `{fund.FundId}`: MAE {fund.Mae:F2} over {fund.Points} points.");
        }

        text.AppendLine();
        text.AppendLine("## Drift");
        text.AppendLine();
        var drift = report.Drift;
        text.AppendLine($"Max PSI `{drift.MaxPsi:F3}` ({drift.PsiBand}). Rolling MAE `{drift.RollingMae:F2}` (ratio `{drift.RollingRatio:F3}`). Retrain recommended: `{drift.RetrainRecommended}`. {drift.Reason}");
        foreach (var fund in drift.ByFund)
        {
            text.AppendLine($"- `{fund.FundId}` PSI net `{fund.PsiNet:F3}`, subscriptions `{fund.PsiSubscriptions:F3}`, redemptions `{fund.PsiRedemptions:F3}`.");
        }

        if (drift.Origins.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"Champion origin errors stored: `{drift.Origins.Count}`. The drift page uses them for rolling forecast error over time.");
        }

        text.AppendLine();
        return text.ToString();
    }
}
