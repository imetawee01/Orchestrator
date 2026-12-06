using Orchestrator.Core.Configuration;
using Orchestrator.Core.Policy;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class RoleFilterTests
{
    [Fact]
    public void Wildcard_allows_everyone()
    {
        var agents = new[]
        {
            new AgentOptions
            {
                Name = "knowledge",
                DisplayName = "K",
                Description = "d",
                Endpoint = "http://localhost/a",
                Auth = "none",
                Enabled = true,
                AllowedRoles = ["*"]
            }
        };

        RoleFilter.FilterEnabledForRoles(agents, ["contractor"]).Count.ShouldBe(1);
    }

    [Fact]
    public void Filters_by_role_and_enabled()
    {
        var agents = new[]
        {
            new AgentOptions
            {
                Name = "hr",
                DisplayName = "HR",
                Description = "d",
                Endpoint = "http://localhost/a",
                Auth = "none",
                Enabled = true,
                AllowedRoles = ["manager"]
            },
            new AgentOptions
            {
                Name = "off",
                DisplayName = "Off",
                Description = "d",
                Endpoint = "http://localhost/a",
                Auth = "none",
                Enabled = false,
                AllowedRoles = ["*"]
            }
        };

        RoleFilter.FilterEnabledForRoles(agents, ["employee"]).Count.ShouldBe(0);
        RoleFilter.FilterEnabledForRoles(agents, ["manager"]).Select(a => a.Name).ShouldBe(["hr"]);
    }
}
