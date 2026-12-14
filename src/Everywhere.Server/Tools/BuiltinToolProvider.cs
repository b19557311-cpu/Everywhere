using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Everywhere.Server.Configuration;
using Everywhere.Server.Skills;
using Microsoft.Extensions.AI;

namespace Everywhere.Server.Tools;

/// <summary>
/// Registers built-in server tools as MEAI functions.
/// </summary>
public sealed class BuiltinToolProvider
{
    private readonly ServerSettings _settings;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ServerSkillCatalog _skills;

    public BuiltinToolProvider(ServerSettings settings, IHttpClientFactory httpClientFactory, ServerSkillCatalog skills)
    {
        _settings = settings;
        _httpClientFactory = httpClientFactory;
        _skills = skills;
    }

    public IReadOnlyList<AITool> GetTools()
    {
        var tools = new List<AITool>();
        if (_settings.Tools.EnableWebFetch)
        {
            tools.Add(AIFunctionFactory.Create(WebFetchAsync, new AIFunctionFactoryOptions { Name = "web_fetch" }));
        }

        if (_settings.Tools.EnableWorkspaceFiles)
        {
            tools.Add(AIFunctionFactory.Create(ReadWorkspaceFileAsync, new AIFunctionFactoryOptions { Name = "read_workspace_file" }));
            tools.Add(AIFunctionFactory.Create(WriteWorkspaceFileAsync, new AIFunctionFactoryOptions { Name = "write_workspace_file" }));
        }

        tools.Add(AIFunctionFactory.Create(ReadSkillInstructionsAsync, new AIFunctionFactoryOptions { Name = "read_skill_instructions" }));

        if (_settings.Tools.EnableShell)
        {
            tools.Add(AIFunctionFactory.Create(RunShellAsync, new AIFunctionFactoryOptions { Name = "run_shell" }));
        }

        return tools;
    }

    [Description("Fetch a public HTTP(S) URL and return response body text.")]
    public async Task<string> WebFetchAsync(
        [Description("Absolute http or https URL.")] string url,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("Only absolute http(s) URLs are allowed.");
        }

        var client = _httpClientFactory.CreateClient(nameof(BuiltinToolProvider));
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var limit = _settings.Tools.WebFetchMaxBytes;
        var buffer = new byte[Math.Min(limit, 81920)];
        using var output = new MemoryStream(capacity: Math.Min(limit, 81920));
        while (output.Length < limit)
        {
            var toRead = (int)Math.Min(buffer.Length, limit - output.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
            {
                break;
            }

            output.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    [Description("Read a UTF-8 text file under the configured workspace directory.")]
    public async Task<string> ReadWorkspaceFileAsync(
        [Description("Relative path inside the workspace.")] string path,
        CancellationToken cancellationToken = default)
    {
        var fullPath = WorkspacePathPolicy.ResolvePath(_settings.WorkspaceDirectory, path);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Workspace file was not found.", path);
        }

        if (info.Length > _settings.Tools.WorkspaceFileMaxBytes)
        {
            throw new InvalidOperationException($"File exceeds maximum size of {_settings.Tools.WorkspaceFileMaxBytes} bytes.");
        }

        return await File.ReadAllTextAsync(fullPath, cancellationToken);
    }

    [Description("Write UTF-8 text to a file under the configured workspace directory.")]
    public async Task<string> WriteWorkspaceFileAsync(
        [Description("Relative path inside the workspace.")] string path,
        [Description("File contents.")] string content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = WorkspacePathPolicy.ResolvePath(_settings.WorkspaceDirectory, path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var bytes = Encoding.UTF8.GetBytes(content);
        if (bytes.Length > _settings.Tools.WorkspaceFileMaxBytes)
        {
            throw new InvalidOperationException($"Content exceeds maximum size of {_settings.Tools.WorkspaceFileMaxBytes} bytes.");
        }

        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken);
        return $"Wrote {bytes.Length} bytes to {path}";
    }

    [Description("Load the full SKILL.md body for a configured skill id.")]
    public Task<string> ReadSkillInstructionsAsync(
        [Description("Skill id from the catalog (folder name).")] string skillId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_skills.GetSkillBody(skillId));
    }

    [Description("Run a shell command in the workspace. Disabled unless explicitly enabled in server configuration.")]
    public async Task<string> RunShellAsync(
        [Description("Shell command to execute.")] string command,
        CancellationToken cancellationToken = default)
    {
        if (!_settings.Tools.EnableShell)
        {
            throw new InvalidOperationException("Shell tool is disabled.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = "/bin/bash",
            ArgumentList = { "-lc", command },
            WorkingDirectory = _settings.Tools.ShellWorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start shell process.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_settings.Tools.ShellTimeoutSeconds));
        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return $"exit={process.ExitCode}\nstdout:\n{stdout}\nstderr:\n{stderr}";
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            if (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Shell command timed out.");
            }

            throw;
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }
}