using Everywhere.Server.Configuration;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace Everywhere.Server.Mcp;

/// <summary>
/// Connects configured MCP servers and exposes their tools as MEAI functions.
/// </summary>
public sealed class ServerMcpHost : IAsyncDisposable
{
    private readonly ServerSettings _settings;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ServerMcpHost> _logger;
    private readonly List<McpClientHolder> _clients = [];

    public ServerMcpHost(
        ServerSettings settings,
        IHttpClientFactory httpClientFactory,
        ILoggerFactory loggerFactory,
        ILogger<ServerMcpHost> logger
    )
    {
        _settings = settings;
        _httpClientFactory = httpClientFactory;
        _loggerFactory = loggerFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AITool>> LoadToolsAsync(CancellationToken cancellationToken)
    {
        await DisposeAsync();
        var tools = new List<AITool>();
        foreach (var server in _settings.Mcp.Servers)
        {
            if (string.IsNullOrWhiteSpace(server.Id))
            {
                continue;
            }

            try
            {
                var client = await ConnectAsync(server, cancellationToken);
                _clients.Add(client);
                var listed = await client.Client.ListToolsAsync(cancellationToken: cancellationToken);
                foreach (var tool in listed)
                {
                    var qualifiedName = $"{server.Id}__{tool.Name}";
                    tools.Add(tool.WithName(qualifiedName));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to connect MCP server {ServerId}", server.Id);
            }
        }

        return tools;
    }

    private async Task<McpClientHolder> ConnectAsync(McpServerDefinition server, CancellationToken cancellationToken)
    {
        if (string.Equals(server.Transport, "stdio", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(server.Command))
            {
                throw new InvalidOperationException($"MCP server '{server.Id}' is missing Command.");
            }

            var options = new StdioClientTransportOptions
            {
                Name = server.Name ?? server.Id,
                Command = server.Command,
                Arguments = server.Arguments?.ToArray() ?? [],
                EnvironmentVariables = server.Environment.Count == 0
                    ? null
                    : server.Environment.ToDictionary(static p => p.Key, static p => (string?)p.Value)
            };
            var transport = new StdioClientTransport(options, _loggerFactory);
            var client = await McpClient.CreateAsync(transport, loggerFactory: _loggerFactory, cancellationToken: cancellationToken);
            return new McpClientHolder(client);
        }

        if (string.IsNullOrWhiteSpace(server.Url))
        {
            throw new InvalidOperationException($"MCP server '{server.Id}' is missing Url.");
        }

        var httpOptions = new HttpClientTransportOptions
        {
            Name = server.Name ?? server.Id,
            Endpoint = new Uri(server.Url, UriKind.Absolute),
            AdditionalHeaders = server.Headers.Count == 0
                ? null
                : new Dictionary<string, string>(server.Headers, StringComparer.OrdinalIgnoreCase)
        };
        var httpTransport = new HttpClientTransport(
            httpOptions,
            _httpClientFactory.CreateClient($"mcp-{server.Id}"),
            _loggerFactory,
            ownsHttpClient: true);
        var mcpClient = await McpClient.CreateAsync(httpTransport, loggerFactory: _loggerFactory, cancellationToken: cancellationToken);
        return new McpClientHolder(mcpClient);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var holder in _clients)
        {
            await holder.DisposeAsync();
        }

        _clients.Clear();
    }

    private sealed class McpClientHolder(McpClient client) : IAsyncDisposable
    {
        public McpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
        }
    }
}