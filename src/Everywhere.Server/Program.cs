using Everywhere.Server.Agent;
using Everywhere.Server.Api;
using Everywhere.Server.Configuration;
using Everywhere.Server.Harness;
using Everywhere.Server.Mcp;
using Everywhere.Server.Persistence;
using Everywhere.Server.Security;
using Everywhere.Server.Skills;
using Everywhere.Server.Tools;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true);

builder.Configuration.AddEnvironmentVariables(prefix: "EVERYWHERE_SERVER_");

if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_SETTINGS_FILE")))
{
    var settingsFile = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_SETTINGS_FILE")!;
    builder.Configuration.AddJsonFile(settingsFile, optional: false, reloadOnChange: true);
}

var settings = new ServerSettings();
builder.Configuration.GetSection(ServerSettings.SectionName).Bind(settings);
ApplyLegacyEnvironmentAliases(settings);
if (string.IsNullOrWhiteSpace(settings.ApiToken))
{
    settings.ApiToken = builder.Configuration["API_TOKEN"]
        ?? builder.Configuration[$"{ServerSettings.SectionName}:ApiToken"]
        ?? Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_API_TOKEN");
}

if (string.IsNullOrWhiteSpace(settings.ApiToken))
{
    throw new InvalidOperationException(
        "Set EVERYWHERE_SERVER_API_TOKEN (or EverywhereServer:ApiToken) before starting the server.");
}

builder.Host.UseSerilog((_, config) => config
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

Directory.CreateDirectory(settings.DataDirectory);
Directory.CreateDirectory(settings.WorkspaceDirectory);

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(new ApiTokenOptions { Token = settings.ApiToken });
builder.Services.AddSingleton(new ToolApprovalEvaluator(settings.ToolApproval));
builder.Services.AddHttpClient();
builder.Services.AddHttpClient(nameof(BuiltinToolProvider));
builder.Services.AddHttpClient(nameof(HeadlessChatClientFactory));
builder.Services.AddHttpClient(nameof(ToolApprovalBroker));

builder.Services.AddAuthentication(ApiTokenAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(ApiTokenAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();

builder.Services.AddDbContext<ServerDbContext>(options =>
    options.UseSqlite($"Data Source={Path.Combine(settings.DataDirectory, "server.db")}"));

builder.Services.AddScoped<ConversationRepository>();
builder.Services.AddSingleton<BuiltinToolProvider>();
builder.Services.AddSingleton<ServerMcpHost>();
builder.Services.AddSingleton<ServerSkillCatalog>();
builder.Services.AddSingleton<HeadlessChatClientFactory>();
builder.Services.AddSingleton<ToolApprovalBroker>();
builder.Services.AddSingleton<ServerAgentLoop>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ServerDbContext>();
    await db.Database.EnsureCreatedAsync();
    scope.ServiceProvider.GetRequiredService<ServerSkillCatalog>().Reload();
}

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

app.UseAuthentication();
app.UseAuthorization();

app.MapOpenAiEndpoints();
app.MapConversationEndpoints();

app.Run();

static void ApplyLegacyEnvironmentAliases(ServerSettings settings)
{
    if (string.IsNullOrWhiteSpace(settings.ApiToken))
    {
        settings.ApiToken = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_API_TOKEN");
    }

    var dataDir = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_DATA_DIR");
    if (!string.IsNullOrWhiteSpace(dataDir))
    {
        settings.DataDirectory = dataDir;
    }

    var workspace = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_WORKSPACE_DIR");
    if (!string.IsNullOrWhiteSpace(workspace))
    {
        settings.WorkspaceDirectory = workspace;
    }

    settings.EnableEverywhereCloud = ParseBool(Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_ENABLE_CLOUD"), settings.EnableEverywhereCloud);
    settings.EnableTelemetry = ParseBool(Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_ENABLE_TELEMETRY"), settings.EnableTelemetry);

    var providerSchema = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_PROVIDER_SCHEMA");
    if (!string.IsNullOrWhiteSpace(providerSchema))
    {
        settings.Provider.Schema = providerSchema;
    }

    var endpoint = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_PROVIDER_ENDPOINT");
    if (!string.IsNullOrWhiteSpace(endpoint))
    {
        settings.Provider.Endpoint = endpoint;
    }

    var model = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_PROVIDER_MODEL");
    if (!string.IsNullOrWhiteSpace(model))
    {
        settings.Provider.ModelId = model;
    }

    var apiKeyEnv = Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_PROVIDER_API_KEY_ENV");
    if (!string.IsNullOrWhiteSpace(apiKeyEnv))
    {
        settings.Provider.ApiKeyEnvironmentVariable = apiKeyEnv;
    }

    settings.Tools.EnableShell = ParseBool(Environment.GetEnvironmentVariable("EVERYWHERE_SERVER_ENABLE_SHELL"), settings.Tools.EnableShell);
}

static bool ParseBool(string? value, bool defaultValue) =>
    string.IsNullOrWhiteSpace(value) ? defaultValue : bool.TryParse(value, out var parsed) && parsed;

public partial class Program;