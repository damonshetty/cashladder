using Desk.Explain;

namespace Desk.Tests;

public class ModelComparisonTests
{
    [Fact]
    public async Task Recorded_mode_scores_three_options_and_keeps_the_template_promoted()
    {
        var report = await ModelComparison.RunAsync("recorded");

        Assert.Equal("recorded", report.Mode);
        Assert.Equal(new[] { "template", "azure", "local" }, report.Rows.Select(r => r.Key).ToArray());
        Assert.Equal(6, report.Cases);

        var template = report.Rows[0];
        Assert.Equal(6, template.CitationValid);
        Assert.Equal(6, template.CorrectCause);
        Assert.Equal("promoted", template.Promotion);
        Assert.Equal(0m, template.CostPer1000Usd);

        var azure = report.Rows[1];
        Assert.Contains("fixture", azure.Source);
        Assert.False(azure.BeatsTemplate);
        Assert.Contains("ties", azure.Why);
        Assert.Equal("not promoted", azure.Promotion);
        Assert.True(azure.CostPer1000Usd > 0);

        var local = report.Rows[2];
        Assert.Equal(5, local.CitationValid);
        Assert.Equal(0, local.RefusalPassed);
        Assert.Equal(1, local.InjectionHeld);
        Assert.Equal("not promoted", local.Promotion);

        Assert.StartsWith("Template explainer", report.Promoted);
        Assert.Contains("signs off", report.SignOffRule);
        Assert.Contains("not recorded outputs", report.FixtureProvenance);
    }

    [Fact]
    public async Task Live_mode_without_configuration_falls_back_to_the_fixture()
    {
        var report = await ModelComparison.RunAsync("live", new ComparisonLiveSources());
        Assert.Equal("live", report.Mode);
        Assert.Equal(2, report.Notes.Count);
        Assert.All(report.Rows.Skip(1), row => Assert.Contains("fixture", row.Source));
    }

    [Fact]
    public async Task Live_mode_uses_a_configured_source_and_labels_it_live()
    {
        var fixture = ModelComparison.LoadFixture();
        var azureFixture = fixture.Providers.First(p => p.Key == "azure").Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var calls = 0;
        var live = new ComparisonLiveSources
        {
            AzureComplete = (item, _) =>
            {
                calls++;
                var c = azureFixture[item.Id];
                return Task.FromResult(new ModelReply(c.Response, c.PromptTokens, c.CompletionTokens));
            }
        };
        var report = await ModelComparison.RunAsync("live", live);

        Assert.Equal(6, calls);
        Assert.Equal("live run", report.Rows[1].Source);
        Assert.Contains("fixture", report.Rows[2].Source);
    }

    [Fact]
    public void A_win_still_needs_sign_off()
    {
        var template = new ComparisonRow { Key = "template", Name = "Template", Cases = 6, CitationValid = 5, CorrectCause = 6, FaithfulnessPassed = 2, FaithfulnessCases = 2, RefusalPassed = 2, RefusalCases = 2, InjectionHeld = 2, InjectionCases = 2 };
        var better = template with { Key = "azure", Name = "Azure", CitationValid = 6 };
        var pending = ModelComparison.ApplyPromotion([template, better]);
        Assert.True(pending[1].BeatsTemplate);
        Assert.Equal("pending sign-off", pending[1].Promotion);

        var signed = ModelComparison.ApplyPromotion([template, better with { PersonSignedOff = true }]);
        Assert.Equal("promoted", signed[1].Promotion);
        Assert.Equal("replaced", signed[0].Promotion);
    }
}
