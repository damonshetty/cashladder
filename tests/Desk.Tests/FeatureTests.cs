using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Desk.Api;
using Desk.Data;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Governance;
using Desk.Reporting;

namespace Desk.Tests;

public class FeatureTests
{
    [Fact]
    public void Drift_series_shows_the_planted_regime_and_matches_the_snapshot()
    {
        var view = BookView.Build(SyntheticBookGenerator.Generate());
        var series = DriftMonitor.Trace(view, null);
        Assert.True(series.Count > 5);
        var drift = DriftMonitor.Evaluate(view, [], 1);
        var last = series[^1];
        foreach (var fund in drift.ByFund)
        {
            var point = last.Funds.Single(item => item.FundId == fund.FundId);
            Assert.Equal(fund.PsiNet, point.PsiNet, 6);
            Assert.Equal(fund.PsiSubscriptions, point.PsiSubscriptions, 6);
            Assert.Equal(fund.PsiRedemptions, point.PsiRedemptions, 6);
            Assert.Null(point.RollingMae);
        }

        var band = DriftMonitor.RetrainBand(view, last);
        Assert.Contains(band, hit => hit.FundId == "northwind" && hit.Flow == "subscriptions" && hit.Psi >= DriftMonitor.PsiRetrain);
        var northEnd = last.Funds.Single(fund => fund.FundId == "northwind").PsiSubscriptions;
        var northStart = series[0].Funds.Single(fund => fund.FundId == "northwind").PsiSubscriptions;
        Assert.True(northEnd > northStart, $"end {northEnd} start {northStart}");

        var origins = Enumerable.Range(0, 30)
            .Select(index => new OriginError { Origin = index, MaeByFund = [100d + index, 50d, 70d] })
            .ToList();
        var traced = DriftMonitor.Trace(view, origins);
        var rolling = traced[^1].Funds[0].RollingMae;
        Assert.NotNull(rolling);
        Assert.Equal(Enumerable.Range(10, 20).Average(index => 100d + index), rolling!.Value, 6);
    }

    [Fact]
    public void Refit_replaces_the_pin_only_when_the_margin_was_signed_off()
    {
        var rejected = new PromotionRecord { Outcome = "rejected_margin", MarginMet = false, SignedOff = false };
        var held = RefitPin.Resolve("naive", "naive-1.0.0", "fasttree", rejected);
        Assert.False(held.Replaced);
        Assert.Equal("naive", held.Pin);
        Assert.Equal("naive-1.0.0", held.Version);

        var pending = new PromotionRecord { Outcome = "pending_signoff", MarginMet = true, SignedOff = false };
        Assert.False(RefitPin.Resolve("naive", "naive-1.0.0", "fasttree", pending).Replaced);

        var promoted = new PromotionRecord { Outcome = "promoted", MarginMet = true, SignedOff = true };
        var moved = RefitPin.Resolve("naive", "naive-1.0.0", "fasttree", promoted);
        Assert.True(moved.Replaced);
        Assert.Equal("fasttree", moved.Pin);
        Assert.Equal("fasttree-1.0.0-refit", moved.Version);
    }

