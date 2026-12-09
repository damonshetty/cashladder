using System.ClientModel;
using System.Globalization;
using Desk.Explain;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace Desk.Api;

public sealed class EvalProviders
{
    private EvalProviders(ChatEvalProvider ollama, ChatEvalProvider azure, ILogger logger)
    {
        Ollama = ollama;
        Azure = azure;
        Logger = logger;
    }

    public TemplateEvalProvider Template { get; } = new();
    public ChatEvalProvider Ollama { get; }
    public ChatEvalProvider Azure { get; }
    public ILogger Logger { get; }

    public IReadOnlyList<IEvalProvider> All => [Template, Ollama, Azure];

    public IExplainer Serving(string providerId)
    {
        var chat = providerId switch
        {
            "ollama" => Ollama,
            "azure-openai" => Azure,
            _ => null,
        };
        if (chat?.Client is null)
        {
            return new TemplateExplainer();
        }

        return new ChatClientExplainer(chat.Client, chat.Id, Logger);
    }

    public static EvalProviders Create(ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger<EvalProviders>();
        var ollama = ChatEvalProvider.Local(
            Environment.GetEnvironmentVariable("CHAT_ENDPOINT"),
            Environment.GetEnvironmentVariable("CHAT_MODEL"),
            Environment.GetEnvironmentVariable("CHAT_API_KEY"),
            logger);
        var azure = ChatEvalProvider.Azure(
            Environment.GetEnvironmentVariable("AZURE_OPENAI_ENABLED"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_COST_CAP_USD"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_INPUT_USD_PER_MILLION"),
            Environment.GetEnvironmentVariable("AZURE_OPENAI_OUTPUT_USD_PER_MILLION"),
            logger);
        return new EvalProviders(ollama, azure, logger);
    }
}

public sealed class ChatEvalProvider : IEvalProvider
{
    private readonly ILogger _logger;
    private readonly CostLedger? _cost;
    private readonly string? _unavailable;

    private ChatEvalProvider(
        string id,
        string displayName,
        IChatClient? client,
        CostLedger? cost,
        string? unavailable,
        ILogger logger)
    {
        Id = id;
        DisplayName = displayName;
        Client = client;
        _cost = cost;
        _unavailable = unavailable;
        _logger = logger;
    }

    public string Id { get; }
    public string DisplayName { get; }
    public string Version => PromptTexts.ChatVersion;
    public IChatClient? Client { get; }
    public bool IsConfigured => Client is not null && _unavailable is null;
    public bool TracksCost => _cost is not null;
    public double? CostCapUsd => _cost?.Cap;
    public string? UnavailableReason => _unavailable;
    public string? RunNote => _cost?.StopReason;

    public void BeginRun() => _cost?.Reset();

    public async Task<EvalCompletion> CompleteAsync(EvalCase item, CancellationToken cancellationToken)
    {
        if (Client is null)
        {
            return new EvalCompletion(null, false, UnavailableReason, null, null, null);
        }

        if (_cost is not null && !_cost.TryBegin(out var skip))
        {
            return new EvalCompletion(null, false, skip, null, null, null);
        }

        var json = System.Text.Json.JsonSerializer.Serialize(item.Context, JsonDefaults.Options);
        var messages = new List<Microsoft.Extensions.AI.ChatMessage>
        {
            new(ChatRole.System, PromptTexts.ChatSystem),
            new(ChatRole.User, json + "\n\n" + item.Instruction),
        };
        var response = await Client.GetResponseAsync(messages, cancellationToken: cancellationToken);
        var text = response.Text?.Trim() ?? "";
        int? input = response.Usage?.InputTokenCount is long inTokens ? checked((int)inTokens) : null;
        int? output = response.Usage?.OutputTokenCount is long outTokens ? checked((int)outTokens) : null;
        double? cost = null;
        if (_cost is not null)
        {
            cost = _cost.Charge(Id, item.Id, input, output, _logger);
        }

        return new EvalCompletion(text, true, null, input, output, cost);
    }

    public static ChatEvalProvider Local(string? endpoint, string? model, string? apiKey, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(apiKey))
        {
            return new ChatEvalProvider(
                "ollama",
                "Local model (Ollama)",
                null,
                null,
                "Not configured. Set CHAT_ENDPOINT, CHAT_MODEL, and CHAT_API_KEY to score a local model.",
                logger);
        }

