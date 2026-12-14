using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Everywhere.Server.Configuration;
using Everywhere.Server.Security;

namespace Everywhere.Server.Agent;

/// <summary>
/// Enforces tool approval decisions and optional webhook-based human approval.
/// </summary>
public sealed class ToolApprovalBroker(
    ToolApprovalEvaluator evaluator,
    ServerSettings settings,
    IHttpClientFactory httpClientFactory,
    ILogger<ToolApprovalBroker> logger
)
{
    public async Task<bool> ApproveAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
    {
        var decision = evaluator.Evaluate(toolName);
        switch (decision)
        {
            case ToolApprovalDecision.Allow:
            case ToolApprovalDecision.AutoApprove:
                return true;
            case ToolApprovalDecision.Deny:
                return false;
            case ToolApprovalDecision.RequireApproval:
                return await RequestExternalApprovalAsync(toolName, argumentsJson, cancellationToken);
            default:
                return false;
        }
    }

    private async Task<bool> RequestExternalApprovalAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
    {
        var url = settings.ToolApproval.ApprovalWebhookUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            logger.LogWarning("Tool {ToolName} requires approval but no webhook is configured.", toolName);
            return false;
        }

        var client = httpClientFactory.CreateClient(nameof(ToolApprovalBroker));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.ToolApproval.ApprovalTimeoutSeconds));

        var payload = new ToolApprovalRequest(toolName, argumentsJson, DateTimeOffset.UtcNow);
        using var response = await client.PostAsJsonAsync(url, payload, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Approval webhook returned {StatusCode} for tool {ToolName}", response.StatusCode, toolName);
            return false;
        }

        var body = await response.Content.ReadFromJsonAsync<ToolApprovalResponse>(timeout.Token);
        return body?.Approved == true;
    }

    private sealed record ToolApprovalRequest(string ToolName, string ArgumentsJson, DateTimeOffset RequestedAtUtc);

    private sealed record ToolApprovalResponse([property: JsonPropertyName("approved")] bool Approved);
}