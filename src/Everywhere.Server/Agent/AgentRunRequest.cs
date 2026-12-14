namespace Everywhere.Server.Agent;

/// <summary>
/// One chat turn submitted to the agent loop.
/// </summary>
public sealed record AgentRunRequest(
    string ModelId,
    string? ConversationId,
    string? SystemPrompt,
    IReadOnlyList<IncomingChatMessage> ClientMessages
);

public sealed record IncomingChatMessage(string Role, string Content);

public sealed record AgentRunResult(string ConversationId, string AssistantMessage, string ModelUsed);

public sealed record AgentStreamChunk(
    string Delta,
    bool IsDone,
    string? ConversationId = null,
    string? FinishReason = null
);