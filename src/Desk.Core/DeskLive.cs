using Desk.Forecasting;

namespace Desk;

public sealed record Citation
{
    public string Id { get; init; } = "";
    public string Type { get; init; } = "";
    public string ValueDate { get; init; } = "";
    public decimal Amount { get; init; }
    public string Narrative { get; init; } = "";
}

public sealed record DriverShare
{
    public string Name { get; init; } = "";
    public decimal Value { get; init; }
    public decimal Raw { get; init; }
}

public sealed record ExplanationContext
{
    public string FundName { get; init; } = "";
    public string FlagKind { get; init; } = "";
    public string ValueDate { get; init; } = "";
    public string ModelName { get; init; } = "";
    public decimal ClosingP10 { get; init; }
    public decimal ClosingP50 { get; init; }
    public decimal ClosingP90 { get; init; }
    public decimal Buffer { get; init; }
    public decimal IdleThreshold { get; init; }
    public decimal OpeningCash { get; init; }
    public decimal KnownNetOnDate { get; init; }
    public decimal ActionAmount { get; init; }
    public string ActionKind { get; init; } = "";
    public int ShortfallPercent { get; init; }
    public int IntervalPercent { get; init; }
    public int HorizonDays { get; init; }
    public decimal LinearAttribution { get; init; }
    public List<Citation> Citations { get; init; } = new();
    public List<DriverShare> Drivers { get; init; } = new();
}

public sealed record LadderDay
{
    public DateOnly Date { get; init; }
    public int Horizon { get; init; }
    public decimal KnownNet { get; init; }
    public decimal ForecastUncertain { get; init; }
    public decimal ClosingP10 { get; init; }
    public decimal ClosingP50 { get; init; }
    public decimal ClosingP90 { get; init; }
    public int ShortfallPercent { get; init; }
    public string? FlagKind { get; init; }
}

public sealed record FundLadder
{
    public string FundId { get; init; } = "";
    public string FundName { get; init; } = "";
    public string Currency { get; init; } = "";
    public DateOnly AsOf { get; init; }
    public decimal OpeningCash { get; init; }
    public decimal Buffer { get; init; }
    public decimal IdleThreshold { get; init; }
    public string ModelName { get; init; } = "";
    public string ModelVersion { get; init; } = "";
    public List<LadderDay> Days { get; init; } = new();
}

public sealed record FlagDraft
{
    public string Id { get; init; } = "";
    public string FundId { get; init; } = "";
    public string FundName { get; init; } = "";
    public string Kind { get; init; } = "";
    public DateOnly ValueDate { get; init; }
    public string ActionId { get; init; } = "";
    public string ActionKind { get; init; } = "";
    public decimal ActionAmount { get; init; }
    public string Summary { get; init; } = "";
    public ExplanationContext Context { get; init; } = new();
}

public sealed record LockedDay
{
    public string FundId { get; init; } = "";
    public DateOnly Date { get; init; }
    public decimal PredictedP10 { get; init; }
    public decimal PredictedP50 { get; init; }
    public decimal PredictedP90 { get; init; }
    public decimal ActualClosing { get; init; }
}

public sealed record LockedScore
{
    public DateOnly LockedOn { get; init; }
    public int Horizon { get; init; }
    public double Mae { get; init; }
    public double Pinball { get; init; }
    public double Coverage { get; init; }
    public List<LockedDay> Days { get; init; } = new();
}

public sealed class LiveDesk
{
    private LiveDesk(
        BookView view,
        string champion,
        string championVersion,
        IReadOnlyList<FundLadder> ladders,
        IReadOnlyList<FlagDraft> flags,
        LockedScore previousClose,
        LockedScore horizonLock)
    {
        View = view;
        Champion = champion;
        ChampionVersion = championVersion;
        Ladders = ladders;
        Flags = flags;
        PreviousClose = previousClose;
        HorizonLock = horizonLock;
    }

    public BookView View { get; }
    public string Champion { get; }
    public string ChampionVersion { get; }
    public IReadOnlyList<FundLadder> Ladders { get; }
    public IReadOnlyList<FlagDraft> Flags { get; }
    public LockedScore PreviousClose { get; }
    public LockedScore HorizonLock { get; }

