using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.FastTree;

namespace Desk.Forecasting;

public readonly record struct Prediction(double Point, double Lo, double Hi);

public interface ICashModel : IDisposable
{
    string Name { get; }
    Prediction Predict(in FeatureVector row);
    double ProbabilityBelow(in FeatureVector row, double threshold);
}

public static class ModelFitter
{
    public static IReadOnlyDictionary<string, ICashModel> FitAll(BookView view, int fitOrigin, int earliestOrigin)
    {
        var rows = view.Rows(fitOrigin, earliestOrigin, labelledOnly: true);
        var calibStart = fitOrigin - ModelPipeline.CalibrationOrigins;
        var fitRows = rows.Where(r => r.OriginIndex < calibStart).ToList();
        var calibRows = rows.Where(r => r.OriginIndex >= calibStart).ToList();
        if (fitRows.Count < 50 || calibRows.Count < 20)
        {
            throw new InvalidOperationException(
                $"Not enough walk-forward rows at origin {fitOrigin}: fit {fitRows.Count}, calibration {calibRows.Count}.");
        }

        return new Dictionary<string, ICashModel>
        {
            ["naive"] = NaiveModel.Fit(fitRows, calibRows),
            ["statistical"] = RidgeModel.Fit(fitRows, calibRows),
            ["fasttree"] = FastTreeModel.Fit(fitRows, calibRows),
        };
    }

    public static ICashModel FitOne(BookView view, string name, int fitOrigin, int earliestOrigin)
    {
        var rows = view.Rows(fitOrigin, earliestOrigin, labelledOnly: true);
        var calibStart = fitOrigin - ModelPipeline.CalibrationOrigins;
        var fitRows = rows.Where(r => r.OriginIndex < calibStart).ToList();
        var calibRows = rows.Where(r => r.OriginIndex >= calibStart).ToList();
        if (fitRows.Count < 50 || calibRows.Count < 20)
        {
            throw new InvalidOperationException(
                $"Not enough walk-forward rows at origin {fitOrigin}: fit {fitRows.Count}, calibration {calibRows.Count}.");
        }

        return name switch
        {
            "naive" => NaiveModel.Fit(fitRows, calibRows),
            "statistical" => RidgeModel.Fit(fitRows, calibRows),
            "fasttree" => FastTreeModel.Fit(fitRows, calibRows),
            _ => throw new ArgumentException($"Unknown model '{name}'.", nameof(name)),
        };
    }
}

internal static class IntervalMath
{
    public static Prediction Build(double point, double q10, double q90)
    {
        var lo = point + q10;
        var hi = point + q90;
        if (lo > hi)
        {
            (lo, hi) = (hi, lo);
        }

        lo = Math.Min(lo, point);
        hi = Math.Max(hi, point);
        return new Prediction(point, lo, hi);
    }

    public static (double[] Q10, double[] Q90, List<double>[] Residuals) ResidualsByHorizon(
        IReadOnlyList<FeatureVector> calib,
        Func<FeatureVector, double> point)
    {
        var buckets = new List<double>[ModelPipeline.Horizon + 1];
        var all = new List<double>();
        for (var h = 0; h <= ModelPipeline.Horizon; h++)
        {
            buckets[h] = new List<double>();
        }

        foreach (var row in calib)
        {
            var residual = row.Label - point(row);
            buckets[row.Horizon].Add(residual);
            all.Add(residual);
        }

        var q10 = new double[ModelPipeline.Horizon + 1];
        var q90 = new double[ModelPipeline.Horizon + 1];
        for (var h = 1; h <= ModelPipeline.Horizon; h++)
        {
            var sample = buckets[h].Count >= 8 ? buckets[h] : all;
            q10[h] = ScoreMath.Quantile(sample, 0.10);
            q90[h] = ScoreMath.Quantile(sample, 0.90);
        }

        return (q10, q90, buckets);
    }

