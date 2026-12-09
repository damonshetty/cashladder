using Desk.Data;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Governance;
using Desk.Reporting;

namespace Desk.Api;

public sealed class DeskRuntime : IDisposable
{
    private readonly object _gate = new();
    private readonly SyntheticBook _book;
    private readonly EvalProviders _evals;
    private readonly GovernanceLog _log;
    private BacktestReport _report;
    private LiveDesk _live;
    private IExplainer _served;
    private List<ProviderEvalResult>? _evalResults;

    private readonly HashSet<string> _signedIntervals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _signedExplainers = new(StringComparer.Ordinal);

    public DeskRuntime(IConfiguration configuration, TemplateExplainer explainer, EvalProviders evals, ILogger<DeskRuntime> logger)
    {
        _served = explainer;
        _evals = evals;
        _book = SyntheticBookGenerator.Generate();
        _report = ReportStore.LoadOrCompute(_book);
        _live = LiveDesk.Create(_book, string.IsNullOrWhiteSpace(_report.ProductionPin) ? _report.Champion : _report.ProductionPin);
        var connection = configuration.GetConnectionString("App") ?? "Data Source=data/desk.db";
        _log = new GovernanceLog(connection);
        if (_log.Count == 0)
        {
            Seed();
        }

        if (!_log.VerifyChain(out var error))
        {
            logger.LogError("Governance chain failed verification: {Error}", error);
        }

        logger.LogInformation(
            "Desk ready. Explainer {Provider}. Champion {Champion}. Flags {Flags}.",
            _served.ProviderId,
            _report.Champion,
            _live.Flags.Count);
    }

    public SyntheticBook Book => _book;
    public BacktestReport Report => _report;
    public LiveDesk Live => _live;
    public IExplainer Explainer => _served;
    public GovernanceLog Log => _log;

    public async Task<IReadOnlyList<FlagView>> FlagsAsync(CancellationToken cancellationToken)
    {
        var views = new List<FlagView>();
        foreach (var flag in _live.Flags)
        {
            views.Add(await ToFlagAsync(flag, cancellationToken));
        }

        return views;
    }

    public async Task<FlagView?> FlagAsync(string id, CancellationToken cancellationToken)
    {
        var flag = _live.Flags.FirstOrDefault(item => item.Id == id);
        return flag is null ? null : await ToFlagAsync(flag, cancellationToken);
    }

    public IReadOnlyList<ActionView> Actions()
    {
        lock (_gate)
        {
            return _live.Flags.Select(flag => new ActionView
            {
                Id = flag.ActionId,
                FlagId = flag.Id,
                FundId = flag.FundId,
                FundName = flag.FundName,
                Kind = flag.ActionKind,
                Amount = flag.ActionAmount,
                ValueDate = flag.ValueDate,
                Summary = flag.Summary,
                Status = Status(flag.ActionId),
                Actor = LastActor(flag.ActionId),
                Note = LastNote(flag.ActionId),
            }).ToList();
        }
    }

    public async Task<ActionView> DecideAsync(string id, bool approve, string actor, string? note, CancellationToken cancellationToken)
    {
        actor = (actor ?? "").Trim();
        note = (note ?? "").Trim();
        if (actor.Length is < 1 or > 80)
        {
            throw new ArgumentException("Enter your name (80 characters at most).");
        }

        if (note.Length > 500)
        {
            throw new ArgumentException("The note is too long.");
        }

        FlagDraft flag;
        lock (_gate)
        {
            flag = _live.Flags.FirstOrDefault(item => item.ActionId == id)
                ?? throw new ArgumentException("No draft action has that id.");
            if (Status(id) != "pending")
            {
                throw new InvalidOperationException("That action is no longer pending.");
            }
        }

        var explanation = await _served.ExplainAsync(flag.Context, cancellationToken);
        lock (_gate)
        {
            if (Status(id) != "pending")
            {
                throw new InvalidOperationException("That action is no longer pending.");
            }

            _log.Append(approve ? GovEvents.ActionApproved : GovEvents.ActionRejected, actor, new
            {
                actionId = id,
                flagId = flag.Id,
                flag.FundId,
                flag.ActionKind,
                flag.ActionAmount,
                note,
                explanation = explanation.Text,
                explainer = explanation.ProviderId,
                explainerVersion = explanation.Version,
                usedFallback = explanation.UsedFallback,
                model = _live.ChampionVersion,
            });
        }

        return Actions().Single(item => item.Id == id);
    }

