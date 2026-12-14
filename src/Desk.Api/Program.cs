using Desk;
using Desk.Api;
using Desk.Explain;
using Desk.Forecasting;
using Desk.Reporting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin()));

builder.Services.AddSingleton<TemplateExplainer>();
builder.Services.AddSingleton(sp => EvalProviders.Create(sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddSingleton<DeskRuntime>();

var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
    var error = feature?.Error;
    var clientError = error is InvalidOperationException or ArgumentException;
    context.Response.StatusCode = clientError ? StatusCodes.Status400BadRequest : StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new
    {
        error = clientError ? error!.Message : "The desk could not complete that request.",
    });
}));
app.UseCors();

// Serve the built Angular app (copied to wwwroot in the container image) from the same origin as the API.
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", (DeskRuntime desk) => Results.Ok(new
{
    status = "ok",
    name = ProductInfo.Name,
    explainer = desk.Explainer.ProviderId,
    pin = desk.Report.ProductionPin,
}));

app.MapGet("/api/meta", (DeskRuntime desk) => Results.Ok(new
{
    name = ProductInfo.Name,
    tagline = ProductInfo.Tagline,
    disclaimer = ProductInfo.Disclaimer,
    asOf = desk.Book.AsOf,
    seed = desk.Book.Seed,
    explainer = desk.Explainer.ProviderId,
    explainerVersion = desk.Explainer.Version,
    pin = desk.Report.ProductionPin,
    pinVersion = desk.Report.ProductionPinVersion,
    proposal = desk.Report.Champion,
    proposalVersion = desk.Report.ChampionVersion,
    modelName = ModelCatalog.Display(string.IsNullOrWhiteSpace(desk.Report.ProductionPin) ? desk.Report.Champion : desk.Report.ProductionPin),
    exampleSignOff = desk.Report.ExampleSignOff.Label,
}));

app.MapGet("/api/funds", (DeskRuntime desk) => Results.Ok(desk.Book.Funds.Select(fund => new
{
    fund.Id,
    fund.Name,
    fund.Currency,
    fund.Buffer,
    idleThreshold = fund.IdleThreshold,
    cash = desk.Live.Ladders.First(l => l.FundId == fund.Id).OpeningCash,
    paysDividends = fund.PaysDividends,
})));

app.MapGet("/api/ladder/{fundId}", (string fundId, DeskRuntime desk) =>
{
    var ladder = desk.Live.Ladders.FirstOrDefault(item => item.FundId == fundId);
    return ladder is null ? Results.NotFound() : Results.Ok(ladder);
});

app.MapGet("/api/flags", async (DeskRuntime desk, CancellationToken ct) => Results.Ok(await desk.FlagsAsync(ct)));

app.MapGet("/api/flags/{id}", async (string id, DeskRuntime desk, CancellationToken ct) =>
{
    var flag = await desk.FlagAsync(id, ct);
    return flag is null ? Results.NotFound() : Results.Ok(flag);
});

app.MapGet("/api/actions", (DeskRuntime desk) => Results.Ok(desk.Actions()));

app.MapPost("/api/actions/{id}/approve", async (string id, DecisionBody? body, DeskRuntime desk, CancellationToken ct) =>
{
    if (body is null)
    {
        return Results.BadRequest(new { error = "A name is required." });
    }

    return Results.Ok(await desk.DecideAsync(id, approve: true, body.Actor, body.Note, ct));
});

app.MapPost("/api/actions/{id}/reject", async (string id, DecisionBody? body, DeskRuntime desk, CancellationToken ct) =>
{
    if (body is null)
    {
        return Results.BadRequest(new { error = "A name is required." });
    }

    return Results.Ok(await desk.DecideAsync(id, approve: false, body.Actor, body.Note, ct));
});

