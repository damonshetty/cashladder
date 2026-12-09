namespace Desk.Forecasting;

public static class WalkForwardBacktest
{
    public const string PrimaryMetric =
        "Walk-forward MAE of cumulative uncertain cash. That error is the closing-balance error, because known flows and the opening balance cancel.";

    public const string SignOffPolicy =
        "The opening pin is an example sign-off stored in the synthetic book. It is not a live approval. A challenger stays pending until a person signs it in the desk. Metrics alone do not move the pin.";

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
                            var model = models![name];
                            acc[name].Add(fund, horizon, row.Label, model.PredictRaw(row), model.PredictCalibrated(row));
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
            PromotionRule.Decide(byName["naive"], byName[best], signedOff: false),
            PromotionRule.Decide(byName[best], byName[other], signedOff: false),
        };
        var intervals = ModelCatalog.BakeOffOrder
            .Select(name => IntervalCalibrationRule.Decide(
                name,
                byName[name].PinballBefore,
                byName[name].CoverageBefore,
                byName[name].PinballAfter,
                byName[name].CoverageAfter))
            .ToList();
        var champion = best;
        const string productionPin = "naive";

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
            ProductionPin = productionPin,
            ProductionPinVersion = ModelCatalog.Version(productionPin),
            ExampleSignOff = new ExampleSignOff
            {
                Model = productionPin,
                Version = ModelCatalog.Version(productionPin),
                Label = "Example sign-off in the synthetic book. Not a live approval.",
                IsLiveApproval = false,
            },
            Models = scores,
            Intervals = intervals,
            ChampionByHorizon = horizons,
            ChampionByFund = funds,
            Promotions = promotions,
            Drift = DriftMonitor.Evaluate(view, championAcc.OriginMae, championScore.Mae) with
            {
                Origins = championAcc.OriginMaeByFund.Select((row, index) => new OriginError
                {
                    Origin = ModelPipeline.MinOrigin + index,
                    MaeByFund = row.ToList(),
                }).ToList(),
            },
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
                    var prediction = model.Predict(row);
                    acc.Add(fund, horizon, row.Label, prediction, prediction);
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
            _originAbsByFund = new double[funds];
            _originCountByFund = new int[funds];
        }

        public double Abs { get; private set; }
        public double Pinball { get; private set; }
        public double Pinball50 { get; private set; }
        public int Covered { get; private set; }
        public double PinballBefore { get; private set; }
        public int CoveredBefore { get; private set; }
        public double PinballAfter { get; private set; }
        public int CoveredAfter { get; private set; }
        public int Count { get; private set; }
        public double[] AbsByHorizon { get; } = new double[ModelPipeline.Horizon + 1];
        public int[] CountByHorizon { get; } = new int[ModelPipeline.Horizon + 1];
        public double[] AbsByFund { get; }
        public int[] CountByFund { get; }
        public List<double> OriginMae { get; } = new();
        public List<double[]> OriginMaeByFund { get; } = new();
        private readonly double[] _originAbsByFund;
        private readonly int[] _originCountByFund;

        public void BeginOrigin()
        {
            _originAbs = 0;
            _originCount = 0;
            Array.Clear(_originAbsByFund);
            Array.Clear(_originCountByFund);
        }

        public void Add(int fund, int horizon, double actual, Prediction raw, Prediction calibrated)
        {
            var error = Math.Abs(actual - raw.Point);
            Abs += error;
            Pinball += IntervalPinball(actual, raw);
            PinballBefore += IntervalPinball(actual, raw);
            PinballAfter += IntervalPinball(actual, calibrated);
            Pinball50 += ScoreMath.Pinball(actual, raw.Point, 0.50);
            if (Inside(actual, raw))
            {
                Covered++;
                CoveredBefore++;
            }

            if (Inside(actual, calibrated))
            {
                CoveredAfter++;
            }

            Count++;
            AbsByHorizon[horizon] += error;
            CountByHorizon[horizon]++;
            AbsByFund[fund] += error;
            CountByFund[fund]++;
            _originAbs += error;
            _originCount++;
            _originAbsByFund[fund] += error;
            _originCountByFund[fund]++;
        }

        public void EndOrigin()
        {
            if (_originCount > 0)
            {
                OriginMae.Add(_originAbs / _originCount);
            }

            var row = new double[_originAbsByFund.Length];
            for (var fund = 0; fund < row.Length; fund++)
            {
                row[fund] = _originCountByFund[fund] == 0 ? 0 : _originAbsByFund[fund] / _originCountByFund[fund];
            }

            OriginMaeByFund.Add(row);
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
            PinballBefore = Count == 0 ? 0 : PinballBefore / Count,
            CoverageBefore = Count == 0 ? 0 : CoveredBefore / (double)Count,
            PinballAfter = Count == 0 ? 0 : PinballAfter / Count,
            CoverageAfter = Count == 0 ? 0 : CoveredAfter / (double)Count,
            IntervalMethod = "residual-quantiles",
            Points = Count,
        };

        private static double IntervalPinball(double actual, Prediction prediction) =>
            0.5 * (
                ScoreMath.Pinball(actual, prediction.Lo, 0.10) +
                ScoreMath.Pinball(actual, prediction.Hi, 0.90));

        private static bool Inside(double actual, Prediction prediction) =>
            actual >= prediction.Lo && actual <= prediction.Hi;
    }
}
