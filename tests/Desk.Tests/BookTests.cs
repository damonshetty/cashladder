using Desk;
using Desk.Calendar;
using Desk.Data;
using Desk.Forecasting;

namespace Desk.Tests;

public class BookTests
{
    [Fact]
    public void Calendar_skips_weekends_and_bank_holidays()
    {
        Assert.False(UkBusinessCalendar.IsBusinessDay(new DateOnly(2025, 12, 25)));
        Assert.False(UkBusinessCalendar.IsBusinessDay(new DateOnly(2025, 12, 27)));
        Assert.Equal(new DateOnly(2025, 12, 29), UkBusinessCalendar.AddBusinessDays(new DateOnly(2025, 12, 24), 1));
        Assert.True(UkBusinessCalendar.IsDividendPayDate(new DateOnly(2026, 12, 15)));
        Assert.False(UkBusinessCalendar.IsDividendPayDate(new DateOnly(2026, 1, 15)));
    }

    [Fact]
    public void Generator_is_deterministic_and_plants_the_patterns()
    {
        var first = SyntheticBookGenerator.Generate();
        var second = SyntheticBookGenerator.Generate();
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(3, first.Funds.Count);
        Assert.InRange(first.BusinessDays.Count, 480, 560);
        Assert.True(first.Flows.Count > 2000);

        var northwind = first.Flows.Where(f => f.FundId == "northwind").ToList();
        var monthEnd = northwind.Where(f => f.Type == FlowType.Redemption && f.Narrative.Contains("Month-end", StringComparison.Ordinal)).Select(f => Math.Abs(f.Amount)).Average();
        var ordinary = northwind.Where(f => f.Type == FlowType.Redemption && f.Narrative.Contains("Daily", StringComparison.Ordinal)).Select(f => Math.Abs(f.Amount)).Average();
        Assert.True(monthEnd > ordinary * 2, $"month-end {monthEnd} vs daily {ordinary}");

        Assert.DoesNotContain(northwind, f => f.Type == FlowType.Dividend && f.ValueDate.Month == 1);
        Assert.Contains(northwind, f => f.Type == FlowType.Dividend && f.ValueDate.Month == 6);
        Assert.DoesNotContain(first.Flows, f => f.FundId == "harbour" && f.Type == FlowType.Dividend);

        var before = northwind.Where(f => f.Type == FlowType.Subscription && f.KnownFrom < SyntheticBookGenerator.RegimeDate).Select(f => f.Amount).Average();
        var after = northwind.Where(f => f.Type == FlowType.Subscription && f.KnownFrom >= SyntheticBookGenerator.RegimeDate).Select(f => f.Amount).Average();
        Assert.True(after > before * 1.5m, $"regime {after} vs {before}");

        var harbourBefore = first.Flows.Where(f => f.FundId == "harbour" && f.Type == FlowType.Subscription && f.KnownFrom < SyntheticBookGenerator.RegimeDate).Select(f => f.Amount).Average();
        var harbourAfter = first.Flows.Where(f => f.FundId == "harbour" && f.Type == FlowType.Subscription && f.KnownFrom >= SyntheticBookGenerator.RegimeDate).Select(f => f.Amount).Average();
        Assert.True(Math.Abs(harbourAfter - harbourBefore) < harbourBefore * 0.25m);
    }

    [Fact]
    public void Knowledge_split_does_not_leak_future_flows()
    {
        var view = BookView.Build(SyntheticBookGenerator.Generate());
        var origin = 180;
        for (var fund = 0; fund < view.Funds.Count; fund++)
        {
            for (var day = origin + 1; day <= origin + ModelPipeline.Horizon; day++)
            {
                decimal known = 0;
                decimal uncertain = 0;
                decimal all = 0;
                foreach (var flow in view.FlowsOn(fund, day))
                {
                    all += flow.Flow.Amount;
                    if (flow.KnownIndex <= origin)
                    {
                        known += flow.Flow.Amount;
                        Assert.True(flow.Flow.KnownFrom <= view.Days[origin]);
                    }
                    else
                    {
                        uncertain += flow.Flow.Amount;
                        Assert.True(flow.Flow.KnownFrom > view.Days[origin]);
                    }
                }

                Assert.Equal(all, known + uncertain);
                Assert.Equal(known, view.KnownNet(fund, day, origin));
                Assert.Equal(uncertain, view.UncertainNet(fund, day, origin));
            }
        }

        var rows = view.Rows(220, earliestOrigin: 0, labelledOnly: true);
        Assert.All(rows, row => Assert.True(row.TargetIndex <= 220 && row.HasLabel));
    }

    [Fact]
    public void Regime_shift_moves_northwind_subscriptions_more_than_harbour()
    {
        var view = BookView.Build(SyntheticBookGenerator.Generate());
        var north = SplitPsi(view, fund: 0);
        var harbour = SplitPsi(view, fund: 1);
        Assert.True(north > harbour, $"northwind PSI {north} vs harbour {harbour}");
        Assert.True(north > DriftMonitor.PsiRetrain, $"expected a retrain-band PSI, got {north}");
    }

    private static double SplitPsi(BookView view, int fund)
    {
        var series = view.SubscriptionSeries(fund);
        var reference = series.Take(ModelPipeline.ReferenceDays).ToArray();
        var recent = series.TakeLast(ModelPipeline.RecentDays).ToArray();
        return DriftMonitor.Psi(reference, recent);
    }
}
