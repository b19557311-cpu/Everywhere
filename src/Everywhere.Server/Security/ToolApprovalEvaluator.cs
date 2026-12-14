using System.Text.RegularExpressions;
using Everywhere.Server.Configuration;

namespace Everywhere.Server.Security;

/// <summary>
/// Evaluates configured tool-approval rules against a tool name.
/// </summary>
public sealed partial class ToolApprovalEvaluator
{
    private readonly ToolApprovalSettings _settings;
    private readonly List<(Regex Pattern, ToolApprovalDecision Decision)> _compiledRules;

    public ToolApprovalEvaluator(ToolApprovalSettings settings)
    {
        _settings = settings;
        _compiledRules = settings.Rules
            .Select(rule => (BuildPattern(rule.Pattern), rule.Decision))
            .ToList();
    }

    /// <summary>
    /// Resolves the effective decision for a tool invocation.
    /// </summary>
    public ToolApprovalDecision Evaluate(string toolName)
    {
        foreach (var (pattern, decision) in _compiledRules)
        {
            if (pattern.IsMatch(toolName))
            {
                return decision;
            }
        }

        return _settings.DefaultDecision;
    }

    private static Regex BuildPattern(string pattern)
    {
        var trimmed = pattern.Trim();
        if (trimmed == "*" || trimmed.Length == 0)
        {
            return AllToolsRegex();
        }

        var regexBody = Regex.Escape(trimmed).Replace("\\*", ".*", StringComparison.Ordinal);
        return new Regex($"^{regexBody}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    [GeneratedRegex("^.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AllToolsRegex();
}