namespace Desk.Forecasting;

public readonly record struct FeatureVector(
    int FundIndex,
    int OriginIndex,
    int TargetIndex,
    int Horizon,
    double UncertainDays,
    double MonthEndSettlements,
    double DividendPays,
    double Lag1,
    double Roll5,
    double Roll21,
    double Label,
    bool HasLabel);

public sealed class IndexedFlow
{
    public required int FundIndex { get; init; }
    public required int ValueIndex { get; init; }
    public required int KnownIndex { get; init; }
    public required CashFlow Flow { get; init; }
}

/// <summary>
/// Flow and calendar indexes used by the walk-forward. Knowledge is a date comparison:
/// a flow is known at an origin when its <see cref="IndexedFlow.KnownIndex"/> is at or before that origin.
/// </summary>
public sealed class BookView
{
    private readonly decimal[][] _balance;
    private readonly decimal[][] _realized;
    private readonly decimal[][] _subscriptions;
    private readonly decimal[][] _redemptions;
    private readonly IndexedFlow[][][] _flowsByFundDay;
    private readonly bool[] _monthEndSettlement;
    private readonly bool[] _dividendPay;

    private BookView(
        SyntheticBook book,
        decimal[][] balance,
        decimal[][] realized,
        decimal[][] subscriptions,
        decimal[][] redemptions,
        IndexedFlow[][][] flowsByFundDay,
        bool[] monthEndSettlement,
        bool[] dividendPay)
    {
        Book = book;
        _balance = balance;
        _realized = realized;
        _subscriptions = subscriptions;
        _redemptions = redemptions;
        _flowsByFundDay = flowsByFundDay;
        _monthEndSettlement = monthEndSettlement;
        _dividendPay = dividendPay;
    }

    public SyntheticBook Book { get; }
    public IReadOnlyList<DateOnly> Days => Book.BusinessDays;
    public int DayCount => Book.BusinessDays.Count;
    public int AsOfIndex => Book.AsOfIndex;
    public IReadOnlyList<Fund> Funds => Book.Funds;

