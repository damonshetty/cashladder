namespace Desk.Forecasting;

public static class WalkForwardBacktest
{
    public const string PrimaryMetric =
        "Walk-forward MAE of cumulative uncertain cash. That error is the closing-balance error, because known flows and the opening balance cancel.";

    public const string SignOffPolicy =
        "Production starts on the naive incumbent. The seeded operations role signs the lower-MAE challenger only when it clears the margin. The other challenger is submitted with no signature, so it cannot be promoted by the metrics alone.";

    public static BacktestReport Run(SyntheticBook book)
    {
        var view = BookView.Build(book);
        var last = view.AsOfIndex - ModelPipeline.Horizon;
        if (last < ModelPipeline.MinOrigin)
        {
            throw new InvalidOperationException("The synthetic history is too short for the walk-forward window.");
        }

        var acc = ModelCatalog.BakeOffOrder.ToDictionary(name => name, _ => new Accumulator(view.Funds.Count));
        IReadOnlyDictionary<string, ICashModel>? models = null;
        var fittedAt = int.MinValue;
        var origins = 0;
        try
        {
            for (var origin = ModelPipeline.MinOrigin; origin <= last; origin++)
            {
                if (models is null || origin - fittedAt >= ModelPipeline.RefitStride)
                {
                    Dispose(models);
                    models = ModelFitter.FitAll(view, origin, earliestOrigin: 0);
                    fittedAt = origin;
                }

                foreach (var item in acc.Values)
                {
                    item.BeginOrigin();
                }

                for (var fund = 0; fund < view.Funds.Count; fund++)
                {
                    for (var horizon = 1; horizon <= ModelPipeline.Horizon; horizon++)
                    {
                        var row = view.Vector(fund, origin, horizon, withLabel: true);
                        foreach (var name in ModelCatalog.BakeOffOrder)
                        {
                            acc[name].Add(fund, horizon, row.Label, models![name].Predict(row));
                        }
                    }
                }

                foreach (var item in acc.Values)
                {
                    item.EndOrigin();
                }

                origins++;
            }
        }
        finally
        {
            Dispose(models);
        }

        var scores = ModelCatalog.BakeOffOrder.Select(name => acc[name].ToScore(name)).ToList();
        var byName = scores.ToDictionary(s => s.Name);
        var best = new[] { "statistical", "fasttree" }
            .OrderBy(name => byName[name].Mae)
            .ThenBy(name => byName[name].Pinball)
            .First();
        var other = best == "statistical" ? "fasttree" : "statistical";
        var promotions = new List<PromotionRecord>
        {
            PromotionRule.Decide(byName["naive"], byName[best], signedOff: true),
        };
        var champion = promotions[0].Outcome == "promoted" ? best : "naive";
        promotions.Add(PromotionRule.Decide(byName[champion], byName[other], signedOff: false));

        var championAcc = acc[champion];
        var horizons = new List<HorizonScore>();
        for (var horizon = 1; horizon <= ModelPipeline.Horizon; horizon++)
        {
            horizons.Add(new HorizonScore
            {
                Horizon = horizon,
                Mae = championAcc.CountByHorizon[horizon] == 0
                    ? 0
                    : championAcc.AbsByHorizon[horizon] / championAcc.CountByHorizon[horizon],
                Points = championAcc.CountByHorizon[horizon],
            });
        }

        var funds = new List<FundScore>();
        for (var fund = 0; fund < view.Funds.Count; fund++)
        {
            funds.Add(new FundScore
            {
                FundId = view.Funds[fund].Id,
                Mae = championAcc.CountByFund[fund] == 0 ? 0 : championAcc.AbsByFund[fund] / championAcc.CountByFund[fund],
                Points = championAcc.CountByFund[fund],
            });
        }

        var championScore = byName[champion];
        return new BacktestReport
        {
            Fingerprint = book.Fingerprint,
            PipelineVersion = book.PipelineVersion,
            Seed = book.Seed,
            OriginsScored = origins,
            PointsScored = championScore.Points,
            RefitStride = ModelPipeline.RefitStride,
            PrimaryMetric = PrimaryMetric,
            NominalCoverage = ModelPipeline.NominalCoverage,
            MaeMargin = PromotionRule.MaeMargin,
            MinCoverage = PromotionRule.MinCoverage,
            Champion = champion,
            ChampionVersion = ModelCatalog.Version(champion),
            Models = scores,
            ChampionByHorizon = horizons,
            ChampionByFund = funds,
            Promotions = promotions,
            Drift = DriftMonitor.Evaluate(view, championAcc.OriginMae, championScore.Mae),
        };
    }