    public static double ProbabilityBelow(IReadOnlyList<double> residuals, IReadOnlyList<double> fallback, double point, double threshold)
    {
        var sample = residuals.Count >= 8 ? residuals : fallback;
        if (sample.Count == 0)
        {
            return point < threshold ? 1 : 0;
        }

        var hits = 0;
        foreach (var residual in sample)
        {
            if (point + residual < threshold)
            {
                hits++;
            }
        }

        return hits / (double)sample.Count;
    }
}

internal sealed class NaiveModel : ICashModel
{
    private readonly Dictionary<(int Fund, int Horizon), double> _means;
    private readonly double[] _q10;
    private readonly double[] _q90;
    private readonly List<double>[] _residuals;
    private readonly List<double> _allResiduals;

    private NaiveModel(
        Dictionary<(int Fund, int Horizon), double> means,
        double[] q10,
        double[] q90,
        List<double>[] residuals)
    {
        _means = means;
        _q10 = q10;
        _q90 = q90;
        _residuals = residuals;
        _allResiduals = residuals.SelectMany(r => r).ToList();
    }

    public string Name => "naive";

    public static NaiveModel Fit(IReadOnlyList<FeatureVector> fit, IReadOnlyList<FeatureVector> calib)
    {
        var groups = fit.GroupBy(r => (r.FundIndex, r.Horizon))
            .ToDictionary(g => g.Key, g => g.Average(r => r.Label));
        var (q10, q90, residuals) = IntervalMath.ResidualsByHorizon(calib, row => Lookup(groups, row));
        return new NaiveModel(groups, q10, q90, residuals);
    }

    public Prediction Predict(in FeatureVector row)
    {
        var point = Lookup(_means, row);
        return IntervalMath.Build(point, _q10[row.Horizon], _q90[row.Horizon]);
    }

    public double ProbabilityBelow(in FeatureVector row, double threshold) =>
        IntervalMath.ProbabilityBelow(_residuals[row.Horizon], _allResiduals, Lookup(_means, row), threshold);

    public void Dispose()
    {
    }

    private static double Lookup(Dictionary<(int Fund, int Horizon), double> means, FeatureVector row) =>
        means.TryGetValue((row.FundIndex, row.Horizon), out var mean) ? mean : 0;
}

internal sealed class RidgeModel : ICashModel
{
    private readonly double[] _beta;
    private readonly double[] _mean;
    private readonly double[] _std;
    private readonly double[] _q10;
    private readonly double[] _q90;
    private readonly List<double>[] _residuals;
    private readonly List<double> _allResiduals;

    private RidgeModel(double[] beta, double[] mean, double[] std, double[] q10, double[] q90, List<double>[] residuals)
    {
        _beta = beta;
        _mean = mean;
        _std = std;
        _q10 = q10;
        _q90 = q90;
        _residuals = residuals;
        _allResiduals = residuals.SelectMany(r => r).ToList();
    }

    public string Name => "statistical";

    public static RidgeModel Fit(IReadOnlyList<FeatureVector> fit, IReadOnlyList<FeatureVector> calib)
    {
        const int features = 9;
        var count = fit.Count;
        var mean = new double[features];
        var std = new double[features];
        foreach (var row in fit)
        {
            var x = Design(row);
            for (var j = 0; j < features; j++)
            {
                mean[j] += x[j];
            }
        }

        for (var j = 0; j < features; j++)
        {
            mean[j] /= count;
        }

        foreach (var row in fit)
        {
            var x = Design(row);
            for (var j = 0; j < features; j++)
            {
                var d = x[j] - mean[j];
                std[j] += d * d;
            }
        }

        for (var j = 0; j < features; j++)
        {
            std[j] = Math.Sqrt(std[j] / count);
            if (std[j] < 1e-8)
            {
                std[j] = 1;
            }
        }

        var width = features + 1;
        var gram = new double[width, width];
        var rhs = new double[width];
        foreach (var row in fit)
        {
            var z = Standardized(Design(row), mean, std);
            for (var j = 0; j < width; j++)
            {
                rhs[j] += z[j] * row.Label;
                for (var k = 0; k < width; k++)
                {
                    gram[j, k] += z[j] * z[k];
                }
            }
        }

        const double lambda = 1.0;
        for (var j = 1; j < width; j++)
        {
            gram[j, j] += lambda;
        }

        var beta = Solve(gram, rhs);
        double Point(FeatureVector row) => Dot(beta, Standardized(Design(row), mean, std));
        var (q10, q90, residuals) = IntervalMath.ResidualsByHorizon(calib, Point);
        return new RidgeModel(beta, mean, std, q10, q90, residuals);
    }

