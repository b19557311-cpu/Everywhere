using Everywhere.Server.Agent;
using Microsoft.Extensions.AI;

namespace Everywhere.Server.Tests;

public sealed class StreamingResponseAccumulatorTests
{
    [Test]
    public void ToAssistantMessage_WhenFunctionCallUpdatesAccumulated_IncludesFunctionCalls()
    {
        var accumulator = new StreamingResponseAccumulator();
        var call = new FunctionCallContent("call-1", "list_workspace_files")
        {
            Arguments = new Dictionary<string, object?> { ["path"] = "." }
        };
        accumulator.Add(new ChatResponseUpdate(ChatRole.Assistant, [call]));

        var message = accumulator.ToAssistantMessage();

        Assert.That(message.Contents.OfType<FunctionCallContent>().Select(static c => c.Name), Does.Contain("list_workspace_files"));
    }
}