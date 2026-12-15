using System.Runtime.CompilerServices;
using Everywhere.Server.Agent;
using Everywhere.Server.Configuration;
using Everywhere.Server.Harness;
using Everywhere.Server.Mcp;
using Everywhere.Server.Persistence;
using Everywhere.Server.Skills;
using Everywhere.Server.Security;
using Everywhere.Server.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Everywhere.Server.Tests;

public sealed class ServerAgentLoopStreamingToolTests
{
    [Test]
    public async Task StreamAsync_WhenModelReturnsToolCall_ExecutesToolAndCompletes()
    {
        var workspace = Path.Combine(Path.GetTempPath(), $"ew-stream-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspace);
        await File.WriteAllTextAsync(Path.Combine(workspace, "marker.txt"), "ok");

        var dbPath = Path.Combine(Path.GetTempPath(), $"ew-stream-db-{Guid.NewGuid():N}.db");
        var settings = new ServerSettings
        {
            WorkspaceDirectory = workspace,
            DataDirectory = Path.GetDirectoryName(dbPath)!,
            MaxToolIterations = 4,
            Provider = new ProviderSettings
            {
                Schema = "OpenAI",
                Endpoint = "http://127.0.0.1:1",
                ModelId = "test-model"
            },
            ToolApproval = new ToolApprovalSettings
            {
                DefaultDecision = ToolApprovalDecision.AutoApprove
            }
        };

        var services = new ServiceCollection();
        services.AddDbContext<ServerDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        services.AddScoped<ConversationRepository>();
        services.AddSingleton(settings);
        services.AddSingleton<IHttpClientFactory, NullHttpClientFactory>();
        services.AddLogging(static b => b.SetMinimumLevel(LogLevel.None));
        services.AddSingleton<HeadlessChatClientFactory, ToolCallingChatClientFactory>();
        services.AddSingleton<ServerSkillCatalog>();
        services.AddSingleton(new ToolApprovalEvaluator(settings.ToolApproval));
        services.AddScoped<BuiltinToolProvider>();
        services.AddScoped<ServerMcpHost>();
        services.AddScoped<ToolApprovalBroker>();
        services.AddScoped<ServerAgentLoop>();

        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ServerDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        await using var runScope = provider.CreateAsyncScope();
        var loop = runScope.ServiceProvider.GetRequiredService<ServerAgentLoop>();
        var request = new AgentRunRequest(
            "test-model",
            null,
            null,
            [new IncomingChatMessage("user", "list files")]);

        var chunks = new List<AgentStreamChunk>();
        await foreach (var chunk in loop.StreamAsync(request, CancellationToken.None))
        {
            chunks.Add(chunk);
        }

        Assert.That(chunks.Any(static c => c.IsDone), Is.True);
        Assert.That(chunks.Last().FinishReason, Is.EqualTo("stop"));
        Assert.That(string.Join("", chunks.Where(static c => !c.IsDone).Select(static c => c.Delta)), Does.Contain("done-after-tool"));

        Directory.Delete(workspace, recursive: true);
        File.Delete(dbPath);
    }

    private sealed class ToolCallingChatClientFactory : HeadlessChatClientFactory
    {
        public ToolCallingChatClientFactory(IHttpClientFactory httpClientFactory)
            : base(httpClientFactory, NullLoggerFactory.Instance)
        {
        }

        public override IChatClient CreateChatClient(ServerSettings settings, string modelId) =>
            new ScriptedStreamingChatClient();
    }

    private sealed class ScriptedStreamingChatClient : IChatClient, IDisposable
    {
        private int _streamPass;

        public void Dispose()
        {
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "unused")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _ = messages;
            _ = options;
            if (_streamPass++ == 0)
            {
                yield return new ChatResponseUpdate(
                    ChatRole.Assistant,
                    [new FunctionCallContent("call-test", "list_workspace_files")
                    {
                        Arguments = new Dictionary<string, object?> { ["path"] = "." }
                    }]);
                yield break;
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, "done-after-tool");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
    }

    private sealed class NullHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}