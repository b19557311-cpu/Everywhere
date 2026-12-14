using System.Text.Json;
using System.Text.Json.Serialization;
using Everywhere.Server.Agent;
using Everywhere.Server.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace Everywhere.Server.Api;

public static class OpenAiEndpoints
{
    public static void MapOpenAiEndpoints(this WebApplication app)
    {
        app.MapGet("/v1/models", ListModels).RequireAuthorization();
        app.MapPost("/v1/chat/completions", ChatCompletions).RequireAuthorization();
    }

    private static IResult ListModels(ServerSettings settings)
    {
        var models = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(settings.Provider.ModelId))
        {
            models.Add(settings.Provider.ModelId);
        }

        foreach (var model in settings.Provider.AdditionalModelIds)
        {
            if (!string.IsNullOrWhiteSpace(model))
            {
                models.Add(model);
            }
        }

        var payload = new
        {
            @object = "list",
            data = models.Select(static id => new { id, @object = "model", created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), owned_by = "everywhere-server" })
        };
        return Results.Json(payload);
    }

    private static async Task<IResult> ChatCompletions(
        HttpRequest request,
        ServerAgentLoop agent,
        ServerSettings settings,
        CancellationToken cancellationToken
    )
    {
        var body = await JsonSerializer.DeserializeAsync<ChatCompletionRequest>(request.Body, cancellationToken: cancellationToken);
        if (body is null || body.Messages is not { Count: > 0 })
        {
            return Results.BadRequest(new { error = "messages are required" });
        }

        var userMessage = body.Messages.LastOrDefault(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase))?.ContentAsString();
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            return Results.BadRequest(new { error = "last user message is required" });
        }

        var systemPrompt = body.Messages.FirstOrDefault(static m => string.Equals(m.Role, "system", StringComparison.OrdinalIgnoreCase))?.ContentAsString();
        var conversationId = request.Headers.TryGetValue("X-Everywhere-Conversation-Id", out var header) ? header.ToString() : body.User;

        var runRequest = new AgentRunRequest(userMessage, conversationId, systemPrompt);
        var model = body.Model ?? settings.Provider.ModelId ?? "everywhere-server";

        if (body.Stream == true)
        {
            return Results.Stream(async stream =>
            {
                await foreach (var chunk in agent.StreamAsync(runRequest, cancellationToken))
                {
                    if (chunk.IsDone)
                    {
                        await WriteSseAsync(stream, "[DONE]");
                        break;
                    }

                    var payload = new ChatCompletionChunkResponse
                    {
                        Id = $"chatcmpl-{Guid.NewGuid():N}",
                        Model = model,
                        Choices =
                        [
                            new ChatCompletionChunkChoice
                            {
                                Index = 0,
                                Delta = new ChatCompletionDelta { Content = chunk.Delta }
                            }
                        ]
                    };
                    await WriteSseAsync(stream, JsonSerializer.Serialize(payload));
                }
            }, "text/event-stream");
        }

        var result = await agent.RunAsync(runRequest, cancellationToken);
        var completion = new ChatCompletionResponse
        {
            Id = $"chatcmpl-{Guid.NewGuid():N}",
            Model = model,
            Choices =
            [
                new ChatCompletionChoice
                {
                    Index = 0,
                    Message = new ChatCompletionResponseMessage { Role = "assistant", Content = result.AssistantMessage },
                    FinishReason = "stop"
                }
            ]
        };
        return Results.Json(completion);
    }

    private static async Task WriteSseAsync(Stream stream, string data)
    {
        var line = $"data: {data}\n\n";
        var bytes = System.Text.Encoding.UTF8.GetBytes(line);
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }
}

file sealed class ChatCompletionRequest
{
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("messages")]
    public List<ChatCompletionMessage>? Messages { get; set; }

    [JsonPropertyName("stream")]
    public bool? Stream { get; set; }

    [JsonPropertyName("user")]
    public string? User { get; set; }
}

file sealed class ChatCompletionMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("content")]
    public JsonElement? Content { get; set; }

    public string? ContentAsString()
    {
        if (Content is null)
        {
            return null;
        }

        return Content.Value.ValueKind switch
        {
            JsonValueKind.String => Content.Value.GetString(),
            JsonValueKind.Array => string.Join(
                '\n',
                Content.Value.EnumerateArray()
                    .Where(static e => e.TryGetProperty("type", out var type) && type.GetString() == "text")
                    .Select(static e => e.GetProperty("text").GetString())
                    .Where(static s => !string.IsNullOrWhiteSpace(s))),
            _ => Content.Value.ToString()
        };
    }
}

file sealed class ChatCompletionResponse
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("object")]
    public string Object { get; set; } = "chat.completion";

    [JsonPropertyName("created")]
    public long Created { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    [JsonPropertyName("choices")]
    public List<ChatCompletionChoice> Choices { get; set; } = [];
}

file sealed class ChatCompletionChoice
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("message")]
    public ChatCompletionResponseMessage Message { get; set; } = new();

    [JsonPropertyName("finish_reason")]
    public string FinishReason { get; set; } = "stop";
}

file sealed class ChatCompletionChunkResponse
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("object")]
    public string Object { get; set; } = "chat.completion.chunk";

    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    [JsonPropertyName("choices")]
    public List<ChatCompletionChunkChoice> Choices { get; set; } = [];
}

file sealed class ChatCompletionChunkChoice
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("delta")]
    public ChatCompletionDelta Delta { get; set; } = new();
}

file sealed class ChatCompletionDelta
{
    [JsonPropertyName("content")]
    public string? Content { get; set; }
}

file sealed class ChatCompletionResponseMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "assistant";

    [JsonPropertyName("content")]
    public string Content { get; set; } = "";
}