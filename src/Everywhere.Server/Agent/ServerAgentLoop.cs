using System.Text.Json;
using Everywhere.Server.Configuration;
using Everywhere.Server.Harness;
using Everywhere.Server.Mcp;
using Everywhere.Server.Persistence;
using Everywhere.Server.Skills;
using Everywhere.Server.Tools;
using Microsoft.Extensions.AI;

namespace Everywhere.Server.Agent;

/// <summary>
/// Runs a tool-capable chat loop using MEAI and configured server tools.
/// </summary>
public sealed class ServerAgentLoop
{
    private readonly ServerSettings _settings;
    private readonly HeadlessChatClientFactory _chatClientFactory;
    private readonly BuiltinToolProvider _builtinTools;
    private readonly ServerMcpHost _mcpHost;
    private readonly ServerSkillCatalog _skills;
    private readonly ToolApprovalBroker _approval;
    private readonly ConversationRepository _conversations;
    private readonly ILogger<ServerAgentLoop> _logger;

    public ServerAgentLoop(
        ServerSettings settings,
        HeadlessChatClientFactory chatClientFactory,
        BuiltinToolProvider builtinTools,
        ServerMcpHost mcpHost,
        ServerSkillCatalog skills,
        ToolApprovalBroker approval,
        ConversationRepository conversations,
        ILogger<ServerAgentLoop> logger
    )
    {
        _settings = settings;
        _chatClientFactory = chatClientFactory;
        _builtinTools = builtinTools;
        _mcpHost = mcpHost;
        _skills = skills;
        _approval = approval;
        _conversations = conversations;
        _logger = logger;
    }

    public async Task<AgentRunResult> RunAsync(AgentRunRequest request, CancellationToken cancellationToken)
    {
        await using var mcpScope = await _mcpHost.CreateToolScopeAsync(cancellationToken);
        using var chatClient = _chatClientFactory.CreateChatClient(_settings, request.ModelId);
        var tools = CombineTools(mcpScope.Tools);
        var toolMap = BuildToolMap(tools);

        var conversation = await _conversations.EnsureConversationAsync(request.ConversationId, cancellationToken);
        var messages = await BuildMessagesAsync(request, conversation.Id, cancellationToken);
        var options = CreateChatOptions(tools);

        var iterations = 0;
        var lastAssistantText = string.Empty;
        while (iterations < _settings.MaxToolIterations)
        {
            iterations++;
            var response = await chatClient.GetResponseAsync(messages, options, cancellationToken);
            messages.AddRange(response.Messages);

            var assistantMessage = response.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant);
            lastAssistantText = assistantMessage?.Text ?? lastAssistantText;

            var functionCalls = ExtractFunctionCalls(response.Messages);
            if (functionCalls.Count == 0)
            {
                break;
            }

            await ExecuteFunctionCallsAsync(functionCalls, toolMap, messages, cancellationToken);
        }

        var lastUserMessage = GetLastUserMessage(request.ClientMessages);
        await _conversations.AppendMessagesAsync(
            conversation.Id,
            [
                ("user", lastUserMessage),
                ("assistant", lastAssistantText)
            ],
            cancellationToken);