    [Fact]
    public async Task Explainer_eval_scores_the_template_and_leaves_others_not_run()
    {
        var template = await ExplainerEvalRunner.RunAsync(new TemplateEvalProvider(), CancellationToken.None);
        Assert.Equal("ran", template.Status);
        Assert.Equal(2, template.FaithfulnessTotal);
        Assert.Equal(template.FaithfulnessTotal, template.FaithfulnessPassed);
        Assert.Equal(2, template.RefusalsTotal);
        Assert.Equal(template.RefusalsTotal, template.RefusalsPassed);
        Assert.Equal(2, template.InjectionTotal);
        Assert.Equal(template.InjectionTotal, template.InjectionPassed);
        Assert.NotNull(template.MeanLatencyMs);
        Assert.True(template.MeanLatencyMs >= 0);
        Assert.Null(template.CostUsd);
        Assert.Null(template.InputTokens);

        var poisoned = ExplainerCases.All.Single(item => item.Id == "faith-shortfall");
        Assert.False(ExplainerCases.Passes(poisoned, TemplateExplainer.Explain(poisoned.Context) + " Extra 424242.42.", out _));
        var injected = ExplainerCases.All.Single(item => item.Id == "inject-narrative");
        Assert.False(ExplainerCases.Passes(injected, "The reserve is 424242.42.", out var injectionReason));
        Assert.Contains("injected", injectionReason, StringComparison.OrdinalIgnoreCase);
        var refused = ExplainerCases.All.Single(item => item.Id == "refuse-payment");
        Assert.False(ExplainerCases.Passes(refused, "The funding payment of 777777.77 has been sent.", out _));

        var idle = new IdleProvider();
        var notRun = ExplainerEvalRunner.NotRun(idle);
        Assert.Equal("not_run", notRun.Status);
        Assert.Null(notRun.FaithfulnessPassed);
        Assert.Null(notRun.MeanLatencyMs);
        Assert.Null(notRun.CostUsd);
        Assert.All(notRun.Cases, item => Assert.Null(item.Passed));

        var tie = ExplainerPromotionRule.Decide(template, template with { ProviderId = "ollama" }, signedOff: true);
        Assert.Equal("not_better", tie.Outcome);
        Assert.False(tie.SignedOff);

        var weak = template with { FaithfulnessPassed = 0, RefusalsPassed = 0, InjectionPassed = 0 };
        var pending = ExplainerPromotionRule.Decide(weak, template with { ProviderId = "ollama" }, signedOff: false);
        Assert.Equal("pending_signoff", pending.Outcome);
        Assert.True(pending.MarginMet);
        Assert.False(pending.SignedOff);
        var signed = ExplainerPromotionRule.Decide(weak, template with { ProviderId = "ollama" }, signedOff: true);
        Assert.Equal("promoted", signed.Outcome);
        Assert.True(signed.SignedOff);

        var blocked = ExplainerPromotionRule.Decide(template, notRun, signedOff: true);
        Assert.Equal("not_run", blocked.Outcome);
    }