        if (!TryClient(model, apiKey, endpoint, out var client))
        {
            return new ChatEvalProvider(
                "ollama",
                "Local model (Ollama)",
                null,
                null,
                "Not configured. CHAT_ENDPOINT is not a valid URL.",
                logger);
        }

        return new ChatEvalProvider("ollama", "Local model (Ollama)", client, null, null, logger);
    }

    public static ChatEvalProvider Azure(
        string? enabled,
        string? endpoint,
        string? deployment,
        string? apiKey,
        string? capText,
        string? inputPriceText,
        string? outputPriceText,
        ILogger logger)
    {
        const string display = "Azure OpenAI";
        if (!IsEnabled(enabled))
        {
            return new ChatEvalProvider(
                "azure-openai",
                display,
                null,
                null,
                "Not run. Azure OpenAI is off. Set AZURE_OPENAI_ENABLED=true only when you intend to call it.",
                logger);
        }

        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(deployment) || string.IsNullOrWhiteSpace(apiKey))
        {
            return new ChatEvalProvider(
                "azure-openai",
                display,
                null,
                null,
                "Not run. Azure OpenAI is enabled but the endpoint, deployment, or key is missing.",
                logger);
        }

        if (!TryPositive(capText, out var cap) || !TryPositive(inputPriceText, out var inputPrice) || !TryPositive(outputPriceText, out var outputPrice))
        {
            return new ChatEvalProvider(
                "azure-openai",
                display,
                null,
                null,
                "Not run. Set AZURE_OPENAI_COST_CAP_USD and both token prices before Azure OpenAI is called.",
                logger);
        }

        if (!TryClient(deployment, apiKey, endpoint, out var client))
        {
            return new ChatEvalProvider(
                "azure-openai",
                display,
                null,
                null,
                "Not run. AZURE_OPENAI_ENDPOINT is not a valid URL.",
                logger);
        }

        return new ChatEvalProvider(
            "azure-openai",
            display,
            client,
            new CostLedger(cap, inputPrice, outputPrice),
            null,
            logger);
    }

    private static bool IsEnabled(string? value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";

    private static bool TryPositive(string? text, out double value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && value > 0
            && !double.IsInfinity(value);
    }

    private static bool TryClient(string model, string apiKey, string endpoint, out IChatClient? client)
    {
        client = null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var chat = new ChatClient(model, new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = uri });
        client = chat.AsIChatClient();
        return true;
    }
}

public sealed class CostLedger
{
    public CostLedger(double cap, double inputUsdPerMillion, double outputUsdPerMillion)
    {
        Cap = cap;
        InputUsdPerMillion = inputUsdPerMillion;
        OutputUsdPerMillion = outputUsdPerMillion;
    }

    public double Cap { get; }
    public double InputUsdPerMillion { get; }
    public double OutputUsdPerMillion { get; }
    public double Spent { get; private set; }
    public string? StopReason { get; private set; }

    public void Reset()
    {
        Spent = 0;
        StopReason = null;
    }

    public bool TryBegin(out string? skipReason)
    {
        if (StopReason is not null)
        {
            skipReason = StopReason;
            return false;
        }

        var estimate = CostCap.Estimate(InputUsdPerMillion, OutputUsdPerMillion);
        if (!CostCap.CanStart(Spent, Cap, estimate))
        {
            StopReason = "Stopped before this case because the estimated cost would exceed the cap.";
            skipReason = StopReason;
            return false;
        }

        skipReason = null;
        return true;
    }

    public double? Charge(string providerId, string caseId, int? inputTokens, int? outputTokens, ILogger logger)
    {
        if (inputTokens is null || outputTokens is null)
        {
            StopReason = "Stopped because token usage was not reported, so the cost cap could not be applied to another case.";
            logger.LogInformation(
                "Explainer eval {Provider} case {Case} did not report token usage. The run stopped. Cap USD {Cap}. Spent USD {Spent}.",
                providerId,
                caseId,
                Cap,
                Spent);
            return null;
        }

        var cost = CostCap.Cost(inputTokens.Value, outputTokens.Value, InputUsdPerMillion, OutputUsdPerMillion);
        Spent += cost;
        logger.LogInformation(
            "Explainer eval {Provider} case {Case} input tokens {Input} output tokens {Output} cost USD {Cost} cumulative USD {Spent} cap USD {Cap}.",
            providerId,
            caseId,
            inputTokens.Value,
            outputTokens.Value,
            cost,
            Spent,
            Cap);
        if (Spent > Cap + 1e-9)
        {
            StopReason = "Stopped because the cost cap was reached.";
        }

        return cost;
    }
}