    public PromotionRecord SignOff(string challenger, string actor, string? note)
    {
        actor = (actor ?? "").Trim();
        note = (note ?? "").Trim();
        if (actor.Length is < 1 or > 80)
        {
            throw new ArgumentException("Enter your name (80 characters at most).");
        }

        lock (_gate)
        {
            var pending = _report.Promotions.FirstOrDefault(item =>
                item.Challenger == challenger && item.Outcome == "pending_signoff" && item.MarginMet);
            if (pending is null)
            {
                throw new InvalidOperationException("That model is not waiting for sign-off.");
            }

            var signed = pending with
            {
                SignedOff = true,
                Outcome = "promoted",
                Reason = "A person signed off a challenger that had already cleared the margin.",
            };
            _report = _report with
            {
                ProductionPin = challenger,
                ProductionPinVersion = ModelCatalog.Version(challenger),
                Promotions = _report.Promotions.Select(item => item.Challenger == challenger ? signed : item).ToList(),
            };
            _live = LiveDesk.Create(_book, challenger, _signedIntervals.Contains(challenger));
            _log.Append(GovEvents.ModelPromoted, actor, new
            {
                challenger,
                note,
                signed.ChallengerMae,
                signed.Against,
                example = false,
                isLiveApproval = true,
            });
            return signed;
        }
    }

    public IntervalComparison SignOffInterval(string model, string actor, string? note)
    {
        actor = (actor ?? "").Trim();
        note = (note ?? "").Trim();
        if (actor.Length is < 1 or > 80)
        {
            throw new ArgumentException("Enter your name (80 characters at most).");
        }

        lock (_gate)
        {
            var pending = _report.Intervals.FirstOrDefault(item =>
                item.Model == model && item.Outcome == "pending_signoff" && item.MarginMet);
            if (pending is null)
            {
                throw new InvalidOperationException("That calibration is not waiting for sign-off.");
            }

            var signed = pending with
            {
                SignedOff = true,
                Outcome = "promoted",
                Reason = "A person signed off the calibrated intervals after they cleared the margin.",
            };
            _signedIntervals.Add(model);
            _report = _report with
            {
                Intervals = _report.Intervals.Select(item => item.Model == model ? signed : item).ToList(),
            };
            if (_report.ProductionPin == model)
            {
                _live = LiveDesk.Create(_book, model, serveCalibrated: true);
            }

            _log.Append("interval_signed_off", actor, new { model, note, example = false, isLiveApproval = true });
            return signed;
        }
    }

    public RetrainView Retrain(string actor, bool signOff)
    {
        actor = (actor ?? "").Trim();
        if (actor.Length is < 1 or > 80)
        {
            throw new ArgumentException("Enter your name (80 characters at most).");
        }

        var view = _live.View;
        var fitOrigin = view.AsOfIndex - ModelPipeline.Horizon;
        var earliest = Math.Max(ModelPipeline.RollWindow, fitOrigin - 80);
        var first = Math.Max(ModelPipeline.MinOrigin, fitOrigin - 12);
        var incumbent = WalkForwardBacktest.ScoreWindow(view, _report.Champion, fitOrigin, earliestOrigin: 0, first, fitOrigin);
        var recent = WalkForwardBacktest.ScoreWindow(view, _report.Champion, fitOrigin, earliest, first, fitOrigin);
        var challenger = recent with
        {
            Name = _report.Champion + "-recent",
            DisplayName = ModelCatalog.Display(_report.Champion) + " recent window",
            Version = ModelCatalog.Version(_report.Champion) + "-refit",
        };
        var decision = PromotionRule.Decide(incumbent, challenger, signOff);
        var resolved = RefitPin.Resolve(_report.ProductionPin, _report.ProductionPinVersion, _report.Champion, decision);
        lock (_gate)
        {
            if (resolved.Replaced)
            {
                var live = LiveDesk.Create(
                    _book,
                    resolved.Pin,
                    _signedIntervals.Contains(resolved.Pin),
                    earliest,
                    resolved.Version);
                _report = _report with
                {
                    ProductionPin = resolved.Pin,
                    ProductionPinVersion = resolved.Version,
                };
                _live = live;
            }

            _log.Append(GovEvents.RetrainEvaluated, actor, new
            {
                decision.Challenger,
                decision.Against,
                decision.Outcome,
                decision.MaeImprovement,
                decision.MarginMet,
                decision.SignedOff,
                decision.Reason,
                incumbentMae = incumbent.Mae,
                challengerMae = challenger.Mae,
                pinReplaced = resolved.Replaced,
            });
            if (resolved.Replaced)
            {
                _log.Append(GovEvents.ModelPromoted, actor, new
                {
                    challenger = decision.Challenger,
                    note = "Refit cleared the margin and a person signed off, so the pin now serves that fit.",
                    pinReplaced = true,
                    example = false,
                    isLiveApproval = true,
                });
            }
        }

        return new RetrainView
        {
            Challenger = decision.Challenger,
            Against = decision.Against,
            Outcome = decision.Outcome,
            MarginMet = decision.MarginMet,
            SignedOff = decision.SignedOff,
            ChallengerMae = challenger.Mae,
            IncumbentMae = incumbent.Mae,
            MaeImprovement = decision.MaeImprovement,
            Reason = decision.Reason,
            PinReplaced = resolved.Replaced,
            Actor = actor,
        };
    }

