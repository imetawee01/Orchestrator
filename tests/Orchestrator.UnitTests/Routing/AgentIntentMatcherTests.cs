using Orchestrator.Core.Configuration;
using Orchestrator.Core.Routing;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class AgentIntentMatcherTests
{
    [Theory]
    [InlineData("I NEED TO RAISE A TICKET")]
    [InlineData("I HAVE A PROBLEM WITH MY LAPTOP IT IS FREEZING")]
    [InlineData("open a support ticket for network outage")]
    public void Matches_tickets_for_it_support_requests(string message)
    {
        var agents = SampleAgents();
        AgentIntentMatcher.Match(message, agents)!.Name.ShouldBe("tickets");
    }

    [Theory]
    [InlineData("What is the remote work policy?")]
    [InlineData("Find the document about expense reimbursement")]
    [InlineData("ما هي سياسة العمل عن بعد؟")]
    [InlineData("ما تعريف التصور")]
    public void Matches_knowledge_for_document_questions(string message)
    {
        var agents = SampleAgents();
        AgentIntentMatcher.Match(message, agents)!.Name.ShouldBe("knowledge");
    }

    [Fact]
    public void Open_arabic_definition_defaults_to_knowledge()
    {
        var agents = SampleAgents();
        AgentIntentMatcher.Match("ما تعريف التصور", agents)!.Name.ShouldBe("knowledge");
    }

    [Fact]
    public void Returns_null_for_pure_chitchat_without_question_shape()
    {
        var agents = SampleAgents();
        AgentIntentMatcher.Match("lol ok thanks", agents).ShouldBeNull();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("نعم")]
    [InlineData("yes")]
    [InlineData("cancel")]
    public void Wizard_replies_are_sticky_continuations(string message)
    {
        AgentIntentMatcher.ShouldContinueSticky(message, ["yes", "نعم", "confirm"]).ShouldBeTrue();
    }

    [Theory]
    [InlineData("What is the remote work policy?")]
    [InlineData("I need a document about leave")]
    public void Full_questions_are_not_tickets_sticky_continuations(string message)
    {
        AgentIntentMatcher.ShouldContinueSticky(message, ["yes", "نعم"], "tickets").ShouldBeFalse();
    }

    [Fact]
    public void Knowledge_sticky_keeps_arabic_follow_up()
    {
        var agents = SampleAgents();
        AgentIntentMatcher
            .ShouldContinueSticky("الفرق بين التصور والتصديق", ["yes", "نعم"], "knowledge", agents)
            .ShouldBeTrue();
        AgentIntentMatcher.Match("الفرق بين التصور والتصديق", agents)!.Name.ShouldBe("knowledge");
        AgentIntentMatcher
            .ShouldContinueSticky("أعطني مثالاً آخر", ["yes", "نعم"], "knowledge", agents)
            .ShouldBeTrue();
        AgentIntentMatcher.Resolve("أعطني مثالاً آخر", agents, "knowledge").Kind
            .ShouldBe(IntentKind.None);
    }

    [Fact]
    public void Knowledge_sticky_yields_when_user_switches_to_tickets()
    {
        var agents = SampleAgents();
        AgentIntentMatcher
            .ShouldContinueSticky("I need to raise a ticket for my laptop", ["yes"], "knowledge", agents)
            .ShouldBeFalse();
        AgentIntentMatcher
            .ShouldContinueSticky("اللاب بيعمل freeze", ["yes", "نعم"], "knowledge", agents)
            .ShouldBeFalse();
        AgentIntentMatcher.Match("اللاب بيعمل freeze", agents)!.Name.ShouldBe("tickets");
    }

    [Fact]
    public void Translate_follow_up_is_rewrite_not_sticky_knowledge()
    {
        AgentIntentMatcher.IsConversationRewrite("can you translate the last request into Arabic")
            .ShouldBeTrue();
        AgentIntentMatcher.IsConversationRewrite("translate it").ShouldBeTrue();
        AgentIntentMatcher
            .ShouldContinueSticky("can you translate the last request into Arabic", ["yes"], "knowledge")
            .ShouldBeFalse();

        var cleaned = AgentIntentMatcher.SanitizeRewriteOutput(
            "بالطبع 隐去部分中 إدارة البيانات 文内容以保持一致性",
            "translate into Arabic");
        cleaned.ShouldNotContain("隐");
        cleaned.ShouldContain("إدارة");

        var (system, user) = AgentIntentMatcher.BuildRewriteMessages(
            "can you translate the last request into Arabic",
            "1. **Document Name:** Corporate Technology Policy");
        system.ShouldContain("translator");
        user.ShouldBe("1. **Document Name:** Corporate Technology Policy");
        user.ShouldNotContain("can you translate");

        var history = new List<Orchestrator.Core.Sessions.ChatTurn>
        {
            new("assistant", "1. **Document Name:** Corporate Technology Policy\n2. **Version:** 01", DateTimeOffset.UtcNow),
            new("assistant", "يمكن ترجمة طلب المستخدم إلى اللغة العربية كالتالي:\nيمكنك ترجمة الطلب الأخير إلى اللغة العربية.", DateTimeOffset.UtcNow)
        };
        AgentIntentMatcher.FindContentForRewrite(history)
            .ShouldContain("Corporate Technology Policy");
    }

    private static List<AgentOptions> SampleAgents() =>
    [
        new()
        {
            Name = "knowledge",
            DisplayName = "Knowledge",
            Description = "Company documents and policies (RAG)",
            Endpoint = "http://localhost/knowledge",
            Auth = "none",
            Enabled = true,
            UseWhen = ["policy", "procedure", "document", "وثيقة", "سياسة"],
            Examples = ["What is the remote work policy?", "Find the document about expense reimbursement"],
            AllowedRoles = ["*"]
        },
        new()
        {
            Name = "tickets",
            DisplayName = "Tickets",
            Description = "IT and support tickets",
            Endpoint = "http://localhost/tickets",
            Auth = "none",
            Enabled = true,
            UseWhen = ["ticket", "laptop"],
            Examples = ["My laptop will not turn on"],
            AllowedRoles = ["*"]
        }
    ];
}