    public static LiveDesk Create(
        SyntheticBook book,
        string champion,
        bool serveCalibrated = false,
        int earliestOrigin = 0,
        string? modelVersion = null)
    {
        var view = BookView.Build(book);
        var asOf = view.AsOfIndex;
        var version = string.IsNullOrWhiteSpace(modelVersion) ? ModelCatalog.Version(champion) : modelVersion;
        var ladders = new List<FundLadder>();
        var flags = new List<FlagDraft>();
        using (var model = FitServing(view, champion, asOf, serveCalibrated, earliestOrigin))
        using (var ridge = (RidgeModel)ModelFitter.FitOne(view, "statistical", asOf, earliestOrigin: 0))
        {
            for (var fund = 0; fund < view.Funds.Count; fund++)
            {
                var spec = view.Funds[fund];
                var built = BuildForward(view, model, fund, asOf);
                var days = new List<LadderDay>();
                int? shortfallAt = null;
                int? idleAt = null;
                for (var i = 0; i < built.Count; i++)
                {
                    var day = built[i];
                    if (day.ClosingP10 < spec.Buffer && (shortfallAt is null || day.ClosingP10 < built[shortfallAt.Value].ClosingP10))
                    {
                        shortfallAt = i;
                    }

                    if (day.ClosingP50 > spec.IdleThreshold && (idleAt is null || day.ClosingP50 > built[idleAt.Value].ClosingP50))
                    {
                        idleAt = i;
                    }

                    days.Add(day);
                }

                if (shortfallAt is int s)
                {
                    days[s] = days[s] with { FlagKind = days[s].FlagKind is null ? "shortfall" : days[s].FlagKind };
                }

                if (idleAt is int idle)
                {
                    var existing = days[idle].FlagKind;
                    days[idle] = days[idle] with { FlagKind = existing is null ? "idle" : existing };
                }

                ladders.Add(new FundLadder
                {
                    FundId = spec.Id,
                    FundName = spec.Name,
                    Currency = spec.Currency,
                    AsOf = book.AsOf,
                    OpeningCash = Money(view.CashAt(fund, asOf)),
                    Buffer = spec.Buffer,
                    IdleThreshold = spec.IdleThreshold,
                    ModelName = ModelCatalog.Display(champion),
                    ModelVersion = version,
                    Days = days,
                });

                if (shortfallAt is int shortIndex)
                {
                    flags.Add(MakeFlag(view, ridge, fund, asOf, built[shortIndex], "shortfall", champion));
                }

                if (idleAt is int idleIndex)
                {
                    flags.Add(MakeFlag(view, ridge, fund, asOf, built[idleIndex], "idle", champion));
                }
            }
        }

        return new LiveDesk(
            view,
            champion,
            version,
            ladders,
            flags,
            ScoreLock(view, champion, asOf - 1, 1, serveCalibrated, earliestOrigin),
            ScoreLock(view, champion, asOf - ModelPipeline.Horizon, ModelPipeline.Horizon, serveCalibrated, earliestOrigin));
    }

    private static List<LadderDay> BuildForward(BookView view, ICashModel model, int fund, int origin)
    {
        var days = new List<LadderDay>();
        decimal knownCum = 0;
        double previousPoint = 0;
        var cash = view.CashAt(fund, origin);
        for (var horizon = 1; horizon <= ModelPipeline.Horizon; horizon++)
        {
            var row = view.Vector(fund, origin, horizon, withLabel: false);
            var prediction = model.Predict(row);
            var known = view.KnownNet(fund, origin + horizon, origin);
            knownCum += known;
            var threshold = (double)(view.Funds[fund].Buffer - cash - knownCum);
            var chance = model.ProbabilityBelow(row, threshold);
            days.Add(new LadderDay
            {
                Date = view.Days[origin + horizon],
                Horizon = horizon,
                KnownNet = Money(known),
                ForecastUncertain = Money((decimal)(prediction.Point - previousPoint)),
                ClosingP10 = Money(cash + knownCum + (decimal)prediction.Lo),
                ClosingP50 = Money(cash + knownCum + (decimal)prediction.Point),
                ClosingP90 = Money(cash + knownCum + (decimal)prediction.Hi),
                ShortfallPercent = (int)Math.Clamp(Math.Round(chance * 100, MidpointRounding.AwayFromZero), 0, 100),
            });
            previousPoint = prediction.Point;
        }

        return days;
    }