    public static BookView Build(SyntheticBook book)
    {
        var dayCount = book.BusinessDays.Count;
        var fundCount = book.Funds.Count;
        var indexOf = new Dictionary<DateOnly, int>(dayCount);
        for (var i = 0; i < dayCount; i++)
        {
            indexOf[book.BusinessDays[i]] = i;
        }

        var monthEnd = new bool[dayCount];
        var dividend = new bool[dayCount];
        for (var i = 2; i < dayCount; i++)
        {
            var dealing = book.BusinessDays[i - 2];
            monthEnd[i] = UkBusinessCalendar.IsLastBusinessDayOfMonth(dealing);
            dividend[i] = UkBusinessCalendar.IsDividendPayDate(book.BusinessDays[i]);
        }

        var buckets = new List<IndexedFlow>[fundCount][];
        for (var f = 0; f < fundCount; f++)
        {
            buckets[f] = new List<IndexedFlow>[dayCount];
            for (var d = 0; d < dayCount; d++)
            {
                buckets[f][d] = new List<IndexedFlow>();
            }
        }

        var fundIndex = book.Funds.Select((fund, i) => (fund.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var flow in book.Flows)
        {
            if (!indexOf.TryGetValue(flow.ValueDate, out var valueIndex))
            {
                continue;
            }

            var knownIndex = indexOf.TryGetValue(flow.KnownFrom, out var known) ? known : -1;
            buckets[fundIndex[flow.FundId]][valueIndex].Add(new IndexedFlow
            {
                FundIndex = fundIndex[flow.FundId],
                ValueIndex = valueIndex,
                KnownIndex = knownIndex,
                Flow = flow,
            });
        }

        var flat = new IndexedFlow[fundCount][][];
        var realized = new decimal[fundCount][];
        var subs = new decimal[fundCount][];
        var reds = new decimal[fundCount][];
        var balance = new decimal[fundCount][];
        for (var f = 0; f < fundCount; f++)
        {
            flat[f] = new IndexedFlow[dayCount][];
            realized[f] = new decimal[dayCount];
            subs[f] = new decimal[dayCount];
            reds[f] = new decimal[dayCount];
            balance[f] = new decimal[dayCount];
            decimal running = book.Funds[f].OpeningCash;
            for (var d = 0; d < dayCount; d++)
            {
                var list = buckets[f][d];
                flat[f][d] = list.ToArray();
                decimal net = 0;
                decimal sub = 0;
                decimal red = 0;
                foreach (var item in list)
                {
                    net += item.Flow.Amount;
                    if (item.Flow.Type == FlowType.Subscription)
                    {
                        sub += item.Flow.Amount;
                    }
                    else if (item.Flow.Type == FlowType.Redemption)
                    {
                        red += Math.Abs(item.Flow.Amount);
                    }
                }

                realized[f][d] = net;
                subs[f][d] = sub;
                reds[f][d] = red;
                running += net;
                balance[f][d] = running;
            }
        }

        return new BookView(book, balance, realized, subs, reds, flat, monthEnd, dividend);
    }

    public decimal CashAt(int fund, int day) => _balance[fund][day];

    public decimal Realized(int fund, int day) => _realized[fund][day];

    public IReadOnlyList<double> SubscriptionSeries(int fund) => ToDoubles(_subscriptions[fund], AsOfIndex + 1);

    public IReadOnlyList<double> RedemptionSeries(int fund) => ToDoubles(_redemptions[fund], AsOfIndex + 1);

    public IReadOnlyList<double> NetSeries(int fund) => ToDoubles(_realized[fund], AsOfIndex + 1);

    public IReadOnlyList<IndexedFlow> FlowsOn(int fund, int day) => _flowsByFundDay[fund][day];

    public decimal KnownNet(int fund, int day, int origin)
    {
        decimal sum = 0;
        foreach (var flow in _flowsByFundDay[fund][day])
        {
            if (flow.KnownIndex <= origin)
            {
                sum += flow.Flow.Amount;
            }
        }

        return sum;
    }

    public decimal UncertainNet(int fund, int day, int origin)
    {
        decimal sum = 0;
        foreach (var flow in _flowsByFundDay[fund][day])
        {
            if (flow.KnownIndex > origin)
            {
                sum += flow.Flow.Amount;
            }
        }

        return sum;
    }

    public FeatureVector Vector(int fund, int origin, int horizon, bool withLabel)
    {
        var target = origin + horizon;
        double uncertainDays = 0;
        double monthEnds = 0;
        double dividends = 0;
        for (var step = 1; step <= horizon; step++)
        {
            var day = origin + step;
            var dealing = day - 2;
            if (dealing > origin)
            {
                uncertainDays++;
                if (_monthEndSettlement[day])
                {
                    monthEnds++;
                }

                if (Book.Funds[fund].PaysDividends && _dividendPay[day])
                {
                    dividends++;
                }
            }
        }

        double label = 0;
        var hasLabel = withLabel && target <= AsOfIndex;
        if (hasLabel)
        {
            for (var step = 1; step <= horizon; step++)
            {
                label += (double)UncertainNet(fund, origin + step, origin);
            }
        }

        return new FeatureVector(
            fund,
            origin,
            target,
            horizon,
            uncertainDays,
            monthEnds,
            dividends,
            (double)_realized[fund][origin],
            Mean(fund, origin, 5),
            Mean(fund, origin, ModelPipeline.RollWindow),
            label,
            hasLabel);
    }

    public List<FeatureVector> Rows(int fitOrigin, int earliestOrigin, bool labelledOnly)
    {
        var rows = new List<FeatureVector>();
        var start = Math.Max(ModelPipeline.RollWindow, earliestOrigin);
        for (var origin = start; origin < fitOrigin; origin++)
        {
            for (var horizon = 1; horizon <= ModelPipeline.Horizon; horizon++)
            {
                if (origin + horizon > fitOrigin || origin + horizon > AsOfIndex)
                {
                    break;
                }

                for (var fund = 0; fund < Funds.Count; fund++)
                {
                    var row = Vector(fund, origin, horizon, withLabel: true);
                    if (!labelledOnly || row.HasLabel)
                    {
                        rows.Add(row);
                    }
                }
            }
        }

        return rows;
    }

    private double Mean(int fund, int endInclusive, int window)
    {
        decimal sum = 0;
        var start = endInclusive - window + 1;
        for (var i = start; i <= endInclusive; i++)
        {
            sum += _realized[fund][i];
        }

        return (double)(sum / window);
    }

    private static double[] ToDoubles(decimal[] values, int count)
    {
        var output = new double[count];
        for (var i = 0; i < count; i++)
        {
            output[i] = (double)values[i];
        }

        return output;
    }
}
