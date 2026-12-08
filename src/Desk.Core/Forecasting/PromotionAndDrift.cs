namespace Desk.Forecasting;

public static class PromotionRule
{
    public const double MaeMargin = 0.05;
    public const double PinballSlack = 0.02;
    public const double MinCoverage = 0.70;

    public static PromotionRecord Decide(ModelScore incumbent, ModelScore challenger, bool signedOff)
    {
        var improvement = incumbent.Mae <= 0
            ? 0
            : (incumbent.Mae - challenger.Mae) / incumbent.Mae;
        var maeOk = challenger.Mae <= incumbent.Mae * (1.0 - MaeMargin);
        var coverOk = challenger.Coverage >= MinCoverage;
        var pinballOk = challenger.Pinball <= incumbent.Pinball * (1.0 + PinballSlack);
        var marginMet = maeOk && coverOk && pinballOk;

        string outcome;
        string reason;
        if (!marginMet)
        {
            outcome = "rejected_margin";
            reason = maeOk
                ? coverOk
                    ? "Pinball loss is not within the slack of the incumbent, so the challenger is not promoted."
                    : "Interval coverage is below the minimum, so the challenger is not promoted."
                : "MAE does not beat the incumbent by the required margin, so the challenger is not promoted.";
        }
        else if (!signedOff)
        {
            outcome = "pending_signoff";
            reason = "The metrics clear the margin. A person still has to sign off before this model can serve.";
        }
        else
        {
            outcome = "promoted";
            reason = "The challenger beat the incumbent by the margin and a person signed off.";
        }

        return new PromotionRecord
        {
            Challenger = challenger.Name,
            Against = incumbent.Name,
            ChallengerMae = challenger.Mae,
            IncumbentMae = incumbent.Mae,
            MaeImprovement = improvement,
            MarginMet = marginMet,
            SignedOff = signedOff && marginMet,
            Outcome = outcome,
            Reason = reason,
        };
    }
}

public static class DriftMonitor
{
    public const double PsiWatch = 0.10;
    public const double PsiRetrain = 0.25;
    public const double RollingRatioRetrain = 1.35;

    public static double Psi(IReadOnlyList<double> reference, IReadOnlyList<double> recent, int bins = 10)
    {
        if (reference.Count < bins || recent.Count == 0)
        {
            return 0;
        }

        var sorted = reference.OrderBy(x => x).ToArray();
        var edges = new double[bins + 1];
        edges[0] = double.NegativeInfinity;
        for (var i = 1; i < bins; i++)
        {
            var rank = (int)Math.Round((sorted.Length - 1) * (i / (double)bins), MidpointRounding.AwayFromZero);
            edges[i] = sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
        }

        edges[bins] = double.PositiveInfinity;
        for (var i = 1; i < bins; i++)
        {
            if (edges[i] <= edges[i - 1])
            {
                edges[i] = edges[i - 1] + 1e-9;
            }
        }

        const double floor = 0.0001;
        double psi = 0;
        for (var bin = 0; bin < bins; bin++)
        {
            var expected = Math.Max(Share(reference, edges[bin], edges[bin + 1]), floor);
            var actual = Math.Max(Share(recent, edges[bin], edges[bin + 1]), floor);
            psi += (actual - expected) * Math.Log(actual / expected);
        }

        return psi;
    }

    public static DriftReport Evaluate(BookView view, IReadOnlyList<double> championOriginMae, double championMae)
    {
        var byFund = new List<FundDrift>();
        double maxPsi = 0;
        double maxSub = 0;
        double maxRed = 0;
        double maxNet = 0;
        foreach (var (fund, index) in view.Funds.Select((f, i) => (f, i)))
        {
            var net = Split(view.NetSeries(index));
            var sub = Split(view.SubscriptionSeries(index));
            var red = Split(view.RedemptionSeries(index));
            var psiNet = Psi(net.Reference, net.Recent);
            var psiSub = Psi(sub.Reference, sub.Recent);
            var psiRed = Psi(red.Reference, red.Recent);
            var psi = Math.Max(psiNet, Math.Max(psiSub, psiRed));
            maxPsi = Math.Max(maxPsi, psi);
            maxSub = Math.Max(maxSub, psiSub);
            maxRed = Math.Max(maxRed, psiRed);
            maxNet = Math.Max(maxNet, psiNet);
            byFund.Add(new FundDrift
            {
                FundId = fund.Id,
                PsiNet = psiNet,
                PsiSubscriptions = psiSub,
                PsiRedemptions = psiRed,
            });
        }

        var rollingCount = Math.Min(ModelPipeline.RollingOrigins, championOriginMae.Count);
        var rolling = rollingCount == 0
            ? championMae
            : championOriginMae.TakeLast(rollingCount).Average();
        var ratio = championMae <= 0 ? 1 : rolling / championMae;
        var psiBand = maxPsi >= PsiRetrain ? "retrain" : maxPsi >= PsiWatch ? "watch" : "stable";
        var retrain = maxPsi >= PsiRetrain || ratio >= RollingRatioRetrain;
        var reason = retrain
            ? maxPsi >= PsiRetrain
                ? "Population stability on recent inputs is in the retrain band."
                : "Rolling absolute error is well above the walk-forward error."
            : "Inputs and rolling error are inside the watch limits.";

        return new DriftReport
        {
            MaxPsi = maxPsi,
            PsiNet = maxNet,
            PsiSubscriptions = maxSub,
            PsiRedemptions = maxRed,
            PsiBand = psiBand,
            RollingMae = rolling,
            RollingRatio = ratio,
            RetrainRecommended = retrain,
            Reason = reason,
            ByFund = byFund,
        };
    }

