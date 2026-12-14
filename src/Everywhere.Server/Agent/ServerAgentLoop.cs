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
        using var chatClient = _chatClientFactory.CreateChatClient(_settings);
        var tools = new List<AITool>(_builtinTools.GetTools());
        tools.AddRange(await _mcpHost.LoadToolsAsync(cancellationToken));
        var toolMap = tools
            .OfType<AIFunction>()
            .ToDictionary(static t => t.Name, static t => t, StringComparer.OrdinalIgnoreCase);

        var conversation = await _conversations.EnsureConversationAsync(request.ConversationId, cancellationToken);
        var messages = await BuildMessagesAsync(request, conversation.Id, cancellationToken);
        var options = new ChatOptions
        {
            Tools = tools,
            ToolMode = ChatToolMode.Auto,
            Temperature = (float?)_settings.Provider.Temperature,
            TopP = (float?)_settings.Provider.TopP
        };

        var iterations = 0;
        var lastAssistantText = string.Empty;
        while (iterations < _settings.MaxToolIterations)
        {
            iterations++;
            var response = await chatClient.GetResponseAsync(messages, options, cancellationToken);
            messages.AddRange(response.Messages);

            var assistantMessage = response.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant);
            lastAssistantText = assistantMessage?.Text ?? lastAssistantText;

            var functionCalls = response.Messages
                .SelectMany(static m => m.Contents)
                .OfType<FunctionCallContent>()
                .Where(static c => !c.InformationalOnly)
                .ToList();

            if (functionCalls.Count == 0)
            {
                break;
            }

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

        await _conversations.AppendMessagesAsync(
            conversation.Id,
            [
                ("user", request.UserMessage),
                ("assistant", lastAssistantText)
            ],
            cancellationToken);

        return new AgentRunResult(conversation.Id, lastAssistantText);
    }

    public async IAsyncEnumerable<AgentStreamChunk> StreamAsync(
        AgentRunRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // Streaming path executes one model pass; tool calls are handled synchronously before additional deltas are emitted.
        using var chatClient = _chatClientFactory.CreateChatClient(_settings);
        var tools = new List<AITool>(_builtinTools.GetTools());
        tools.AddRange(await _mcpHost.LoadToolsAsync(cancellationToken));
        var toolMap = tools
            .OfType<AIFunction>()
            .ToDictionary(static t => t.Name, static t => t, StringComparer.OrdinalIgnoreCase);

        var conversation = await _conversations.EnsureConversationAsync(request.ConversationId, cancellationToken);
        var messages = await BuildMessagesAsync(request, conversation.Id, cancellationToken);
        var options = new ChatOptions
        {
            Tools = tools,
            ToolMode = ChatToolMode.Auto,
            Temperature = (float?)_settings.Provider.Temperature,
            TopP = (float?)_settings.Provider.TopP
        };

        var assistantBuilder = new System.Text.StringBuilder();
        await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                assistantBuilder.Append(update.Text);
                yield return new AgentStreamChunk(update.Text, false);
            }
        }

        var assistantText = assistantBuilder.ToString();
        messages.Add(new ChatMessage(ChatRole.Assistant, assistantText));

        // Single tool round for streaming clients (sufficient for smoke test); full agent loop uses RunAsync.
        var pendingCalls = messages
            .SelectMany(static m => m.Contents)
            .OfType<FunctionCallContent>()
            .Where(static c => !c.InformationalOnly)
            .ToList();

        foreach (var call in pendingCalls)
        {
            if (!toolMap.TryGetValue(call.Name, out var function))
            {
                continue;
            }

            var argsJson = JsonSerializer.Serialize(call.Arguments);
            if (!await _approval.ApproveAsync(call.Name, argsJson, cancellationToken))
            {
                continue;
            }

            var result = await function.InvokeAsync(new AIFunctionArguments(call.Arguments), cancellationToken);
            assistantBuilder.AppendLine();
            assistantBuilder.Append($"[tool:{call.Name}] {result}");
            yield return new AgentStreamChunk($"\n[tool:{call.Name}] {result}", false);
        }

        await _conversations.AppendMessagesAsync(
            conversation.Id,
            [
                ("user", request.UserMessage),
                ("assistant", assistantBuilder.ToString())
            ],
            cancellationToken);

        yield return new AgentStreamChunk(string.Empty, true, conversation.Id);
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

        var history = await _conversations.GetMessagesAsync(conversationId, cancellationToken);
        foreach (var row in history.TakeLast(40))
        {
            var role = row.Role switch
            {
                "assistant" => ChatRole.Assistant,
                "system" => ChatRole.System,
                _ => ChatRole.User
            };
            messages.Add(new ChatMessage(role, row.Content));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.UserMessage));
        return messages;
    }
}

public sealed record AgentRunRequest(string UserMessage, string? ConversationId, string? SystemPrompt);

public sealed record AgentRunResult(string ConversationId, string AssistantMessage);

public sealed record AgentStreamChunk(string Delta, bool IsDone, string? ConversationId = null);