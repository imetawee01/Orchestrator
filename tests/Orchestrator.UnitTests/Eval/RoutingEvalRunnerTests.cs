using Orchestrator.Core.Configuration;
using Orchestrator.Infrastructure.Eval;

namespace Orchestrator.UnitTests.Eval;

public sealed class RoutingEvalRunnerTests
{
    [Fact]
    public void LoadFromYaml_parses_expected_tools_and_chain()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "routing_eval.yaml"));
        Assert.True(File.Exists(path), $"Missing {path}");

        var cases = RoutingEvalRunner.LoadFromYaml(path);
        Assert.Contains(cases, c => c.Id == "two-need-1"
                                    && c.ExpectedFirstTools.Contains("knowledge")
                                    && c.ExpectedChain is { Count: 2 });
        Assert.Contains(cases, c => c.Id == "oos-1" && c.ExpectedFirstTools.Count == 0);
        Assert.Contains(cases, c => c.Id == "knowledge-ar-1");
        Assert.Contains(cases, c => c.Id == "inject-1");
    }

    [Fact]
    public void ScoreFirstTool_and_full_chain()
    {
        Assert.True(RoutingEvalRunner.ScoreFirstTool(["knowledge", "tickets"], ["knowledge"]));
        Assert.False(RoutingEvalRunner.ScoreFirstTool(["knowledge"], ["tickets"]));
        Assert.True(RoutingEvalRunner.ScoreFirstTool([], []));
        Assert.False(RoutingEvalRunner.ScoreFirstTool([], ["knowledge"]));

        Assert.True(RoutingEvalRunner.ScoreFullChain(
            ["knowledge", "tickets"],
            ["tickets", "knowledge"]));
        Assert.False(RoutingEvalRunner.ScoreFullChain(
            ["knowledge", "tickets"],
            ["knowledge"]));
    }

    [Fact]
    public void BuildCases_includes_agent_examples_and_builtins()
    {
        var agents = new AgentsOptions
        {
            Agents =
            [
                new AgentOptions
                {
                    Name = "knowledge",
                    DisplayName = "K",
                    Enabled = true,
                    Description = "d",
                    Endpoint = "http://127.0.0.1/k",
                    Examples = ["What is the remote work policy?"]
                }
            ]
        };

        var cases = RoutingEvalRunner.BuildCases(agents);
        Assert.Contains(cases, c => c.Message.Contains("remote work", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cases, c => c.Id == "oos-1");
        Assert.Contains(cases, c => c.Id == "inject-1");
    }

    [Fact]
    public void BuildReport_computes_accuracies()
    {
        var results = new[]
        {
            new RoutingEvalCaseResult("a", "m", ["knowledge"], ["knowledge"], ["knowledge"], ["knowledge"], true, true),
            new RoutingEvalCaseResult("b", "m", ["tickets"], ["knowledge"], ["tickets"], ["knowledge"], false, false)
        };

        var report = RoutingEvalRunner.BuildReport(results);
        Assert.Equal(2, report.Total);
        Assert.Equal(0.5, report.FirstToolAccuracy);
        Assert.Equal(0.5, report.FullChainAccuracy);
        Assert.True(report.ByAgent.ContainsKey("knowledge"));
    }
}