    public Prediction Predict(in FeatureVector row)
    {
        var point = Dot(_beta, Standardized(Design(row), _mean, _std));
        return IntervalMath.Build(point, _q10[row.Horizon], _q90[row.Horizon]);
    }

    public double ProbabilityBelow(in FeatureVector row, double threshold)
    {
        var point = Dot(_beta, Standardized(Design(row), _mean, _std));
        return IntervalMath.ProbabilityBelow(_residuals[row.Horizon], _allResiduals, point, threshold);
    }

    public IReadOnlyList<(string Name, double Contribution, double Raw)> Contributions(in FeatureVector row)
    {
        var raw = Design(row);
        var z = Standardized(raw, _mean, _std);
        var names = new[]
        {
            "intercept",
            "harbour fund",
            "meridian fund",
            "horizon",
            "uncertain dealing days",
            "month-end settlements",
            "dividend pay dates",
            "previous day net",
            "short roll",
            "month roll",
        };
        var items = new List<(string Name, double Contribution, double Raw)>(names.Length);
        items.Add((names[0], _beta[0] * z[0], 1));
        for (var i = 0; i < raw.Length; i++)
        {
            items.Add((names[i + 1], _beta[i + 1] * z[i + 1], raw[i]));
        }

        return items;
    }

    public void Dispose()
    {
    }

    private static double[] Design(FeatureVector row) =>
    [
        row.FundIndex == 1 ? 1 : 0,
        row.FundIndex == 2 ? 1 : 0,
        row.Horizon,
        row.UncertainDays,
        row.MonthEndSettlements,
        row.DividendPays,
        row.Lag1,
        row.Roll5,
        row.Roll21,
    ];

    private static double[] Standardized(double[] raw, double[] mean, double[] std)
    {
        var z = new double[raw.Length + 1];
        z[0] = 1;
        for (var i = 0; i < raw.Length; i++)
        {
            z[i + 1] = (raw[i] - mean[i]) / std[i];
        }

        return z;
    }

    private static double Dot(double[] beta, double[] z)
    {
        double sum = 0;
        for (var i = 0; i < beta.Length; i++)
        {
            sum += beta[i] * z[i];
        }

        return sum;
    }

    private static double[] Solve(double[,] matrix, double[] rhs)
    {
        var n = rhs.Length;
        var a = new double[n, n + 1];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                a[r, c] = matrix[r, c];
            }

            a[r, n] = rhs[r];
        }

        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            var best = Math.Abs(a[col, col]);
            for (var r = col + 1; r < n; r++)
            {
                var value = Math.Abs(a[r, col]);
                if (value > best)
                {
                    best = value;
                    pivot = r;
                }
            }

            if (best < 1e-12)
            {
                throw new InvalidOperationException("Ridge system is singular.");
            }

            if (pivot != col)
            {
                for (var c = col; c <= n; c++)
                {
                    (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
                }
            }

            var div = a[col, col];
            for (var c = col; c <= n; c++)
            {
                a[col, c] /= div;
            }

            for (var r = 0; r < n; r++)
            {
                if (r == col)
                {
                    continue;
                }

                var factor = a[r, col];
                if (factor == 0)
                {
                    continue;
                }

                for (var c = col; c <= n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }
            }
        }

        var solution = new double[n];
        for (var i = 0; i < n; i++)
        {
            solution[i] = a[i, n];
        }

        return solution;
    }
}

internal sealed class FastTreeModel : ICashModel
{
    private const double Scale = 1000d;
    private readonly PredictionEngine<TrainRow, ScoreOut> _engine;
    private readonly double[] _q10;
    private readonly double[] _q90;
    private readonly List<double>[] _residuals;
    private readonly List<double> _allResiduals;

