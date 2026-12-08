using System.Globalization;
using Desk.Calendar;

namespace Desk.Data;

/// <summary>
/// Seeded generator for about two years of daily flows. Patterns that are planted on purpose:
/// month-end redemptions, quarterly dividend pay dates, and a subscription regime shift on Northwind.
/// A single known equity purchase is sized from Harbour's cash so the forward ladder has one funding case.
/// Nothing here is a client, a custodian, or a market price.
/// </summary>
public static class SyntheticBookGenerator
{
    public const int Seed = 20261206;
    public static readonly DateOnly HistoryStart = new(2024, 12, 2);
    public static readonly DateOnly HistoryEnd = new(2026, 12, 4);
    public static readonly DateOnly RegimeDate = new(2025, 12, 1);

    public static SyntheticBook Generate()
    {
        var calendarEnd = UkBusinessCalendar.AddBusinessDays(HistoryEnd, ModelPipeline.Horizon + 2);
        var days = UkBusinessCalendar.Range(HistoryStart, calendarEnd);
        var indexOf = new Dictionary<DateOnly, int>(days.Count);
        for (var i = 0; i < days.Count; i++)
        {
            indexOf[days[i]] = i;
        }

        var asOfIndex = indexOf[HistoryEnd];
        var specs = Specs();
        var flows = new List<CashFlow>(days.Count * specs.Length * 4);
        var seq = new Dictionary<(string Fund, DateOnly Date, FlowType Type), int>();

        foreach (var spec in specs)
        {
            var rng = new Random(unchecked(Seed * 397 ^ spec.Salt));
            for (var deal = 0; deal <= asOfIndex; deal++)
            {
                var dealDate = days[deal];
                var settle = deal + 2;
                if (settle >= days.Count)
                {
                    continue;
                }

                var shifted = spec.HasRegimeShift && dealDate >= RegimeDate;
                var subMean = shifted ? spec.SubscriptionMeanAfter : spec.SubscriptionMean;
                var monthEnd = UkBusinessCalendar.IsLastBusinessDayOfMonth(dealDate);
                var redMean = monthEnd
                    ? (shifted ? spec.MonthEndRedemptionAfter : spec.MonthEndRedemption)
                    : spec.RedemptionMean;

                Add(flows, seq, spec, FlowType.Subscription, days[settle], dealDate, Positive(rng, subMean, spec.DailyNoise),
                    monthEnd ? "Subscription dealt at month end" : "Daily subscription");
                Add(flows, seq, spec, FlowType.Redemption, days[settle], dealDate, -Positive(rng, redMean, spec.DailyNoise),
                    monthEnd ? "Month-end redemption" : "Daily redemption");

                var sale = Positive(rng, spec.TradeMean, spec.TradeNoise);
                var buy = Positive(rng, spec.TradeMean, spec.TradeNoise);
                Add(flows, seq, spec, FlowType.TradeSettlement, days[settle], dealDate, sale, "Equity sale settlement");
                Add(flows, seq, spec, FlowType.TradeSettlement, days[settle], dealDate, -buy, "Equity purchase settlement");

                if (spec.HasFx)
                {
                    Add(flows, seq, spec, FlowType.Fx, days[settle], dealDate, Signed(rng, 0, spec.FxNoise),
                        "Booked FX conversion");
                    Add(flows, seq, spec, FlowType.Fx, dealDate, dealDate, Signed(rng, 0, spec.FxSlipNoise),
                        "Same-day FX slip");
                }
            }

            if (spec.PaysDividends)
            {
                for (var i = 0; i < days.Count; i++)
                {
                    if (!UkBusinessCalendar.IsDividendPayDate(days[i]))
                    {
                        continue;
                    }

                    var known = i - 2;
                    if (known < 0 || (i > asOfIndex && known > asOfIndex))
                    {
                        continue;
                    }

                    Add(flows, seq, spec, FlowType.Dividend, days[i], days[known],
                        Positive(rng, spec.DividendMean, spec.DividendNoise),
                        "Quarterly dividend receipt");
                }
            }

            for (var i = 0; i < days.Count; i++)
            {
                if (!IsFirstBusinessDayOfMonth(days, i))
                {
                    continue;
                }

                var known = i - 10;
                if (i > asOfIndex && known > asOfIndex)
                {
                    continue;
                }

                var knownDate = known >= 0 ? days[known] : days[0];
                Add(flows, seq, spec, FlowType.Fee, days[i], knownDate,
                    -Positive(rng, spec.FeeMean, spec.FeeNoise),
                    "Management fee");
            }
        }

        var draftFunds = specs.Select(s => s.ToFund(idle: s.IdlePlaceholder, buffer: s.Buffer)).ToArray();
        var harbour = Array.FindIndex(draftFunds, f => f.Id == "harbour");
        var harbourCash = CashAt(draftFunds[harbour], flows, HistoryEnd);
        var breach = 600_000m;
        var purchase = RoundThou(Math.Max(500_000m, harbourCash - draftFunds[harbour].Buffer + breach));
        var settleDate = days[asOfIndex + 1];
        var knownFrom = days[asOfIndex - 1];
        flows.Add(new CashFlow(
            Id: $"{draftFunds[harbour].Code}-TradeSettlement-{settleDate:yyyyMMdd}-seed",
            FundId: draftFunds[harbour].Id,
            Type: FlowType.TradeSettlement,
            ValueDate: settleDate,
            KnownFrom: knownFrom,
            Amount: -purchase,
            Narrative: "Seeded equity purchase, sized from desk cash so the forward ladder has one known funding case"));

        var funds = new Fund[draftFunds.Length];
        for (var i = 0; i < draftFunds.Length; i++)
        {
            var cash = CashAt(draftFunds[i], flows, HistoryEnd);
            var idle = draftFunds[i].Id switch
            {
                "northwind" => RoundThou(cash + 400_000m),
                "meridian" => RoundThou(cash + 4_000_000m),
                _ => draftFunds[i].IdleThreshold,
            };
            funds[i] = draftFunds[i] with { IdleThreshold = idle };
        }

        flows.Sort(static (a, b) =>
        {
            var c = string.CompareOrdinal(a.FundId, b.FundId);
            if (c != 0) return c;
            c = a.ValueDate.CompareTo(b.ValueDate);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Id, b.Id);
            return c;
        });

