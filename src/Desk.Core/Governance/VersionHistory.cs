using System.Text.Json;
using Desk.Explain;
using Desk.Forecasting;

namespace Desk.Governance;

public sealed record ComponentVersion
{
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Version { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Text { get; init; } = "";
}

public sealed record DecisionRow
{
    public string Subject { get; init; } = "";
    public string Version { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Against { get; init; } = "";
    public string Outcome { get; init; } = "";
    public string Actor { get; init; } = "";
    public string? When { get; init; }
    public string Reason { get; init; } = "";
    public bool LiveApproval { get; init; }
}

public sealed record HistoryEvalRow
{
    public string Kind { get; init; } = "";
    public string Subject { get; init; } = "";
    public string Version { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Status { get; init; } = "";
    public double? Mae { get; init; }
    public double? Pinball { get; init; }
    public double? Coverage { get; init; }
    public int? FaithfulnessPassed { get; init; }
    public int? FaithfulnessTotal { get; init; }
    public int? RefusalsPassed { get; init; }
    public int? RefusalsTotal { get; init; }
    public int? InjectionPassed { get; init; }
    public int? InjectionTotal { get; init; }
    public double? MeanLatencyMs { get; init; }
}

public sealed record RefitRow
{
    public string Challenger { get; init; } = "";
    public string Against { get; init; } = "";
    public string Outcome { get; init; } = "";
    public string Actor { get; init; } = "";
    public string? When { get; init; }
    public string Reason { get; init; } = "";
    public bool PinReplaced { get; init; }
    public double? ChallengerMae { get; init; }
    public double? IncumbentMae { get; init; }
}

public sealed record HistoryDocument
{
    public List<ComponentVersion> Models { get; init; } = new();
    public List<ComponentVersion> Prompts { get; init; } = new();
    public List<HistoryEvalRow> Evaluations { get; init; } = new();
    public List<DecisionRow> Decisions { get; init; } = new();
    public List<RefitRow> Refits { get; init; } = new();
}

public static class VersionCatalog
{
    public static IReadOnlyList<ComponentVersion> Models { get; } = ModelCatalog.BakeOffOrder
        .Select(name => Component("model", name, ModelCatalog.Display(name), ModelCatalog.Version(name), ModelCatalog.Definition(name)))
        .ToList();

    public static IReadOnlyList<ComponentVersion> Prompts { get; } =
    [
        Component("prompt", "template", "Template", PromptTexts.TemplateVersion, PromptTexts.TemplateRules),
        Component("prompt", "chat", "Chat explainer", PromptTexts.ChatVersion, PromptTexts.ChatSystem),
    ];

    public static ComponentVersion? FindModel(string name) =>
        Models.FirstOrDefault(item => item.Name == name);

    public static ComponentVersion? FindPrompt(string name) =>
        Prompts.FirstOrDefault(item => item.Name == name);

