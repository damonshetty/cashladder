using System.Text.Json;
using Desk;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Governance;

namespace Desk.Tests;

public class RuleTests
{
    [Fact]
    public void Promotion_needs_a_margin_and_a_signature()
    {
        var incumbent = Score("naive", mae: 100, pinball: 40, coverage: 0.8);
        var small = Score("statistical", mae: 97, pinball: 39, coverage: 0.8);
        var better = Score("fasttree", mae: 90, pinball: 36, coverage: 0.81);
        var thin = Score("fasttree", mae: 80, pinball: 30, coverage: 0.5);

        var rejected = PromotionRule.Decide(incumbent, small, signedOff: true);
        Assert.Equal("rejected_margin", rejected.Outcome);
        Assert.False(rejected.MarginMet);

        var pending = PromotionRule.Decide(incumbent, better, signedOff: false);
        Assert.Equal("pending_signoff", pending.Outcome);
        Assert.True(pending.MarginMet);
        Assert.False(pending.SignedOff);

        var promoted = PromotionRule.Decide(incumbent, better, signedOff: true);
        Assert.Equal("promoted", promoted.Outcome);

        var uncovered = PromotionRule.Decide(incumbent, thin, signedOff: true);
        Assert.Equal("rejected_margin", uncovered.Outcome);
    }

    [Fact]
    public void Split_conformal_quantile_uses_the_finite_sample_rank()
    {
        var four = ScoreMath.SplitConformalQuantile([1, 2, 3, 10], 0.20);
        Assert.Equal(10, four);
        var nine = ScoreMath.SplitConformalQuantile([1, 2, 3, 4, 5, 6, 7, 8, 9], 0.20);
        Assert.Equal(8, nine);
    }

    [Fact]
    public void Calibration_is_not_kept_without_a_closer_band_and_is_never_auto_signed()
    {
        var rejected = IntervalCalibrationRule.Decide("fasttree", 100, 0.745, 130, 0.81);
        Assert.Equal("rejected_margin", rejected.Outcome);
        Assert.False(rejected.SignedOff);

        var pending = IntervalCalibrationRule.Decide("fasttree", 100, 0.745, 101, 0.80);
        Assert.Equal("pending_signoff", pending.Outcome);
        Assert.True(pending.MarginMet);
        Assert.False(pending.SignedOff);
    }

    [Fact]
    public void Psi_is_zero_for_the_same_sample_and_positive_after_a_shift()
    {
        var stable = Enumerable.Range(0, 200).Select(i => Math.Sin(i) * 10).ToArray();
        Assert.True(DriftMonitor.Psi(stable, stable) < 0.02);
        var shifted = stable.Select(v => v + 40).ToArray();
        Assert.True(DriftMonitor.Psi(stable, shifted) > DriftMonitor.PsiRetrain);
    }

    [Fact]
    public void Template_explanation_uses_only_computed_numbers()
    {
        var context = new ExplanationContext
        {
            FundName = "Northwind UK Equity",
            FlagKind = "shortfall",
            ValueDate = "2026-12-07",
            ModelName = "Ridge calendar",
            ClosingP10 = 1_100_000.25m,
            ClosingP50 = 1_450_000.50m,
            ClosingP90 = 1_900_000.75m,
            Buffer = 2_000_000m,
            IdleThreshold = 9_000_000m,
            OpeningCash = 4_200_000m,
            KnownNetOnDate = -3_200_000m,
            ActionAmount = 900_000m,
            ActionKind = "fund",
            ShortfallPercent = 64,
            IntervalPercent = 80,
            HorizonDays = 10,
            LinearAttribution = -2_400_000.10m,
            Citations =
            [
                new Citation
                {
                    Id = "HB-TradeSettlement-20261207-seed",
                    Type = "TradeSettlement",
                    ValueDate = "2026-12-07",
                    Amount = -3_200_000m,
                    Narrative = "Seeded equity purchase",
                },
            ],
            Drivers =
            [
                new DriverShare { Name = "month-end settlements", Value = -1_800_000m, Raw = 1 },
                new DriverShare { Name = "horizon", Value = 120_000m, Raw = 1 },
            ],
        };

        var text = TemplateExplainer.Explain(context);
        Assert.True(GroundingChecker.IsGrounded(text, context, out var offender), offender);
        var poisoned = text + " A hidden reserve of 424242.42 was applied.";
        Assert.False(GroundingChecker.IsGrounded(poisoned, context, out var invented));
        Assert.Equal("424242.42", invented);
    }

    [Fact]
    public void Governance_log_is_append_only_and_hash_chained()
    {
        using var log = new GovernanceLog("Data Source=:memory:");
        log.Append("book_generated", "synthetic-ops-lead", new { seed = 1 }, new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero));
        log.Append("model_promoted", "synthetic-ops-lead", new { model = "statistical" }, new DateTimeOffset(2026, 12, 4, 18, 1, 0, TimeSpan.Zero));
        Assert.True(log.VerifyChain(out var error), error);
        var ex = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            log.ExecuteRaw("UPDATE governance_log SET actor = 'tamper' WHERE seq = 1;"));
        Assert.Contains("append-only", ex.Message, StringComparison.OrdinalIgnoreCase);
        var deleted = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            log.ExecuteRaw("DELETE FROM governance_log;"));
        Assert.Contains("append-only", deleted.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, log.Count);
    }

    [Fact]
    public void Product_name_is_defined_once()
    {
        var name = ProductInfo.Name;
        Assert.False(string.IsNullOrWhiteSpace(name));
        var root = RepoRoot();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            Path.Combine("src", "Desk.Core", "ProductInfo.cs"),
        };
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".md", ".json", ".yml", ".yaml", ".html", ".css", ".ts", ".csproj", ".sln",
            ".conf", ".txt", ".props", ".gitignore", ".dockerignore", ".gitattributes",
        };
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith(".git", StringComparison.Ordinal)
                || relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || relative.Contains("node_modules", StringComparison.Ordinal)
                || relative.Contains($"{Path.DirectorySeparatorChar}.angular{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (!extensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            // Links (the live demo URL, the GitHub repo) may carry the name; only prose and code count.
            var text = System.Text.RegularExpressions.Regex.Replace(
                File.ReadAllText(file), @"https?://[^\s)\]>""'`]+", string.Empty);
            if (text.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                hits.Add(relative);
            }
        }

        Assert.Equal(allowed.OrderBy(x => x), hits.OrderBy(x => x));
    }

    [Fact]
    public void Appsettings_does_not_carry_an_api_key()
    {
        var path = Path.Combine(RepoRoot(), "src", "Desk.Api", "appsettings.json");
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("CHAT_API_KEY", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-", text, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(text);
        Assert.Equal("Template", json.RootElement.GetProperty("Explainer").GetProperty("Provider").GetString());
    }

    private static ModelScore Score(string name, double mae, double pinball, double coverage) => new()
    {
        Name = name,
        DisplayName = name,
        Version = name + "-1",
        Mae = mae,
        Pinball = pinball,
        Coverage = coverage,
        Points = 10,
    };

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Desk.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root was not found.");
    }
}
