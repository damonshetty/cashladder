namespace Desk.Forecasting;

public sealed record ModelScore
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Version { get; init; } = "";
    public double Mae { get; init; }
    public double Pinball { get; init; }
    public double PinballAtMedian { get; init; }
    public double Coverage { get; init; }
    public double PinballBefore { get; init; }
    public double CoverageBefore { get; init; }
    public double PinballAfter { get; init; }
    public double CoverageAfter { get; init; }
    public string IntervalMethod { get; init; } = "residual-quantiles";
    public int Points { get; init; }
}

public sealed record IntervalComparison
{
    public string Model { get; init; } = "";
    public double PinballBefore { get; init; }
    public double CoverageBefore { get; init; }
    public double PinballAfter { get; init; }
    public double CoverageAfter { get; init; }
    public bool MarginMet { get; init; }
    public bool SignedOff { get; init; }
    public string Outcome { get; init; } = "";
    public string Reason { get; init; } = "";
}

public sealed record ExampleSignOff
{
    public string Model { get; init; } = "";
    public string Version { get; init; } = "";
    public string Label { get; init; } = "";
    public bool IsLiveApproval { get; init; }
}

public sealed record HorizonScore
{
    public int Horizon { get; init; }
    public double Mae { get; init; }
    public int Points { get; init; }
}

public sealed record FundScore
{
    public string FundId { get; init; } = "";
    public double Mae { get; init; }
    public int Points { get; init; }
}

public sealed record PromotionRecord
{
    public string Challenger { get; init; } = "";
    public string Against { get; init; } = "";
    public double ChallengerMae { get; init; }
    public double IncumbentMae { get; init; }
    public double MaeImprovement { get; init; }
    public bool MarginMet { get; init; }
    public bool SignedOff { get; init; }
    public string Outcome { get; init; } = "";
    public string Reason { get; init; } = "";
}

public sealed record FundDrift
{
    public string FundId { get; init; } = "";
    public double PsiNet { get; init; }
    public double PsiSubscriptions { get; init; }
    public double PsiRedemptions { get; init; }
}

public sealed record OriginError
{
    public int Origin { get; init; }
    public List<double> MaeByFund { get; init; } = new();
}

public sealed record FundSeriesPoint
{
    public string FundId { get; init; } = "";
    public double PsiNet { get; init; }
    public double PsiSubscriptions { get; init; }
    public double PsiRedemptions { get; init; }
    public double? RollingMae { get; init; }
    public string Band { get; init; } = "";
}

public sealed record DriftSeriesPoint
{
    public DateOnly Date { get; init; }
    public int DayIndex { get; init; }
    public List<FundSeriesPoint> Funds { get; init; } = new();
}

public sealed record BandMembership
{
    public string FundId { get; init; } = "";
    public string FundName { get; init; } = "";
    public string Flow { get; init; } = "";
    public double Psi { get; init; }
}

public sealed record DriftReport
{
    public double MaxPsi { get; init; }
    public double PsiNet { get; init; }
    public double PsiSubscriptions { get; init; }
    public double PsiRedemptions { get; init; }
    public string PsiBand { get; init; } = "";
    public double RollingMae { get; init; }
    public double RollingRatio { get; init; }
    public bool RetrainRecommended { get; init; }
    public string Reason { get; init; } = "";
    public List<FundDrift> ByFund { get; init; } = new();
    public List<OriginError> Origins { get; init; } = new();
}

public sealed record BacktestReport
{
    public string Fingerprint { get; init; } = "";
    public string PipelineVersion { get; init; } = "";
    public int Seed { get; init; }
    public int OriginsScored { get; init; }
    public int PointsScored { get; init; }
    public int RefitStride { get; init; }
    public string PrimaryMetric { get; init; } = "";
    public double NominalCoverage { get; init; }
    public double MaeMargin { get; init; }
    public double MinCoverage { get; init; }
    public string Champion { get; init; } = "";
    public string ChampionVersion { get; init; } = "";
    public string ProductionPin { get; init; } = "";
    public string ProductionPinVersion { get; init; } = "";
    public ExampleSignOff ExampleSignOff { get; init; } = new();
    public List<ModelScore> Models { get; init; } = new();
    public List<IntervalComparison> Intervals { get; init; } = new();
    public List<HorizonScore> ChampionByHorizon { get; init; } = new();
    public List<FundScore> ChampionByFund { get; init; } = new();
    public List<PromotionRecord> Promotions { get; init; } = new();
    public DriftReport Drift { get; init; } = new();
}

public static class ModelCatalog
{
    public static string Display(string name) => name switch
    {
        "naive" => "Naive horizon mean",
        "statistical" => "Ridge calendar",
        "fasttree" => "ML.NET FastTree",
        _ => name,
    };

    public static string Version(string name) => name switch
    {
        "naive" => "naive-1.0.0",
        "statistical" => "statistical-1.0.0",
        "fasttree" => "fasttree-1.0.0",
        _ => name + "-0.0.0",
    };

    public static readonly string[] BakeOffOrder = ["naive", "statistical", "fasttree"];

    public static string Definition(string name) => name switch
    {
        "naive" =>
            "naive-1.0.0\nMean of the same horizon on the fit window. No covariates. Residual quantile interval, with split conformal scored beside it and not served unless it clears the margin and a person signs.",
        "statistical" =>
            "statistical-1.0.0\nRidge regression. Features: fund, horizon, uncertain days, month-end settlements, dividend pay dates, lag 1, roll 5, roll 21. Residual quantile interval, with split conformal scored beside it.",
        "fasttree" =>
            "fasttree-1.0.0\nML.NET FastTree regression on the same features as the ridge model. Residual quantile interval, with split conformal scored beside it.",
        _ => name,
    };
}
