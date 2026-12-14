using System.ClientModel;
using System.ClientModel.Primitives;
using Anthropic;
using Anthropic.Core;
using Everywhere.AI;
using Everywhere.Server.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using OpenAI;
using OpenAI.Chat;

namespace Everywhere.Server.Harness;

/// <summary>
/// Builds MEAI <see cref="IChatClient"/> instances using the same provider families as
/// <c>Everywhere.Core/Harness/Sessions</c>, configured for headless deployment.
/// </summary>
public class HeadlessChatClientFactory(
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory
)
{
    public virtual IChatClient CreateChatClient(ServerSettings settings, string modelId)
    {
        var provider = settings.Provider;
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new InvalidOperationException("Model id is not configured.");
        }

        if (!Enum.TryParse<ModelProviderSchema>(provider.Schema, ignoreCase: true, out var schema))
        {
            throw new InvalidOperationException($"Unknown provider schema '{provider.Schema}'.");
        }

        var apiKey = ResolveApiKey(provider);
        var endpoint = ResolveEndpoint(schema, provider);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(settings.RequestTimeoutSeconds, 1, 24 * 60 * 60));
        var client = httpClientFactory.CreateClient(nameof(HeadlessChatClientFactory));
        client.Timeout = timeout;
        client.BaseAddress = new Uri(endpoint, UriKind.Absolute);

        return schema switch
        {
            ModelProviderSchema.OpenAI or ModelProviderSchema.Mistral =>
                CreateOpenAiCompatibleChatClient(client, modelId, apiKey, loggerFactory),
            ModelProviderSchema.OpenAIResponses =>
                throw new NotSupportedException(
                    "OpenAI Responses API is not supported by the headless server. Use Provider.Schema=OpenAI or an OpenAI-compatible chat-completions endpoint."),
            ModelProviderSchema.Anthropic =>
                CreateAnthropicChatClient(client, modelId, apiKey, endpoint),
            ModelProviderSchema.Ollama =>
                new OllamaApiClient(client, modelId),
            ModelProviderSchema.Google or ModelProviderSchema.GoogleInteractions =>
                throw new NotSupportedException(
                    "Native Gemini sessions are not enabled in the headless server yet. " +
                    "Use an OpenAI-compatible proxy (OpenRouter, etc.) or set Provider.Schema to OpenAI."),
            _ => throw new NotSupportedException($"Provider schema '{schema}' is not supported by the headless server.")
        };
    }

    private static string ResolveApiKey(ProviderSettings provider)
    {
        if (string.IsNullOrWhiteSpace(provider.ApiKeyEnvironmentVariable))
        {
            return string.Empty;
        }

        return Environment.GetEnvironmentVariable(provider.ApiKeyEnvironmentVariable) ?? string.Empty;
    }

    private static string ResolveEndpoint(ModelProviderSchema schema, ProviderSettings provider)
    {
        if (!string.IsNullOrWhiteSpace(provider.Endpoint))
        {
            return schema.NormalizeEndpoint(provider.Endpoint) ??
                   throw new InvalidOperationException("Provider endpoint is invalid.");
        }

        return schema.GetDefaultEndpoint();
    }

    private static IChatClient CreateOpenAiCompatibleChatClient(
        HttpClient httpClient,
        string modelId,
        string? apiKey,
        ILoggerFactory loggerFactory
    )
    {
        AuthenticationPolicy authenticationPolicy = string.IsNullOrWhiteSpace(apiKey)
            ? new NoneAuthenticationPolicy()
            : ApiKeyAuthenticationPolicy.CreateBearerAuthorizationPolicy(new ApiKeyCredential(apiKey));

        var chatClient = new ChatClient(
            modelId,
            authenticationPolicy,
            new OpenAIClientOptions
            {
                Endpoint = httpClient.BaseAddress,
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(httpClient)
            });

        return chatClient.AsIChatClient();
    }

    private static IChatClient CreateAnthropicChatClient(HttpClient httpClient, string modelId, string? apiKey, string endpoint)
    {
        return new AnthropicClient(new ClientOptions
        {
            ApiKey = apiKey,
            BaseUrl = endpoint,
            HttpClient = httpClient,
            Timeout = httpClient.Timeout,
            MaxRetries = 0
        }).AsIChatClient(modelId);
    }

    private sealed class NoneAuthenticationPolicy : AuthenticationPolicy
    {
        public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) =>
            ProcessNext(message, pipeline, currentIndex);

        public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) =>
            ProcessNextAsync(message, pipeline, currentIndex);
    }
}