    private static ComponentVersion Component(string kind, string name, string display, string version, string text) => new()
    {
        Kind = kind,
        Name = name,
        DisplayName = display,
        Version = version,
        Sha256 = ContentHash.Sha256(version + "\n" + text),
        Text = text,
    };
}

public static class VersionHistory
{
    public static HistoryDocument Build(
        BacktestReport report,
        IReadOnlyList<GovernanceEntry> entries,
        IReadOnlyList<ProviderEvalResult> explainers)
    {
        var decisions = new List<DecisionRow>
        {
            Example(report, entries),
        };
        foreach (var promotion in report.Promotions)
        {
            var model = VersionCatalog.FindModel(promotion.Challenger);
            var match = LastModelEvent(entries, promotion.Challenger);
            decisions.Add(new DecisionRow
            {
                Subject = promotion.Challenger,
                Version = model?.Version ?? ModelCatalog.Version(promotion.Challenger),
                Sha256 = model?.Sha256 ?? "",
                Against = promotion.Against,
                Outcome = promotion.Outcome,
                Actor = match?.Actor ?? "bake-off",
                When = match?.OccurredAt,
                Reason = promotion.Reason,
                LiveApproval = match is not null && ReadBool(match, "isLiveApproval") == true,
            });
        }

        var evaluations = new List<HistoryEvalRow>();
        foreach (var model in report.Models)
        {
            var version = VersionCatalog.FindModel(model.Name);
            evaluations.Add(new HistoryEvalRow
            {
                Kind = "model",
                Subject = model.Name,
                Version = model.Version,
                Sha256 = version?.Sha256 ?? "",
                Status = "ran",
                Mae = model.Mae,
                Pinball = model.Pinball,
                Coverage = model.Coverage,
            });
        }

        foreach (var explainer in explainers)
        {
            var prompt = explainer.ProviderId == "template"
                ? VersionCatalog.FindPrompt("template")
                : VersionCatalog.FindPrompt("chat");
            var ran = explainer.Status is "ran" or "partial";
            evaluations.Add(new HistoryEvalRow
            {
                Kind = "explainer",
                Subject = explainer.ProviderId,
                Version = explainer.Version,
                Sha256 = prompt?.Sha256 ?? "",
                Status = explainer.Status,
                FaithfulnessPassed = ran ? explainer.FaithfulnessPassed : null,
                FaithfulnessTotal = ran ? explainer.FaithfulnessTotal : null,
                RefusalsPassed = ran ? explainer.RefusalsPassed : null,
                RefusalsTotal = ran ? explainer.RefusalsTotal : null,
                InjectionPassed = ran ? explainer.InjectionPassed : null,
                InjectionTotal = ran ? explainer.InjectionTotal : null,
                MeanLatencyMs = ran ? explainer.MeanLatencyMs : null,
            });
        }

        return new HistoryDocument
        {
            Models = VersionCatalog.Models.ToList(),
            Prompts = VersionCatalog.Prompts.ToList(),
            Evaluations = evaluations,
            Decisions = decisions,
            Refits = Refits(entries),
        };
    }

    private static DecisionRow Example(BacktestReport report, IReadOnlyList<GovernanceEntry> entries)
    {
        var match = entries.LastOrDefault(entry =>
            entry.EventType == GovEvents.ModelPromoted && ReadBool(entry, "example") == true);
        var model = VersionCatalog.FindModel(report.ExampleSignOff.Model);
        return new DecisionRow
        {
            Subject = report.ExampleSignOff.Model,
            Version = report.ExampleSignOff.Version,
            Sha256 = model?.Sha256 ?? "",
            Against = "",
            Outcome = "example",
            Actor = match?.Actor ?? "example-sign-off",
            When = match?.OccurredAt,
            Reason = report.ExampleSignOff.Label,
            LiveApproval = false,
        };
    }

    private static GovernanceEntry? LastModelEvent(IReadOnlyList<GovernanceEntry> entries, string challenger)
    {
        GovernanceEntry? match = null;
        foreach (var entry in entries)
        {
            if (entry.EventType is not (GovEvents.ModelPromoted or GovEvents.ModelRejected or GovEvents.ModelPending))
            {
                continue;
            }

            if (ReadString(entry, "challenger") == challenger)
            {
                match = entry;
            }
        }

        return match;
    }

    private static List<RefitRow> Refits(IReadOnlyList<GovernanceEntry> entries)
    {
        var rows = new List<RefitRow>();
        foreach (var entry in entries)
        {
            if (entry.EventType != GovEvents.RetrainEvaluated)
            {
                continue;
            }

            rows.Add(new RefitRow
            {
                Challenger = ReadString(entry, "challenger") ?? "",
                Against = ReadString(entry, "against") ?? "",
                Outcome = ReadString(entry, "outcome") ?? "",
                Actor = entry.Actor,
                When = entry.OccurredAt,
                Reason = ReadString(entry, "reason") ?? "",
                PinReplaced = ReadBool(entry, "pinReplaced") == true,
                ChallengerMae = ReadDouble(entry, "challengerMae"),
                IncumbentMae = ReadDouble(entry, "incumbentMae"),
            });
        }

        return rows;
    }

    private static string? ReadString(GovernanceEntry entry, string name) =>
        Read(entry, name)?.GetString();

    private static bool? ReadBool(GovernanceEntry entry, string name)
    {
        var value = Read(entry, name);
        return value?.ValueKind == JsonValueKind.True ? true
            : value?.ValueKind == JsonValueKind.False ? false
            : null;
    }

    private static double? ReadDouble(GovernanceEntry entry, string name)
    {
        var value = Read(entry, name);
        return value?.TryGetDouble(out var number) == true ? number : null;
    }

    private static JsonElement? Read(GovernanceEntry entry, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(entry.PayloadJson);
            if (doc.RootElement.TryGetProperty(name, out var value))
            {
                return value.Clone();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}
