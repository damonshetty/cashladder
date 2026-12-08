using System.Text.Json;
using Desk;
using Desk.Data;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Reporting;

namespace Desk.Tests;

public class EvalGateTests
{
    [Fact]
    public void Backtest_champion_stays_inside_tolerance_and_live_explanations_are_grounded()
    {
        var book = SyntheticBookGenerator.Generate();
        var report = WalkForwardBacktest.Run(book);
        var baselinePath = Path.Combine(RuleTests.RepoRoot(), "baselines", "champion-metrics.json");
        Assert.True(File.Exists(baselinePath), "The champion baseline has not been generated.");
        var baseline = JsonSerializer.Deserialize<ChampionBaseline>(File.ReadAllText(baselinePath), JsonDefaults.Options);
        Assert.NotNull(baseline);
        var failures = RegressionGate.Evaluate(report, book, baseline!);
        Assert.True(failures.Count == 0, string.Join("; ", failures));

        Assert.Equal("naive", report.ProductionPin);
        Assert.Contains("Not a live approval", report.ExampleSignOff.Label);
        Assert.False(report.ExampleSignOff.IsLiveApproval);
        Assert.Contains(report.Promotions, promotion => promotion.Outcome == "pending_signoff" && !promotion.SignedOff);
        Assert.Contains(report.Promotions, promotion => promotion.Outcome == "rejected_margin");
        Assert.DoesNotContain(report.Promotions, promotion => promotion.Outcome == "promoted");
        Assert.All(report.Intervals, interval => Assert.False(interval.SignedOff));
        Assert.All(report.Models, model =>
        {
            Assert.True(model.PinballBefore > 0);
            Assert.True(model.PinballAfter > 0);
            Assert.InRange(model.CoverageBefore, 0, 1);
            Assert.InRange(model.CoverageAfter, 0, 1);
        });
        var champion = report.Models.Single(model => model.Name == report.Champion);
        Assert.True(champion.Coverage >= PromotionRule.MinCoverage);
        Assert.True(champion.Mae > 0);

        var live = LiveDesk.Create(book, report.Champion);
        Assert.Equal(ModelPipeline.Horizon, live.Ladders[0].Days.Count);
        var shortfall = Assert.Single(live.Flags, flag => flag.Kind == "shortfall");
        Assert.Equal("harbour", shortfall.FundId);
        Assert.Contains(shortfall.Context.Citations, citation => citation.Amount < 0);
        Assert.Contains(live.Flags, flag => flag.Kind == "idle" && flag.FundId == "northwind");
        foreach (var flag in live.Flags)
        {
            foreach (var citation in flag.Context.Citations)
            {
                Assert.Contains(book.Flows, flow => flow.Id == citation.Id);
            }

            var explanation = TemplateExplainer.Explain(flag.Context);
            Assert.True(GroundingChecker.IsGrounded(explanation, flag.Context, out var offender), offender);
        }
    }
}