    public DriftPageView DriftPage()
    {
        var series = DriftMonitor.Trace(_live.View, _report.Drift.Origins);
        var latest = series[^1];
        return new DriftPageView
        {
            PsiWatch = DriftMonitor.PsiWatch,
            PsiRetrain = DriftMonitor.PsiRetrain,
            RollingRatioRetrain = DriftMonitor.RollingRatioRetrain,
            RegimeDate = SyntheticBookGenerator.RegimeDate,
            RegimeFundId = "northwind",
            RegimeNote = "The generator raises Northwind subscriptions from this date. That shift is what the retrain band is there to catch.",
            Snapshot = _report.Drift,
            Series = series,
            InRetrainBand = DriftMonitor.RetrainBand(_live.View, latest),
            RollingErrorSeries = _report.Drift.Origins.Count > 0,
            LastRefit = LatestRefit(),
        };
    }

    public async Task<ExplainerEvalView> ExplainerEvalAsync(CancellationToken cancellationToken)
    {
        if (_evalResults is not null)
        {
            return ComposeEval();
        }

        var template = await ExplainerEvalRunner.RunAsync(_evals.Template, cancellationToken);
        lock (_gate)
        {
            _evalResults ??= [template, ExplainerEvalRunner.NotRun(_evals.Ollama), ExplainerEvalRunner.NotRun(_evals.Azure)];
            return ComposeEval();
        }
    }

    public async Task<ExplainerEvalView> RunExplainerEvalAsync(CancellationToken cancellationToken)
    {
        var results = new List<ProviderEvalResult>();
        foreach (var provider in _evals.All)
        {
            results.Add(await ExplainerEvalRunner.RunAsync(provider, cancellationToken));
        }

        lock (_gate)
        {
            _evalResults = results;
            _log.Append(GovEvents.ExplainerEvaluated, "explainer-eval", new
            {
                providers = results.Select(result => new
                {
                    result.ProviderId,
                    result.Status,
                    result.FaithfulnessPassed,
                    result.FaithfulnessTotal,
                    result.RefusalsPassed,
                    result.RefusalsTotal,
                    result.InjectionPassed,
                    result.InjectionTotal,
                    result.MeanLatencyMs,
                    result.InputTokens,
                    result.OutputTokens,
                    result.CostUsd,
                    result.CallsMissingUsage,
                }).ToArray(),
            });
        }

        return ComposeEval();
    }

    public ExplainerPromotion SignOffExplainer(string providerId, string actor, string? note)
    {
        actor = (actor ?? "").Trim();
        note = (note ?? "").Trim();
        if (actor.Length is < 1 or > 80)
        {
            throw new ArgumentException("Enter your name (80 characters at most).");
        }

        lock (_gate)
        {
            var current = ComposeEval();
            var pending = current.Promotions.FirstOrDefault(item =>
                item.ProviderId == providerId && item.Outcome == "pending_signoff" && item.MarginMet);
            if (pending is null)
            {
                throw new InvalidOperationException("That explainer is not waiting for sign-off.");
            }

            _signedExplainers.Add(providerId);
            _served = _evals.Serving(providerId);
            var signed = pending with
            {
                SignedOff = true,
                Outcome = "promoted",
                Reason = "The explainer beat the template and a person signed off.",
            };
            _log.Append(GovEvents.ExplainerPromoted, actor, new
            {
                providerId,
                note,
                example = false,
                isLiveApproval = true,
                signed.Outcome,
            });
            return signed;
        }
    }

    public async Task<HistoryDocument> HistoryAsync(CancellationToken cancellationToken)
    {
        if (_evalResults is null)
        {
            await ExplainerEvalAsync(cancellationToken);
        }

        return VersionHistory.Build(_report, _log.ReadAll(), _evalResults ?? []);
    }