        var net = flows.Sum(f => f.Amount);
        var fingerprint = string.Create(CultureInfo.InvariantCulture,
            $"{Seed}|{ModelPipeline.Version}|{flows.Count}|{net}|{HistoryEnd:yyyy-MM-dd}");

        return new SyntheticBook
        {
            Seed = Seed,
            PipelineVersion = ModelPipeline.Version,
            HistoryStart = HistoryStart,
            HistoryEnd = HistoryEnd,
            Funds = funds,
            BusinessDays = days,
            Flows = flows,
            AsOfIndex = asOfIndex,
            Fingerprint = fingerprint,
            NetCash = net,
        };
    }

    private static bool IsFirstBusinessDayOfMonth(IReadOnlyList<DateOnly> days, int index)
    {
        if (index == 0)
        {
            return true;
        }

        return days[index].Month != days[index - 1].Month;
    }

    private static decimal CashAt(Fund fund, IEnumerable<CashFlow> flows, DateOnly asOf)
    {
        var total = fund.OpeningCash;
        foreach (var flow in flows)
        {
            if (flow.FundId == fund.Id && flow.ValueDate <= asOf)
            {
                total += flow.Amount;
            }
        }

        return total;
    }

    private static void Add(
        List<CashFlow> flows,
        Dictionary<(string Fund, DateOnly Date, FlowType Type), int> seq,
        FundSpec spec,
        FlowType type,
        DateOnly valueDate,
        DateOnly knownFrom,
        decimal amount,
        string narrative)
    {
        var key = (spec.Id, valueDate, type);
        seq.TryGetValue(key, out var n);
        n++;
        seq[key] = n;
        flows.Add(new CashFlow(
            Id: $"{spec.Code}-{type}-{valueDate:yyyyMMdd}-{n}",
            FundId: spec.Id,
            Type: type,
            ValueDate: valueDate,
            KnownFrom: knownFrom,
            Amount: decimal.Round(amount, 2, MidpointRounding.AwayFromZero),
            Narrative: narrative));
    }

    private static decimal Positive(Random rng, double mean, double sigma)
    {
        var value = Math.Max(0, mean + sigma * Gauss(rng));
        return (decimal)value;
    }

    private static decimal Signed(Random rng, double mean, double sigma) =>
        (decimal)(mean + sigma * Gauss(rng));

    private static double Gauss(Random rng)
    {
        var u1 = 1.0 - rng.NextDouble();
        var u2 = 1.0 - rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    private static decimal RoundThou(decimal value) =>
        decimal.Round(value / 1000m, 0, MidpointRounding.AwayFromZero) * 1000m;

    private static FundSpec[] Specs() =>
    [
        new(
            Id: "northwind",
            Code: "NW",
            Name: "Northwind UK Equity",
            Opening: 4_200_000m,
            Buffer: 1_500_000m,
            IdlePlaceholder: 100_000_000m,
            PaysDividends: true,
            HasRegimeShift: true,
            HasFx: false,
            SubscriptionMean: 105_000,
            SubscriptionMeanAfter: 230_000,
            RedemptionMean: 72_000,
            MonthEndRedemption: 620_000,
            MonthEndRedemptionAfter: 860_000,
            DailyNoise: 12_000,
            TradeMean: 70_000,
            TradeNoise: 22_000,
            DividendMean: 480_000,
            DividendNoise: 25_000,
            FeeMean: 24_000,
            FeeNoise: 1_000,
            FxNoise: 0,
            FxSlipNoise: 0,
            Salt: 11),
        new(
            Id: "harbour",
            Code: "HB",
            Name: "Harbour Sterling Bond",
            Opening: 3_800_000m,
            Buffer: 2_200_000m,
            IdlePlaceholder: 8_000_000m,
            PaysDividends: false,
            HasRegimeShift: false,
            HasFx: false,
            SubscriptionMean: 95_000,
            SubscriptionMeanAfter: 95_000,
            RedemptionMean: 68_000,
            MonthEndRedemption: 540_000,
            MonthEndRedemptionAfter: 540_000,
            DailyNoise: 10_000,
            TradeMean: 55_000,
            TradeNoise: 18_000,
            DividendMean: 0,
            DividendNoise: 0,
            FeeMean: 18_000,
            FeeNoise: 700,
            FxNoise: 0,
            FxSlipNoise: 0,
            Salt: 22),
        new(
            Id: "meridian",
            Code: "MD",
            Name: "Meridian Global Equity",
            Opening: 4_000_000m,
            Buffer: 1_200_000m,
            IdlePlaceholder: 100_000_000m,
            PaysDividends: true,
            HasRegimeShift: false,
            HasFx: true,
            SubscriptionMean: 100_000,
            SubscriptionMeanAfter: 100_000,
            RedemptionMean: 74_000,
            MonthEndRedemption: 560_000,
            MonthEndRedemptionAfter: 560_000,
            DailyNoise: 11_000,
            TradeMean: 60_000,
            TradeNoise: 20_000,
            DividendMean: 360_000,
            DividendNoise: 20_000,
            FeeMean: 20_000,
            FeeNoise: 800,
            FxNoise: 45_000,
            FxSlipNoise: 18_000,
            Salt: 33),
    ];

    private sealed record FundSpec(
        string Id,
        string Code,
        string Name,
        decimal Opening,
        decimal Buffer,
        decimal IdlePlaceholder,
        bool PaysDividends,
        bool HasRegimeShift,
        bool HasFx,
        double SubscriptionMean,
        double SubscriptionMeanAfter,
        double RedemptionMean,
        double MonthEndRedemption,
        double MonthEndRedemptionAfter,
        double DailyNoise,
        double TradeMean,
        double TradeNoise,
        double DividendMean,
        double DividendNoise,
        double FeeMean,
        double FeeNoise,
        double FxNoise,
        double FxSlipNoise,
        int Salt)
    {
        public Fund ToFund(decimal idle, decimal buffer) => new(
            Id, Code, Name, "GBP", Opening, buffer, idle, PaysDividends);
    }
}