        return new AgentRunResult(conversation.Id, lastAssistantText, request.ModelId);
    }

    public async IAsyncEnumerable<AgentStreamChunk> StreamAsync(
        AgentRunRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using var mcpScope = await _mcpHost.CreateToolScopeAsync(cancellationToken);
        using var chatClient = _chatClientFactory.CreateChatClient(_settings, request.ModelId);
        var tools = CombineTools(mcpScope.Tools);
        var toolMap = BuildToolMap(tools);

        var conversation = await _conversations.EnsureConversationAsync(request.ConversationId, cancellationToken);
        var messages = await BuildMessagesAsync(request, conversation.Id, cancellationToken);
        var options = CreateChatOptions(tools);

        var iterations = 0;
        var assistantBuilder = new System.Text.StringBuilder();
        var finishReason = "stop";
        while (iterations < _settings.MaxToolIterations)
        {
            iterations++;
            var accumulator = new StreamingResponseAccumulator();
            await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                accumulator.Add(update);
                if (!string.IsNullOrEmpty(update.Text))
                {
                    assistantBuilder.Append(update.Text);
                    yield return new AgentStreamChunk(update.Text, false);
                }
            }

            messages.Add(accumulator.ToAssistantMessage());
            var functionCalls = accumulator.FunctionCalls;
            if (functionCalls.Count == 0)
            {
                finishReason = "stop";
                break;
            }

            finishReason = "tool_calls";
            await ExecuteFunctionCallsAsync(functionCalls, toolMap, messages, cancellationToken);
        }

        var lastUserMessage = GetLastUserMessage(request.ClientMessages);
        await _conversations.AppendMessagesAsync(
            conversation.Id,
            [
                ("user", lastUserMessage),
                ("assistant", assistantBuilder.ToString())
            ],
            cancellationToken);

        yield return new AgentStreamChunk(string.Empty, true, conversation.Id, finishReason);
    }

    private IReadOnlyList<AITool> CombineTools(IReadOnlyList<AITool> mcpTools)
    {
        var combined = new List<AITool>(mcpTools.Count + 8);
        combined.AddRange(mcpTools);
        combined.AddRange(_builtinTools.GetTools());
        return combined;
    }

    private ChatOptions CreateChatOptions(IReadOnlyList<AITool> tools) => new()
    {
        Tools = [.. tools],
        ToolMode = ChatToolMode.Auto,
        Temperature = (float?)_settings.Provider.Temperature,
        TopP = (float?)_settings.Provider.TopP
    };

    private Dictionary<string, AIFunction> BuildToolMap(IReadOnlyList<AITool> tools) =>
        tools
            .OfType<AIFunction>()
            .ToDictionary(static t => t.Name, static t => t, StringComparer.OrdinalIgnoreCase);

    private static List<FunctionCallContent> ExtractFunctionCalls(IEnumerable<ChatMessage> responseMessages) =>
        responseMessages
            .SelectMany(static m => m.Contents)
            .OfType<FunctionCallContent>()
            .Where(static c => !c.InformationalOnly)
            .ToList();

    private async Task ExecuteFunctionCallsAsync(
        IReadOnlyList<FunctionCallContent> functionCalls,
        Dictionary<string, AIFunction> toolMap,
        List<ChatMessage> messages,
        CancellationToken cancellationToken
    )
    {
        foreach (var call in functionCalls)
        {
            if (!toolMap.TryGetValue(call.Name, out var function))
            {
                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, $"Unknown tool '{call.Name}'.")]));
                continue;
            }

            var argsJson = JsonSerializer.Serialize(call.Arguments);
            if (!await _approval.ApproveAsync(call.Name, argsJson, cancellationToken))
            {
                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, "Tool execution denied by approval policy.")]));
                continue;
            }

            try
            {
                var result = await function.InvokeAsync(new AIFunctionArguments(call.Arguments), cancellationToken);
                var text = result?.ToString() ?? string.Empty;
                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, text)]));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Tool {ToolName} failed", call.Name);
                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, $"Tool error: {ex.Message}")]));
            }
        }
    }

    private async Task<List<ChatMessage>> BuildMessagesAsync(
        AgentRunRequest request,
        string conversationId,
        CancellationToken cancellationToken
    )
    {
        var messages = new List<ChatMessage>();
        var system = request.SystemPrompt ?? "You are a helpful assistant running in the Everywhere headless server.";
        var skillsSection = _skills.BuildPromptSection();
        if (!string.IsNullOrWhiteSpace(skillsSection))
        {
            system = $"{system}\n\n{skillsSection}";
        }

        messages.Add(new ChatMessage(ChatRole.System, system));

        if (!string.IsNullOrWhiteSpace(request.ConversationId))
        {
            var history = await _conversations.GetRecentMessagesAsync(conversationId, 40, cancellationToken);
            foreach (var row in history)
            {
                messages.Add(ToChatMessage(row.Role, row.Content));
            }

            var lastUser = GetLastUserMessage(request.ClientMessages);
            if (history.Count == 0 || !string.Equals(history[^1].Content, lastUser, StringComparison.Ordinal))
            {
                messages.Add(new ChatMessage(ChatRole.User, lastUser));
            }

            return messages;
        }

        foreach (var entry in request.ClientMessages)
        {
            if (string.Equals(entry.Role, "system", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            messages.Add(ToChatMessage(entry.Role, entry.Content));
        }

        return messages;
    }

    private static ChatMessage ToChatMessage(string role, string content) =>
        role.ToLowerInvariant() switch
        {
            "assistant" => new ChatMessage(ChatRole.Assistant, content),
            "system" => new ChatMessage(ChatRole.System, content),
            _ => new ChatMessage(ChatRole.User, content)
        };

    private static string GetLastUserMessage(IReadOnlyList<IncomingChatMessage> clientMessages)
    {
        for (var i = clientMessages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(clientMessages[i].Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                return clientMessages[i].Content;
            }
        }

        throw new InvalidOperationException("At least one user message is required.");
    }
}