    public static ModelScore ScoreWindow(
        BookView view,
        string modelName,
        int fitOrigin,
        int earliestOrigin,
        int firstScore,
        int lastScore)
    {
        using var model = ModelFitter.FitOne(view, modelName, fitOrigin, earliestOrigin);
        var acc = new Accumulator(view.Funds.Count);
        for (var origin = firstScore; origin <= lastScore; origin++)
        {
            acc.BeginOrigin();
            for (var fund = 0; fund < view.Funds.Count; fund++)
            {
                for (var horizon = 1; horizon <= ModelPipeline.Horizon; horizon++)
                {
                    if (origin + horizon > view.AsOfIndex)
                    {
                        break;
                    }

                    var row = view.Vector(fund, origin, horizon, withLabel: true);
                    acc.Add(fund, horizon, row.Label, model.Predict(row));
                }
            }

            acc.EndOrigin();
        }

        return acc.ToScore(modelName);
    }

    private static void Dispose(IReadOnlyDictionary<string, ICashModel>? models)
    {
        if (models is null)
        {
            return;
        }

        foreach (var model in models.Values)
        {
            model.Dispose();
        }
    }

    private sealed class Accumulator
    {
        private double _originAbs;
        private int _originCount;

        public Accumulator(int funds)
        {
            AbsByFund = new double[funds];
            CountByFund = new int[funds];
        }

        public double Abs { get; private set; }
        public double Pinball { get; private set; }
        public double Pinball50 { get; private set; }
        public int Covered { get; private set; }
        public int Count { get; private set; }
        public double[] AbsByHorizon { get; } = new double[ModelPipeline.Horizon + 1];
        public int[] CountByHorizon { get; } = new int[ModelPipeline.Horizon + 1];
        public double[] AbsByFund { get; }
        public int[] CountByFund { get; }
        public List<double> OriginMae { get; } = new();

        public void BeginOrigin()
        {
            _originAbs = 0;
            _originCount = 0;
        }

        public void Add(int fund, int horizon, double actual, Prediction prediction)
        {
            var error = Math.Abs(actual - prediction.Point);
            Abs += error;
            Pinball += 0.5 * (
                ScoreMath.Pinball(actual, prediction.Lo, 0.10) +
                ScoreMath.Pinball(actual, prediction.Hi, 0.90));
            Pinball50 += ScoreMath.Pinball(actual, prediction.Point, 0.50);
            if (actual >= prediction.Lo && actual <= prediction.Hi)
            {
                Covered++;
            }

            Count++;
            AbsByHorizon[horizon] += error;
            CountByHorizon[horizon]++;
            AbsByFund[fund] += error;
            CountByFund[fund]++;
            _originAbs += error;
            _originCount++;
        }

        public void EndOrigin()
        {
            if (_originCount > 0)
            {
                OriginMae.Add(_originAbs / _originCount);
            }
        }

        public ModelScore ToScore(string name) => new()
        {
            Name = name,
            DisplayName = ModelCatalog.Display(name),
            Version = ModelCatalog.Version(name),
            Mae = Count == 0 ? 0 : Abs / Count,
            Pinball = Count == 0 ? 0 : Pinball / Count,
            PinballAtMedian = Count == 0 ? 0 : Pinball50 / Count,
            Coverage = Count == 0 ? 0 : Covered / (double)Count,
            Points = Count,
        };
    }
}
