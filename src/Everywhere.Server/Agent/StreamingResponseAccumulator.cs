using Microsoft.Extensions.AI;

namespace Everywhere.Server.Agent;

/// <summary>
/// Collects streamed MEAI updates into text and completed function calls.
/// </summary>
internal sealed class StreamingResponseAccumulator
{
    private readonly List<FunctionCallContent> _functionCalls = [];
    private readonly Dictionary<string, FunctionCallContent> _callsById = new(StringComparer.Ordinal);
    private readonly System.Text.StringBuilder _text = new();

    public void Add(ChatResponseUpdate update)
    {
        if (!string.IsNullOrEmpty(update.Text))
        {
            _text.Append(update.Text);
        }

        foreach (var content in update.Contents)
        {
            if (content is FunctionCallContent { InformationalOnly: false } call)
            {
                if (string.IsNullOrEmpty(call.CallId))
                {
                    _functionCalls.Add(call);
                    continue;
                }

                if (!_callsById.ContainsKey(call.CallId))
                {
                    _callsById[call.CallId] = call;
                    _functionCalls.Add(call);
                }
            }
            else if (content is TextContent { Text.Length: > 0 } text)
            {
                _text.Append(text.Text);
            }
        }
    }

    public string Text => _text.ToString();

    public IReadOnlyList<FunctionCallContent> FunctionCalls => _functionCalls;

    public ChatMessage ToAssistantMessage()
    {
        var contents = new List<AIContent>();
        if (_text.Length > 0)
        {
            contents.Add(new TextContent(_text.ToString()));
        }

        contents.AddRange(_functionCalls);
        return new ChatMessage(ChatRole.Assistant, contents);
    }
}