    private ExplainerEvalView ComposeEval()
    {
        var results = _evalResults ?? _evals.All.Select(ExplainerEvalRunner.NotRun).ToList();
        var template = results.First(result => result.ProviderId == "template");
        var promotions = results
            .Where(result => result.ProviderId != "template")
            .Select(result => ExplainerPromotionRule.Decide(template, result, _signedExplainers.Contains(result.ProviderId)))
            .ToList();
        return new ExplainerEvalView
        {
            ServedProvider = _served.ProviderId,
            ServedVersion = _served.Version,
            Providers = results,
            Promotions = promotions,
            Rule = "An explainer replaces the template only if its faithfulness, refusal, and injection rates are all at least as high and the average is strictly higher, and a person signs off. Latency is recorded and is not a reason to switch.",
        };
    }

    private RetrainView? LatestRefit()
    {
        foreach (var entry in _log.ReadAll().Reverse())
        {
            if (entry.EventType != GovEvents.RetrainEvaluated)
            {
                continue;
            }

            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(entry.PayloadJson);
                var root = doc.RootElement;
                return new RetrainView
                {
                    Challenger = Text(root, "challenger"),
                    Against = Text(root, "against"),
                    Outcome = Text(root, "outcome"),
                    MarginMet = root.TryGetProperty("marginMet", out var margin) && margin.ValueKind == System.Text.Json.JsonValueKind.True,
                    SignedOff = root.TryGetProperty("signedOff", out var signed) && signed.ValueKind == System.Text.Json.JsonValueKind.True,
                    ChallengerMae = root.TryGetProperty("challengerMae", out var challengerMae) && challengerMae.TryGetDouble(out var c) ? c : 0,
                    IncumbentMae = root.TryGetProperty("incumbentMae", out var incumbentMae) && incumbentMae.TryGetDouble(out var i) ? i : 0,
                    MaeImprovement = root.TryGetProperty("maeImprovement", out var improvement) && improvement.TryGetDouble(out var m) ? m : 0,
                    Reason = Text(root, "reason"),
                    PinReplaced = root.TryGetProperty("pinReplaced", out var replaced) && replaced.ValueKind == System.Text.Json.JsonValueKind.True,
                    Actor = entry.Actor,
                };
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private static string Text(System.Text.Json.JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    public void Dispose() => _log.Dispose();

    private async Task<FlagView> ToFlagAsync(FlagDraft flag, CancellationToken cancellationToken)
    {
        var explanation = await _served.ExplainAsync(flag.Context, cancellationToken);
        string status;
        lock (_gate)
        {
            status = Status(flag.ActionId);
        }

        return new FlagView
        {
            Id = flag.Id,
            FundId = flag.FundId,
            FundName = flag.FundName,
            Kind = flag.Kind,
            ValueDate = flag.ValueDate,
            ActionId = flag.ActionId,
            ActionKind = flag.ActionKind,
            ActionAmount = flag.ActionAmount,
            Summary = flag.Summary,
            Status = status,
            Explanation = explanation.Text,
            ExplainerProvider = explanation.ProviderId,
            ExplainerVersion = explanation.Version,
            UsedFallback = explanation.UsedFallback,
            Context = flag.Context,
        };
    }

    private void Seed()
    {
        var clock = new DateTimeOffset(_book.AsOf.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero);
        _log.Append(GovEvents.ModelPromoted, "example-sign-off", new
        {
            example = true,
            isLiveApproval = false,
            model = _report.ExampleSignOff.Model,
            version = _report.ExampleSignOff.Version,
            label = _report.ExampleSignOff.Label,
        }, clock);
        clock = clock.AddMinutes(1);
        _log.Append(GovEvents.BookGenerated, "example-sign-off", new
        {
            _book.Seed,
            flows = _book.Flows.Count,
            _book.Fingerprint,
            funds = _book.Funds.Select(f => f.Id).ToArray(),
        }, clock);
        clock = clock.AddMinutes(1);
        _log.Append(GovEvents.BacktestCompleted, "bake-off", new
        {
            _report.Champion,
            _report.ChampionVersion,
            _report.OriginsScored,
            _report.PointsScored,
            models = _report.Models.Select(m => new { m.Name, m.Mae, m.Pinball, m.Coverage }).ToArray(),
        }, clock);
        foreach (var promotion in _report.Promotions)
        {
            clock = clock.AddMinutes(1);
            var type = promotion.Outcome switch
            {
                "promoted" => GovEvents.ModelPromoted,
                "pending_signoff" => GovEvents.ModelPending,
                _ => GovEvents.ModelRejected,
            };
            _log.Append(type, "bake-off", promotion, clock);
        }

        clock = clock.AddMinutes(1);
        _log.Append(GovEvents.DriftNoted, "bake-off", new
        {
            _report.Drift.MaxPsi,
            _report.Drift.PsiBand,
            _report.Drift.RollingRatio,
            _report.Drift.RetrainRecommended,
            _report.Drift.Reason,
        }, clock);
        foreach (var flag in _live.Flags)
        {
            clock = clock.AddMinutes(1);
            _log.Append(GovEvents.ActionDrafted, "bake-off", new
            {
                actionId = flag.ActionId,
                flagId = flag.Id,
                flag.FundId,
                flag.ActionKind,
                flag.ActionAmount,
                flag.ValueDate,
                model = _live.ChampionVersion,
                explainer = _served.ProviderId,
                explainerVersion = _served.Version,
            }, clock);
        }
    }

    private string Status(string actionId)
    {
        foreach (var entry in _log.ReadAll().Reverse())
        {
            if (!entry.PayloadJson.Contains(actionId, StringComparison.Ordinal))
            {
                continue;
            }

            if (entry.EventType == GovEvents.ActionApproved)
            {
                return "approved";
            }

            if (entry.EventType == GovEvents.ActionRejected)
            {
                return "rejected";
            }
        }

        return "pending";
    }

    private string? LastActor(string actionId)
    {
        foreach (var entry in _log.ReadAll().Reverse())
        {
            if ((entry.EventType == GovEvents.ActionApproved || entry.EventType == GovEvents.ActionRejected)
                && entry.PayloadJson.Contains(actionId, StringComparison.Ordinal))
            {
                return entry.Actor;
            }
        }

        return null;
    }

    private string? LastNote(string actionId)
    {
        foreach (var entry in _log.ReadAll().Reverse())
        {
            if ((entry.EventType != GovEvents.ActionApproved && entry.EventType != GovEvents.ActionRejected)
                || !entry.PayloadJson.Contains(actionId, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(entry.PayloadJson);
                if (doc.RootElement.TryGetProperty("note", out var note))
                {
                    return note.GetString();
                }
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        return null;
    }
}

public sealed record FlagView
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
    public string Status { get; init; } = "";
    public string Explanation { get; init; } = "";
    public string ExplainerProvider { get; init; } = "";
    public string ExplainerVersion { get; init; } = "";
    public bool UsedFallback { get; init; }
    public ExplanationContext Context { get; init; } = new();
}

public sealed record ActionView
{
    public string Id { get; init; } = "";
    public string FlagId { get; init; } = "";
    public string FundId { get; init; } = "";
    public string FundName { get; init; } = "";
    public string Kind { get; init; } = "";
    public decimal Amount { get; init; }
    public DateOnly ValueDate { get; init; }
    public string Summary { get; init; } = "";
    public string Status { get; init; } = "";
    public string? Actor { get; init; }
    public string? Note { get; init; }
}

public sealed record RetrainView
{
    public string Challenger { get; init; } = "";
    public string Against { get; init; } = "";
    public string Outcome { get; init; } = "";
    public bool MarginMet { get; init; }
    public bool SignedOff { get; init; }
    public double ChallengerMae { get; init; }
    public double IncumbentMae { get; init; }
    public double MaeImprovement { get; init; }
    public string Reason { get; init; } = "";
    public bool PinReplaced { get; init; }
    public string? Actor { get; init; }
}

public sealed record DriftPageView
{
    public double PsiWatch { get; init; }
    public double PsiRetrain { get; init; }
    public double RollingRatioRetrain { get; init; }
    public DateOnly RegimeDate { get; init; }
    public string RegimeFundId { get; init; } = "";
    public string RegimeNote { get; init; } = "";
    public DriftReport Snapshot { get; init; } = new();
    public List<DriftSeriesPoint> Series { get; init; } = new();
    public List<BandMembership> InRetrainBand { get; init; } = new();
    public bool RollingErrorSeries { get; init; }
    public RetrainView? LastRefit { get; init; }
}

public sealed record ExplainerEvalView
{
    public string ServedProvider { get; init; } = "";
    public string ServedVersion { get; init; } = "";
    public string Rule { get; init; } = "";
    public List<ProviderEvalResult> Providers { get; init; } = new();
    public List<ExplainerPromotion> Promotions { get; init; } = new();
}

public sealed record DecisionBody(string Actor, string? Note);

public sealed record RetrainBody(string Actor, bool SignOff);

public sealed record SignOffBody(string Actor, string? Note);

public sealed record ExplainerSignOffBody(string Actor, string? Note, string ProviderId);