app.MapGet("/api/scorecard", (DeskRuntime desk) => Results.Ok(new
{
    desk.Report,
    policy = WalkForwardBacktest.SignOffPolicy,
    previousClose = desk.Live.PreviousClose,
    horizonLock = desk.Live.HorizonLock,
    margin = PromotionRule.MaeMargin,
    minCoverage = PromotionRule.MinCoverage,
}));

app.MapPost("/api/promotions/{challenger}/signoff", (string challenger, SignOffBody? body, DeskRuntime desk) =>
{
    if (body is null)
    {
        return Results.BadRequest(new { error = "A name is required." });
    }

    return Results.Ok(desk.SignOff(challenger, body.Actor, body.Note));
});

app.MapPost("/api/intervals/{model}/signoff", (string model, SignOffBody? body, DeskRuntime desk) =>
{
    if (body is null)
    {
        return Results.BadRequest(new { error = "A name is required." });
    }

    return Results.Ok(desk.SignOffInterval(model, body.Actor, body.Note));
});

app.MapPost("/api/retrain", (RetrainBody body, DeskRuntime desk) =>
    Results.Ok(desk.Retrain(body.Actor, body.SignOff)));

app.MapGet("/api/governance", (DeskRuntime desk) =>
{
    var intact = desk.Log.VerifyChain(out var error);
    return Results.Ok(new { intact, error, entries = desk.Log.ReadAll() });
});

app.MapGet("/api/drift", (DeskRuntime desk) => Results.Ok(desk.DriftPage()));

app.MapGet("/api/explainer-eval", async (DeskRuntime desk, CancellationToken ct) =>
    Results.Ok(await desk.ExplainerEvalAsync(ct)));

app.MapPost("/api/explainer-eval/run", async (DeskRuntime desk, CancellationToken ct) =>
    Results.Ok(await desk.RunExplainerEvalAsync(ct)));

app.MapPost("/api/explainer-eval/signoff", (ExplainerSignOffBody? body, DeskRuntime desk) =>
{
    if (body is null || string.IsNullOrWhiteSpace(body.ProviderId))
    {
        return Results.BadRequest(new { error = "A name and a provider are required." });
    }

    return Results.Ok(desk.SignOffExplainer(body.ProviderId, body.Actor, body.Note));
});

app.MapGet("/api/model-comparison", async (string? mode, EvalProviders providers, CancellationToken ct) =>
{
    if (mode is not null && mode is not ("recorded" or "live"))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["mode"] = ["Mode must be recorded or live."] });
    }

    var live = string.Equals(mode, "live", StringComparison.OrdinalIgnoreCase)
        ? ComparisonLive.FromProviders(providers)
        : new ComparisonLiveSources();
    return Results.Ok(await ModelComparison.RunAsync(mode, live, ct));
});

app.MapGet("/api/history", async (DeskRuntime desk, CancellationToken ct) =>
    Results.Ok(await desk.HistoryAsync(ct)));

app.MapGet("/api/docs/{name}", (string name) =>
{
    var file = name switch
    {
        "model-card" => "MODEL_CARD.md",
        "risk-register" => "RISK_REGISTER.md",
        _ => null,
    };
    if (file is null)
    {
        return Results.NotFound();
    }

    var markdown = ReadDoc(file);
    var title = name == "model-card" ? "Model card" : "Risk register";
    return Results.Ok(new { title, markdown, html = MarkdownLite.ToHtml(markdown) });
});

// Client-side routes (for example /governance) fall back to the Angular shell.
app.MapFallbackToFile("index.html");

app.Run();

static string ReadDoc(string fileName)
{
    var published = Path.Combine(AppContext.BaseDirectory, "docs", fileName);
    if (File.Exists(published))
    {
        return File.ReadAllText(published);
    }

    var repo = Path.Combine(RepoPaths.Root(), "docs", fileName);
    if (File.Exists(repo))
    {
        return File.ReadAllText(repo);
    }

    throw new FileNotFoundException($"Missing {fileName}.");
}

public partial class Program;