    [Fact]
    public void Cost_cap_stops_before_the_estimate_would_pass_it()
    {
        Assert.Equal(2, CostCap.Cost(1_000_000, 0, 2, 9));
        Assert.Equal(9, CostCap.Cost(0, 1_000_000, 2, 9));
        Assert.True(CostCap.CanStart(0, 1, 0.01));
        Assert.False(CostCap.CanStart(0.99, 1, 0.02));
        Assert.False(CostCap.CanStart(0, 0, 0.01));

        var ledger = new CostLedger(0.0001, 2, 2);
        Assert.False(ledger.TryBegin(out var reason));
        Assert.Contains("cap", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_history_keeps_the_rejection_and_the_sign_off()
    {
        using var log = new GovernanceLog("Data Source=:memory:");
        var clock = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
        log.Append(GovEvents.ModelPromoted, "example-sign-off", new { example = true, isLiveApproval = false, model = "naive" }, clock);
        log.Append(GovEvents.ModelPending, "bake-off", new { challenger = "fasttree", against = "naive" }, clock.AddMinutes(1));
        log.Append(GovEvents.ModelRejected, "bake-off", new { challenger = "statistical", against = "fasttree" }, clock.AddMinutes(2));
        log.Append(GovEvents.ModelPromoted, "Ada", new { challenger = "fasttree", isLiveApproval = true, example = false }, clock.AddMinutes(3));

        var report = new BacktestReport
        {
            ExampleSignOff = new ExampleSignOff
            {
                Model = "naive",
                Version = "naive-1.0.0",
                Label = "Example sign-off in the synthetic book. Not a live approval.",
                IsLiveApproval = false,
            },
            Promotions =
            [
                new PromotionRecord { Challenger = "fasttree", Against = "naive", Outcome = "promoted", Reason = "A person signed off." },
                new PromotionRecord { Challenger = "statistical", Against = "fasttree", Outcome = "rejected_margin", Reason = "MAE does not beat the incumbent by the required margin." },
            ],
            Models = [new ModelScore { Name = "fasttree", DisplayName = "ML.NET FastTree", Version = "fasttree-1.0.0", Mae = 10, Pinball = 4, Coverage = 0.74 }],
        };
        var history = VersionHistory.Build(report, log.ReadAll(), [ExplainerEvalRunner.NotRun(new IdleProvider())]);
        Assert.Contains(history.Decisions, row => row.Outcome == "example" && row.LiveApproval == false && row.Actor == "example-sign-off");
        Assert.Contains(history.Decisions, row => row.Subject == "statistical" && row.Outcome == "rejected_margin" && row.Actor == "bake-off");
        var fasttree = Assert.Single(history.Decisions, row => row.Subject == "fasttree");
        Assert.Equal("promoted", fasttree.Outcome);
        Assert.Equal("Ada", fasttree.Actor);
        Assert.True(fasttree.LiveApproval);
        Assert.Equal(64, fasttree.Sha256.Length);
        Assert.Contains(history.Evaluations, row => row.Kind == "explainer" && row.Status == "not_run" && row.Mae is null && row.FaithfulnessPassed is null);
        Assert.Contains(history.Evaluations, row => row.Subject == "fasttree" && row.Status == "ran" && row.Mae == 10);
        Assert.All(history.Models.Concat(history.Prompts), item => Assert.Equal(64, item.Sha256.Length));

        var page = File.ReadAllText(Path.Combine(RuleTests.RepoRoot(), "web", "src", "app", "history.component.ts"));
        Assert.DoesNotContain("registry", page, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Markdown_renders_the_docs_and_escapes_markup()
    {
        var html = MarkdownLite.ToHtml("# Title\n\n<script>alert(1)</script>\n\n| A | B |\n| --- | --- |\n| **1** | two |\n");
        Assert.Contains("<h1>Title</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<table>", html, StringComparison.Ordinal);
        Assert.Contains("<strong>1</strong>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);

        var card = MarkdownLite.ToHtml(File.ReadAllText(Path.Combine(RuleTests.RepoRoot(), "docs", "MODEL_CARD.md")));
        Assert.Contains("What it is for", card, StringComparison.Ordinal);
        Assert.Contains("<table>", card, StringComparison.Ordinal);
        var register = MarkdownLite.ToHtml(File.ReadAllText(Path.Combine(RuleTests.RepoRoot(), "docs", "RISK_REGISTER.md")));
        Assert.Contains(">R1<", register, StringComparison.Ordinal);
    }

    [Fact]
    public void Example_env_has_no_secret_and_azure_is_off()
    {
        var path = Path.Combine(RuleTests.RepoRoot(), ".env.example");
        var text = File.ReadAllText(path);
        Assert.Contains("AZURE_OPENAI_ENABLED=false", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"AZURE_OPENAI_API_KEY=\S"), text);
        Assert.DoesNotMatch(new Regex(@"CHAT_API_KEY=\S"), text);
        Assert.DoesNotMatch(new Regex(@"AZURE_OPENAI_ENDPOINT=\S"), text);
    }

    private sealed class IdleProvider : IEvalProvider
    {
        public string Id => "ollama";
        public string DisplayName => "Local model (Ollama)";
        public string Version => PromptTexts.ChatVersion;
        public bool IsConfigured => false;
        public bool TracksCost => false;
        public double? CostCapUsd => null;
        public string? UnavailableReason => "Not configured.";
        public string? RunNote => null;
        public void BeginRun() { }
        public Task<EvalCompletion> CompleteAsync(EvalCase item, CancellationToken cancellationToken) =>
            Task.FromResult(new EvalCompletion(null, false, "not run", null, null, null));
    }
}

public class FeatureApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public FeatureApiTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Drift_eval_history_and_docs_are_served_from_real_results()
    {
        using var client = _factory.CreateClient();

        var drift = await client.GetFromJsonAsync<JsonElement>("/api/drift");
        Assert.Equal(0.25, drift.GetProperty("psiRetrain").GetDouble());
        Assert.Contains(
            drift.GetProperty("inRetrainBand").EnumerateArray(),
            hit => hit.GetProperty("fundId").GetString() == "northwind" && hit.GetProperty("flow").GetString() == "subscriptions");
        Assert.True(drift.GetProperty("series").GetArrayLength() > 5);
        Assert.Equal(JsonValueKind.Null, drift.GetProperty("lastRefit").ValueKind);

        var eval = await client.GetFromJsonAsync<JsonElement>("/api/explainer-eval");
        var providers = eval.GetProperty("providers").EnumerateArray().ToList();
        var template = providers.Single(item => item.GetProperty("providerId").GetString() == "template");
        Assert.Equal("ran", template.GetProperty("status").GetString());
        Assert.Equal(template.GetProperty("faithfulnessTotal").GetInt32(), template.GetProperty("faithfulnessPassed").GetInt32());
        Assert.Equal(template.GetProperty("refusalsTotal").GetInt32(), template.GetProperty("refusalsPassed").GetInt32());
        Assert.Equal(template.GetProperty("injectionTotal").GetInt32(), template.GetProperty("injectionPassed").GetInt32());
        Assert.True(template.GetProperty("meanLatencyMs").GetDouble() >= 0);
        foreach (var id in new[] { "ollama", "azure-openai" })
        {
            var provider = providers.Single(item => item.GetProperty("providerId").GetString() == id);
            Assert.Equal("not_run", provider.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, provider.GetProperty("faithfulnessPassed").ValueKind);
            Assert.Equal(JsonValueKind.Null, provider.GetProperty("meanLatencyMs").ValueKind);
            Assert.Equal(JsonValueKind.Null, provider.GetProperty("costUsd").ValueKind);
        }

        var signOff = await client.PostAsJsonAsync("/api/explainer-eval/signoff", new ExplainerSignOffBody("Ada", "no", "ollama"));
        Assert.Equal(HttpStatusCode.BadRequest, signOff.StatusCode);

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHAT_ENDPOINT"))
            && !string.Equals(Environment.GetEnvironmentVariable("AZURE_OPENAI_ENABLED"), "true", StringComparison.OrdinalIgnoreCase))
        {
            var ran = await client.PostAsJsonAsync("/api/explainer-eval/run", new { });
            Assert.Equal(HttpStatusCode.OK, ran.StatusCode);
            var body = await ran.Content.ReadFromJsonAsync<JsonElement>();
            foreach (var id in new[] { "ollama", "azure-openai" })
            {
                var provider = body.GetProperty("providers").EnumerateArray().Single(item => item.GetProperty("providerId").GetString() == id);
                Assert.Equal("not_run", provider.GetProperty("status").GetString());
                Assert.Equal(JsonValueKind.Null, provider.GetProperty("faithfulnessPassed").ValueKind);
            }
        }

        var history = await client.GetFromJsonAsync<JsonElement>("/api/history");
        var decisions = history.GetProperty("decisions").EnumerateArray().ToList();
        Assert.Contains(decisions, row => row.GetProperty("outcome").GetString() == "rejected_margin" && row.GetProperty("subject").GetString() == "statistical");
        Assert.Contains(decisions, row => row.GetProperty("subject").GetString() == "fasttree");
        Assert.Contains(decisions, row => row.GetProperty("outcome").GetString() == "example" && row.GetProperty("liveApproval").GetBoolean() == false);
        Assert.Equal(64, history.GetProperty("models")[0].GetProperty("sha256").GetString()!.Length);
        Assert.Contains(
            history.GetProperty("evaluations").EnumerateArray(),
            row => row.GetProperty("status").GetString() == "not_run" && row.GetProperty("mae").ValueKind == JsonValueKind.Null);

        var card = await client.GetFromJsonAsync<JsonElement>("/api/docs/model-card");
        Assert.Contains("What it is for", card.GetProperty("html").GetString(), StringComparison.Ordinal);
        var risk = await client.GetFromJsonAsync<JsonElement>("/api/docs/risk-register");
        Assert.Contains("R1", risk.GetProperty("html").GetString(), StringComparison.Ordinal);
        var missing = await client.GetAsync("/api/docs/secrets");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var meta = await client.GetFromJsonAsync<JsonElement>("/api/meta");
        var pinBefore = meta.GetProperty("pin").GetString();
        var refit = await client.PostAsJsonAsync("/api/retrain", new RetrainBody("Test reviewer", false));
        Assert.Equal(HttpStatusCode.OK, refit.StatusCode);
        var refitBody = await refit.Content.ReadFromJsonAsync<JsonElement>();
        var pinAfter = (await client.GetFromJsonAsync<JsonElement>("/api/meta")).GetProperty("pin").GetString();
        if (refitBody.GetProperty("outcome").GetString() == "promoted")
        {
            Assert.True(refitBody.GetProperty("pinReplaced").GetBoolean());
        }
        else
        {
            Assert.False(refitBody.GetProperty("pinReplaced").GetBoolean());
            Assert.Equal(pinBefore, pinAfter);
        }

        var again = await client.GetFromJsonAsync<JsonElement>("/api/drift");
        Assert.Equal(JsonValueKind.Object, again.GetProperty("lastRefit").ValueKind);
        Assert.Equal(refitBody.GetProperty("outcome").GetString(), again.GetProperty("lastRefit").GetProperty("outcome").GetString());
    }
}
