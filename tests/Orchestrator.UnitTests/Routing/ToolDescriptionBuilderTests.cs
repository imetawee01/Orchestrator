using Orchestrator.Core.Configuration;
using Orchestrator.Core.Routing;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class ToolDescriptionBuilderTests
{
    [Fact]
    public void Build_uses_fixed_template_from_fields()
    {
        var agent = new AgentOptions
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "Answers policy questions. Read-only.",
            UseWhen = ["what is the policy on ...", "how do I ..."],
            DoNotUseWhen = ["creating tickets"]
        };

        var description = ToolDescriptionBuilder.Build(agent);

        description.ShouldContain("Answers policy questions. Read-only.");
        description.ShouldContain("Use when: what is the policy on ...; how do I ...");
        description.ShouldContain("Do not use when: creating tickets");
    }
}
