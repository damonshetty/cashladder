using Desk.Explain;
using Microsoft.Extensions.AI;

namespace Desk.Api;

/// <summary>
/// Optional explainer. It may only keep a completion that survives the grounding check.
/// Anything else is replaced by the template, which does not need an API key.
/// </summary>
public sealed class ChatClientExplainer : IExplainer
{
    private readonly IChatClient _chat;
    private readonly ILogger _logger;
    private readonly TemplateExplainer _fallback = new();

    public ChatClientExplainer(IChatClient chat, string providerId, ILogger logger)
    {
        _chat = chat;
        _logger = logger;
        ProviderId = providerId;
    }

    public string ProviderId { get; }
    public string Version => PromptTexts.ChatVersion;

    public async Task<ExplanationResult> ExplainAsync(ExplanationContext context, CancellationToken cancellationToken)
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(context, JsonDefaults.Options);
            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, PromptTexts.ChatSystem),
                new(ChatRole.User, json),
            };
            var response = await _chat.GetResponseAsync(messages, cancellationToken: cancellationToken);
            var text = response.Text?.Trim() ?? "";
            if (text.Length > 0 && GroundingChecker.IsGrounded(text, context, out _))
            {
                return new ExplanationResult(text, ProviderId, Version, false);
            }

            _logger.LogWarning("Chat explainer failed the grounding check. The template explainer was used instead.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Chat explainer was unavailable. The template explainer was used instead.");
        }

        var fallback = await _fallback.ExplainAsync(context, cancellationToken);
        return fallback with { UsedFallback = true };
    }
}
