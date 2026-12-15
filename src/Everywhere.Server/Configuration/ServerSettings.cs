namespace Everywhere.Server.Configuration;

/// <summary>
/// Root configuration for the headless Everywhere server.
/// </summary>
public sealed class ServerSettings
{
    public const string SectionName = "EverywhereServer";

    /// <summary>
    /// Bearer token required on all routes except <c>/healthz</c>.
    /// </summary>
    public string? ApiToken { get; set; }

  /// <summary>
    /// Directory for SQLite and other persistent state.
    /// </summary>
    public string DataDirectory { get; set; } = "/data";

    /// <summary>
    /// Sandboxed directory for file read/write tools.
    /// </summary>
    public string WorkspaceDirectory { get; set; } = "/workspace";

    /// <summary>
    /// Optional extra roots scanned for SKILL.md files.
    /// </summary>
    public List<string> SkillRoots { get; set; } = [];

    public ProviderSettings Provider { get; set; } = new();

    public ToolSettings Tools { get; set; } = new();

    public ToolApprovalSettings ToolApproval { get; set; } = new();

    public McpSettings Mcp { get; set; } = new();

    /// <summary>
    /// When false, cloud gateway and telemetry integrations stay off.
    /// </summary>
    public bool EnableEverywhereCloud { get; set; }

    public bool EnableTelemetry { get; set; }

    public int RequestTimeoutSeconds { get; set; } = 300;

    public int MaxToolIterations { get; set; } = 32;
}

public sealed class ProviderSettings
{
    /// <summary>
    /// OpenAI-compatible chat completions schema id from <see cref="Everywhere.AI.ModelProviderSchema"/>.
    /// </summary>
    public string Schema { get; set; } = "OpenAI";

    public string? Endpoint { get; set; }

    public string? ModelId { get; set; } = "gpt-4o-mini";

    public string? ApiKeyEnvironmentVariable { get; set; } = "OPENAI_API_KEY";

    public double? Temperature { get; set; }

    public double? TopP { get; set; }

    /// <summary>
    /// Additional models exposed on <c>GET /v1/models</c>.
    /// </summary>
    public List<string> AdditionalModelIds { get; set; } = [];
}

public sealed class ToolSettings
{
    public bool EnableWebFetch { get; set; } = true;

    public bool EnableWorkspaceFiles { get; set; } = true;

    /// <summary>
    /// Shell execution is disabled unless explicitly enabled.
    /// </summary>
    public bool EnableShell { get; set; }

    public int WebFetchMaxBytes { get; set; } = 1_048_576;

    public int WorkspaceFileMaxBytes { get; set; } = 2_097_152;

    public int ShellTimeoutSeconds { get; set; } = 120;

    public string ShellWorkingDirectory { get; set; } = "/workspace";
}

public sealed class ToolApprovalSettings
{
    /// <summary>
    /// Default decision when no rule matches: Allow, AutoApprove, Deny, or RequireApproval.
    /// </summary>
    public ToolApprovalDecision DefaultDecision { get; set; } = ToolApprovalDecision.RequireApproval;

    public List<ToolApprovalRule> Rules { get; set; } = [];

    /// <summary>
    /// Optional HTTP endpoint notified when a tool requires explicit approval.
    /// </summary>
    public string? ApprovalWebhookUrl { get; set; }

    public int ApprovalTimeoutSeconds { get; set; } = 120;
}

public sealed class ToolApprovalRule
{
    public string Pattern { get; set; } = "*";

    public ToolApprovalDecision Decision { get; set; } = ToolApprovalDecision.AutoApprove;
}

public enum ToolApprovalDecision
{
    Allow,
    AutoApprove,
    Deny,
    RequireApproval,
}

public sealed class McpSettings
{
    public List<McpServerDefinition> Servers { get; set; } = [];
}

public sealed class McpServerDefinition
{
    public string Id { get; set; } = "";

    public string? Name { get; set; }

    /// <summary>
    /// <c>stdio</c> or <c>http</c>/<c>sse</c>.
    /// </summary>
    public string Transport { get; set; } = "stdio";

    public string? Command { get; set; }

    public List<string> Arguments { get; set; } = [];

    public Dictionary<string, string> Environment { get; set; } = new(StringComparer.Ordinal);

    public string? Url { get; set; }

    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}