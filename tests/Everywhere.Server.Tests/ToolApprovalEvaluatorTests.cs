using Everywhere.Server.Configuration;
using Everywhere.Server.Security;

namespace Everywhere.Server.Tests;

public sealed class ToolApprovalEvaluatorTests
{
    [Test]
    public void Evaluate_WhenRuleMatches_ReturnsRuleDecision()
    {
        var settings = new ToolApprovalSettings
        {
            DefaultDecision = ToolApprovalDecision.RequireApproval,
            Rules =
            [
                new ToolApprovalRule { Pattern = "web_fetch", Decision = ToolApprovalDecision.AutoApprove },
                new ToolApprovalRule { Pattern = "run_shell", Decision = ToolApprovalDecision.Deny }
            ]
        };
        var evaluator = new ToolApprovalEvaluator(settings);

        Assert.That(evaluator.Evaluate("web_fetch"), Is.EqualTo(ToolApprovalDecision.AutoApprove));
        Assert.That(evaluator.Evaluate("run_shell"), Is.EqualTo(ToolApprovalDecision.Deny));
        Assert.That(evaluator.Evaluate("write_workspace_file"), Is.EqualTo(ToolApprovalDecision.RequireApproval));
    }

    [Test]
    public void Evaluate_WhenPatternUsesWildcard_MatchesPrefix()
    {
        var settings = new ToolApprovalSettings
        {
            Rules = [new ToolApprovalRule { Pattern = "mcp_*", Decision = ToolApprovalDecision.Allow }]
        };
        var evaluator = new ToolApprovalEvaluator(settings);

        Assert.That(evaluator.Evaluate("mcp_github__search"), Is.EqualTo(ToolApprovalDecision.Allow));
    }
}