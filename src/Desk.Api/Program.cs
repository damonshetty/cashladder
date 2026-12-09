using System.ClientModel;
using Desk;
using Desk.Api;
using Desk.Explain;
using Desk.Forecasting;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin()));

var provider = builder.Configuration["Explainer:Provider"] ?? "Template";
var chatKey = Environment.GetEnvironmentVariable("CHAT_API_KEY");
var chatEndpoint = First(builder.Configuration["Explainer:Endpoint"], Environment.GetEnvironmentVariable("CHAT_ENDPOINT"));
var chatModel = First(builder.Configuration["Explainer:Model"], Environment.GetEnvironmentVariable("CHAT_MODEL"));
var useChat = provider.Equals("ChatClient", StringComparison.OrdinalIgnoreCase)
    && !string.IsNullOrWhiteSpace(chatKey)
    && !string.IsNullOrWhiteSpace(chatEndpoint)
    && !string.IsNullOrWhiteSpace(chatModel);

if (useChat)
{
    builder.Services.AddSingleton<IChatClient>(_ =>
    {
        var client = new ChatClient(
            chatModel!,
            new ApiKeyCredential(chatKey!),
            new OpenAIClientOptions { Endpoint = new Uri(chatEndpoint!) });
        return client.AsIChatClient();
    });
    builder.Services.AddSingleton<IExplainer, ChatClientExplainer>();
}
else
{
    builder.Services.AddSingleton<IExplainer, TemplateExplainer>();
}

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

// Client-side routes (for example /governance) fall back to the Angular shell.
app.MapFallbackToFile("index.html");

app.Run();

static string? First(string? preferred, string? fallback) =>
    string.IsNullOrWhiteSpace(preferred) ? fallback : preferred;

public partial class Program;
