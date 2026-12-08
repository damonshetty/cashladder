namespace Desk;

/// <summary>
/// Placeholder display name. This is the only place the product name is defined.
/// Rename the desk by editing <see cref="Name"/>; the API and the dashboard read it from here.
/// </summary>
public static class ProductInfo
{
    public const string Name = "CashLadder";

    public const string Tagline = "Fund-operations cash forecast for a fictional dealing desk";

    public const string Disclaimer =
        "Synthetic data. Personal portfolio project. Not a real treasury system.";
}

/// <summary>
/// Forecast pipeline identity. Bump <see cref="Version"/> when the backtest definition changes
/// so a cached report cannot be served for a different pipeline.
/// </summary>
public static class ModelPipeline
{
    public const string Version = "2";
    public const int Horizon = 10;
    public const int MinOrigin = 126;
    public const int RollWindow = 21;
    public const int RefitStride = 10;
    public const int CalibrationOrigins = 36;
    public const double NominalCoverage = 0.80;
    public const int IntervalPercent = 80;
    public const int ReferenceDays = 252;
    public const int RecentDays = 60;
    public const int RollingOrigins = 20;
}