    private FastTreeModel(
        PredictionEngine<TrainRow, ScoreOut> engine,
        double[] q10,
        double[] q90,
        List<double>[] residuals)
    {
        _engine = engine;
        _q10 = q10;
        _q90 = q90;
        _residuals = residuals;
        _allResiduals = residuals.SelectMany(r => r).ToList();
    }

    public string Name => "fasttree";

    public static FastTreeModel Fit(IReadOnlyList<FeatureVector> fit, IReadOnlyList<FeatureVector> calib)
    {
        var ml = new MLContext(seed: 42);
        var data = ml.Data.LoadFromEnumerable(fit.Select(row => ToRow(row, withLabel: true)));
        var pipeline = ml.Transforms.Concatenate(
                "Features",
                nameof(TrainRow.Harbour),
                nameof(TrainRow.Meridian),
                nameof(TrainRow.Horizon),
                nameof(TrainRow.UncertainDays),
                nameof(TrainRow.MonthEndSettlements),
                nameof(TrainRow.DividendPays),
                nameof(TrainRow.Lag1),
                nameof(TrainRow.Roll5),
                nameof(TrainRow.Roll21))
            .Append(ml.Regression.Trainers.FastTree(new FastTreeRegressionTrainer.Options
            {
                LabelColumnName = "Label",
                FeatureColumnName = "Features",
                NumberOfLeaves = 16,
                NumberOfTrees = 40,
                MinimumExampleCountPerLeaf = 20,
                LearningRate = 0.15,
                Seed = 42,
                FeatureSelectionSeed = 42,
                NumberOfThreads = 1,
                FeatureFraction = 1,
                BaggingExampleFraction = 1,
                FeatureFractionPerSplit = 1,
            }));

        var model = pipeline.Fit(data);
        var engine = ml.Model.CreatePredictionEngine<TrainRow, ScoreOut>(model);
        double Point(FeatureVector row) => engine.Predict(ToRow(row, withLabel: false)).Score * Scale;
        var (q10, q90, residuals) = IntervalMath.ResidualsByHorizon(calib, Point);
        return new FastTreeModel(engine, q10, q90, residuals);
    }

    public Prediction Predict(in FeatureVector row)
    {
        var point = _engine.Predict(ToRow(row, withLabel: false)).Score * Scale;
        return IntervalMath.Build(point, _q10[row.Horizon], _q90[row.Horizon]);
    }

    public double ProbabilityBelow(in FeatureVector row, double threshold)
    {
        var point = _engine.Predict(ToRow(row, withLabel: false)).Score * Scale;
        return IntervalMath.ProbabilityBelow(_residuals[row.Horizon], _allResiduals, point, threshold);
    }

    public void Dispose() => _engine.Dispose();

    private static TrainRow ToRow(FeatureVector row, bool withLabel) => new()
    {
        Harbour = row.FundIndex == 1 ? 1 : 0,
        Meridian = row.FundIndex == 2 ? 1 : 0,
        Horizon = row.Horizon,
        UncertainDays = (float)row.UncertainDays,
        MonthEndSettlements = (float)row.MonthEndSettlements,
        DividendPays = (float)row.DividendPays,
        Lag1 = (float)(row.Lag1 / Scale),
        Roll5 = (float)(row.Roll5 / Scale),
        Roll21 = (float)(row.Roll21 / Scale),
        Label = withLabel ? (float)(row.Label / Scale) : 0,
    };

    public sealed class TrainRow
    {
        public float Harbour { get; set; }
        public float Meridian { get; set; }
        public float Horizon { get; set; }
        public float UncertainDays { get; set; }
        public float MonthEndSettlements { get; set; }
        public float DividendPays { get; set; }
        public float Lag1 { get; set; }
        public float Roll5 { get; set; }
        public float Roll21 { get; set; }
        public float Label { get; set; }
    }

    public sealed class ScoreOut
    {
        [ColumnName("Score")]
        public float Score { get; set; }
    }
}
