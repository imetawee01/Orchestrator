using Orchestrator.Core.Routing;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class PromptRendererTests
{
    [Fact]
    public void Render_fills_known_placeholders()
    {
        var values = PromptRenderer.BuildValues(
            assistantName: "Employee Assistant",
            assistantDescription: "Helps with policies",
            today: new DateOnly(2026, 11, 22),
            employeeDisplayName: "Sara",
            employeeRoles: ["employee", "manager"],
            remainingQuota: 3,
            outOfScopeReply: "Out of scope");

        var rendered = PromptRenderer.Render(
            "You are {{assistant_name}}. {{assistant_description}} Today {{today}}. Hi {{employee_display_name}}. Roles {{employee_roles}}. Left {{remaining_quota}}. Else {{out_of_scope_reply}}",
            values);

        rendered.ShouldBe(
            "You are Employee Assistant. Helps with policies Today 2026-11-22. Hi Sara. Roles employee, manager. Left 3. Else Out of scope");
    }

    [Fact]
    public void Render_leaves_unknown_placeholders()
    {
        PromptRenderer.Render("{{unknown}}", new Dictionary<string, string>()).ShouldBe("{{unknown}}");
    }
}
