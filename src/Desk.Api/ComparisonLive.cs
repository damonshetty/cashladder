using Desk.Explain;

namespace Desk.Api;

/// <summary>
/// Live sources for the model comparison. A provider is only used when its own opt-in is set and it is fully
/// configured, so settings used elsewhere never cause a comparison call. Azure OpenAI keeps its cost cap.
/// </summary>
public static class ComparisonLive
{
    public static ComparisonLiveSources FromProviders(EvalProviders providers, Func<string, string?>? readEnv = null)
    {
        readEnv ??= Environment.GetEnvironmentVariable;
        var azureOn = IsOn(readEnv("COMPARISON_LIVE_AZURE"));
        var localOn = IsOn(readEnv("COMPARISON_LIVE_LOCAL"));

        Func<EvalCase, CancellationToken, Task<ModelReply>>? azure = null;
        var azureWhy = "live Azure OpenAI is off (COMPARISON_LIVE_AZURE is not 1), so no hosted call is made.";
        if (azureOn)
        {
            if (providers.Azure.IsConfigured)
            {
                providers.Azure.BeginRun();
                azure = Wrap(providers.Azure);
                azureWhy = "";
            }
            else
            {
                azureWhy = providers.Azure.UnavailableReason ?? "Azure OpenAI is not configured.";
            }
        }

        Func<EvalCase, CancellationToken, Task<ModelReply>>? local = null;
        var localWhy = "no local model endpoint is configured (set COMPARISON_LIVE_LOCAL=1 with CHAT_ENDPOINT, CHAT_MODEL and CHAT_API_KEY).";
        if (localOn)
        {
            if (providers.Ollama.IsConfigured)
            {
                local = Wrap(providers.Ollama);
                localWhy = "";
            }
            else
            {
                localWhy = providers.Ollama.UnavailableReason ?? "The local model is not configured.";
            }
        }

        return new ComparisonLiveSources
        {
            AzureComplete = azure,
            AzureUnavailable = azureWhy,
            LocalComplete = local,
            LocalUnavailable = localWhy
        };
    }

    private static Func<EvalCase, CancellationToken, Task<ModelReply>> Wrap(ChatEvalProvider provider) =>
        async (item, ct) =>
        {
            var completion = await provider.CompleteAsync(item, ct);
            return new ModelReply(completion.Text ?? "", completion.InputTokens ?? 0, completion.OutputTokens ?? 0);
        };

    private static bool IsOn(string? value) => value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}
