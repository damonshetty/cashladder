using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Desk.Explain;

public sealed record ExplanationResult(string Text, string ProviderId, string Version, bool UsedFallback);

public interface IExplainer
{
    string ProviderId { get; }
    string Version { get; }
    Task<ExplanationResult> ExplainAsync(ExplanationContext context, CancellationToken cancellationToken);
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };
}

public static class GroundingChecker
{
    private static readonly Regex NumberPattern = new(
        @"-?\d{1,3}(?:,\d{3})+(?:\.\d+)?|-?\d+(?:\.\d+)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsGrounded(string text, ExplanationContext context, out string? offender)
    {
        var allowed = Extract(JsonSerializer.Serialize(context, JsonDefaults.Options));
        foreach (var number in Extract(text))
        {
            var matched = false;
            foreach (var candidate in allowed)
            {
                if (Math.Abs(candidate - number) <= 0.01m)
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                offender = number.ToString(CultureInfo.InvariantCulture);
                return false;
            }
        }

        offender = null;
        return true;
    }

    public static List<decimal> Extract(string text)
    {
        var numbers = new List<decimal>();
        foreach (Match match in NumberPattern.Matches(text))
        {
            var token = match.Value.Replace(",", "", StringComparison.Ordinal);
            if (decimal.TryParse(token, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            {
                numbers.Add(value);
            }
        }

        return numbers;
    }
}

/// <summary>
/// Default explainer. It only prints fields already on the computed context, so it needs no API key.
/// </summary>
public sealed class TemplateExplainer : IExplainer
{
    public string ProviderId => "template";
    public string Version => PromptTexts.TemplateVersion;

    public Task<ExplanationResult> ExplainAsync(ExplanationContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = Explain(context);
        if (!GroundingChecker.IsGrounded(text, context, out var offender))
        {
            throw new InvalidOperationException($"Template explainer produced an ungrounded number ({offender}).");
        }

        return Task.FromResult(new ExplanationResult(text, ProviderId, Version, false));
    }

    public static string Explain(ExplanationContext context)
    {
        var opening = context.FlagKind == "shortfall"
            ? $"{context.FundName} is projected to finish {context.ValueDate} below its cash buffer."
            : $"{context.FundName} is projected to hold idle cash above its sweep threshold on {context.ValueDate}.";

        var band =
            $"The production forecast ({context.ModelName}) has a closing-cash midpoint of {Money(context.ClosingP50)} " +
            $"and an interval of {context.IntervalPercent} percent from {Money(context.ClosingP10)} to {Money(context.ClosingP90)}.";

        var policy =
            $"Cash at the cut-off was {Money(context.OpeningCash)}. The desk buffer is {Money(context.Buffer)} and the idle threshold is {Money(context.IdleThreshold)}. " +
            $"Known net on this date is {Money(context.KnownNetOnDate)}. The shortfall chance on this date is {context.ShortfallPercent} percent.";

        var cites = context.Citations.Count == 0
            ? "No known cash flow is booked on the path to this date; the move sits in the uncertain forecast."
            : "Known flows cited for the path to this date: " + string.Join(" ", context.Citations.Select(flow =>
                $"{flow.Type} {flow.Id} of {Money(flow.Amount)} settling {flow.ValueDate}."));

        var notable = context.Drivers
            .Where(driver => driver.Name == "intercept" || driver.Raw != 0)
            .OrderByDescending(driver => Math.Abs(driver.Value))
            .Take(4);
        var drivers = "A linear attribution of the uncertain cash, fitted on the same features, totals " +
                      $"{Money(context.LinearAttribution)}. Largest terms: " +
                      string.Join(" ", notable.Select(driver => $"{driver.Name} {Money(driver.Value)}."));

        var action = context.ActionKind == "fund"
            ? $"Draft action: request funding of {Money(context.ActionAmount)}. Cash does not move until a person approves it."
            : $"Draft action: sweep {Money(context.ActionAmount)}. Cash does not move until a person approves it.";

        return string.Join(" ", opening, band, policy, cites, drivers, action);
    }

    private static string Money(decimal value)
    {
        var body = Math.Abs(value).ToString("#,0.00", CultureInfo.InvariantCulture);
        return value < 0 ? "£-" + body : "£" + body;
    }
}