    private static (double[] Reference, double[] Recent) Split(IReadOnlyList<double> series)
    {
        var referenceLength = Math.Min(ModelPipeline.ReferenceDays, series.Count);
        var recentLength = Math.Min(ModelPipeline.RecentDays, series.Count);
        return (
            series.Take(referenceLength).ToArray(),
            series.Skip(Math.Max(0, series.Count - recentLength)).ToArray());
    }

    private static double Share(IReadOnlyList<double> values, double low, double high)
    {
        var count = 0;
        foreach (var value in values)
        {
            if (value >= low && value < high)
            {
                count++;
            }
        }

        return count / (double)values.Count;
    }
}

public static class IntervalCalibrationRule
{
    public const double CoverageGapMargin = 0.03;
    public const double PinballSlack = 0.02;

    public static IntervalComparison Decide(
        string model,
        double pinballBefore,
        double coverageBefore,
        double pinballAfter,
        double coverageAfter)
    {
        var gapBefore = Math.Abs(coverageBefore - ModelPipeline.NominalCoverage);
        var gapAfter = Math.Abs(coverageAfter - ModelPipeline.NominalCoverage);
        var coverageCloser = gapBefore - gapAfter >= CoverageGapMargin;
        var pinballOk = pinballAfter <= pinballBefore * (1.0 + PinballSlack);
        var floorOk = coverageAfter >= PromotionRule.MinCoverage;
        var marginMet = coverageCloser && pinballOk && floorOk;
        string outcome;
        string reason;
        if (!marginMet)
        {
            outcome = "rejected_margin";
            reason = coverageCloser
                ? pinballOk
                    ? "Calibrated coverage is under the 70% floor, so the adjustment is not used."
                    : "Pinball loss is more than 2% worse, so the wider band is not used."
                : "Coverage does not move at least 3 points closer to the 80% band, so the adjustment is not used.";
        }
        else
        {
            outcome = "pending_signoff";
            reason = "The calibrated band is closer to 80% and pinball stays within 2%. A person still has to sign off before it is served.";
        }

        return new IntervalComparison
        {
            Model = model,
            PinballBefore = pinballBefore,
            CoverageBefore = coverageBefore,
            PinballAfter = pinballAfter,
            CoverageAfter = coverageAfter,
            MarginMet = marginMet,
            SignedOff = false,
            Outcome = outcome,
            Reason = reason,
        };
    }
}

public static class ScoreMath
{
    /// <summary>
/// Finite-sample split-conformal quantile. For n scores and miscoverage alpha,
/// the rank is ceil((n+1)(1-alpha)), counted from the smallest score.
/// That is the value added to both ends of a base interval in conformalised quantile regression.
/// </summary>
public static double SplitConformalQuantile(IReadOnlyList<double> scores, double alpha)
{
    if (scores.Count == 0)
    {
        return 0;
    }

    var sorted = scores.OrderBy(value => value).ToArray();
    var rank = (int)Math.Ceiling((sorted.Length + 1) * (1.0 - alpha));
    if (rank < 1)
    {
        rank = 1;
    }

    if (rank > sorted.Length)
    {
        return sorted[^1];
    }

    return sorted[rank - 1];
}

public static double Pinball(double actual, double quantile, double tau)
    {
        var gap = actual - quantile;
        return gap >= 0 ? tau * gap : (tau - 1) * gap;
    }

    public static double Quantile(IReadOnlyList<double> values, double q)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var position = (sorted.Length - 1) * q;
        var index = (int)Math.Floor(position);
        var fraction = position - index;
        if (index >= sorted.Length - 1)
        {
            return sorted[^1];
        }

        return sorted[index] * (1 - fraction) + sorted[index + 1] * fraction;
    }
}