    private static FlagDraft MakeFlag(BookView view, RidgeModel ridge, int fund, int origin, LadderDay day, string kind, string champion)
    {
        var spec = view.Funds[fund];
        var actionKind = kind == "shortfall" ? "fund" : "sweep";
        var rawAmount = kind == "shortfall"
            ? spec.Buffer - day.ClosingP10
            : day.ClosingP50 - spec.IdleThreshold;
        var amount = RoundThou(Math.Max(1000m, rawAmount));
        var citations = new List<Citation>();
        var flagIndex = view.Days.ToList().IndexOf(day.Date);
        for (var index = origin + 1; index <= flagIndex; index++)
        {
            foreach (var flow in view.FlowsOn(fund, index))
            {
                if (flow.KnownIndex <= origin)
                {
                    citations.Add(new Citation
                    {
                        Id = flow.Flow.Id,
                        Type = flow.Flow.Type.ToString(),
                        ValueDate = flow.Flow.ValueDate.ToString("yyyy-MM-dd"),
                        Amount = Money(flow.Flow.Amount),
                        Narrative = flow.Flow.Narrative,
                    });
                }
            }
        }

        citations = citations
            .OrderByDescending(c => Math.Abs(c.Amount))
            .Take(5)
            .ToList();

        var row = view.Vector(fund, origin, day.Horizon, withLabel: false);
        var drivers = ridge.Contributions(row)
            .Select(item => new DriverShare
            {
                Name = item.Name,
                Value = Money((decimal)item.Contribution),
                Raw = Money((decimal)item.Raw),
            })
            .ToList();
        var attribution = Money(drivers.Sum(d => d.Value));
        var context = new ExplanationContext
        {
            FundName = spec.Name,
            FlagKind = kind,
            ValueDate = day.Date.ToString("yyyy-MM-dd"),
            ModelName = ModelCatalog.Display(champion),
            ClosingP10 = day.ClosingP10,
            ClosingP50 = day.ClosingP50,
            ClosingP90 = day.ClosingP90,
            Buffer = spec.Buffer,
            IdleThreshold = spec.IdleThreshold,
            OpeningCash = Money(view.CashAt(fund, origin)),
            KnownNetOnDate = day.KnownNet,
            ActionAmount = amount,
            ActionKind = actionKind,
            ShortfallPercent = day.ShortfallPercent,
            IntervalPercent = ModelPipeline.IntervalPercent,
            HorizonDays = ModelPipeline.Horizon,
            LinearAttribution = attribution,
            Citations = citations,
            Drivers = drivers,
        };

        // The production model name is the champion, not the attribution model.
        // It is overwritten by the caller via the ladder; set it here from the flag path.
        return new FlagDraft
        {
            Id = $"flg-{spec.Id}-{kind}-{day.Date:yyyyMMdd}",
            FundId = spec.Id,
            FundName = spec.Name,
            Kind = kind,
            ValueDate = day.Date,
            ActionId = $"act-{spec.Id}-{actionKind}-{day.Date:yyyyMMdd}",
            ActionKind = actionKind,
            ActionAmount = amount,
            Summary = kind == "shortfall"
                ? $"{spec.Name} projected cash is below the buffer on {day.Date:yyyy-MM-dd}."
                : $"{spec.Name} projected cash is above the idle threshold on {day.Date:yyyy-MM-dd}.",
            Context = context,
        };
    }

    private static ICashModel FitServing(BookView view, string champion, int origin, bool serveCalibrated, int earliestOrigin)
    {
        var model = ModelFitter.FitOne(view, champion, origin, earliestOrigin);
        model.ServeCalibrated = serveCalibrated;
        return model;
    }

    private static LockedScore ScoreLock(BookView view, string champion, int origin, int horizon, bool serveCalibrated, int earliestOrigin)
    {
        using var model = FitServing(view, champion, origin, serveCalibrated, earliestOrigin);
        var days = new List<LockedDay>();
        double abs = 0;
        double pinball = 0;
        var covered = 0;
        var count = 0;
        for (var fund = 0; fund < view.Funds.Count; fund++)
        {
            decimal knownCum = 0;
            var cash = view.CashAt(fund, origin);
            for (var step = 1; step <= horizon; step++)
            {
                var row = view.Vector(fund, origin, step, withLabel: true);
                var prediction = model.Predict(row);
                knownCum += view.KnownNet(fund, origin + step, origin);
                var p10 = cash + knownCum + (decimal)prediction.Lo;
                var p50 = cash + knownCum + (decimal)prediction.Point;
                var p90 = cash + knownCum + (decimal)prediction.Hi;
                var actual = view.CashAt(fund, origin + step);
                var actualUncertain = row.Label;
                abs += Math.Abs(actualUncertain - prediction.Point);
                pinball += 0.5 * (
                    ScoreMath.Pinball(actualUncertain, prediction.Lo, 0.10) +
                    ScoreMath.Pinball(actualUncertain, prediction.Hi, 0.90));
                if (actualUncertain >= prediction.Lo && actualUncertain <= prediction.Hi)
                {
                    covered++;
                }

                count++;
                days.Add(new LockedDay
                {
                    FundId = view.Funds[fund].Id,
                    Date = view.Days[origin + step],
                    PredictedP10 = Money(p10),
                    PredictedP50 = Money(p50),
                    PredictedP90 = Money(p90),
                    ActualClosing = Money(actual),
                });
            }
        }

        return new LockedScore
        {
            LockedOn = view.Days[origin],
            Horizon = horizon,
            Mae = count == 0 ? 0 : abs / count,
            Pinball = count == 0 ? 0 : pinball / count,
            Coverage = count == 0 ? 0 : covered / (double)count,
            Days = days,
        };
    }

    private static decimal Money(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal Money(double value) => Money((decimal)value);

    private static decimal RoundThou(decimal value) =>
        decimal.Round(value / 1000m, 0, MidpointRounding.AwayFromZero) * 1000m;
}
