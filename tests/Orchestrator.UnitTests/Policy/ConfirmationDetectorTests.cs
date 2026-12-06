using Orchestrator.Core.Policy;
using Shouldly;

namespace Orchestrator.UnitTests.Policy;

public sealed class ConfirmationDetectorTests
{
    private static readonly string[] Words = ["yes", "confirm", "نعم", "موافق"];

    [Theory]
    [InlineData("yes")]
    [InlineData("YES")]
    [InlineData(" نعم ")]
    [InlineData("موافق")]
    public void Detects_confirm_words(string message)
    {
        ConfirmationDetector.IsConfirmation(message, Words, out var actionId).ShouldBeTrue();
        actionId.ShouldBeNull();
    }

    [Fact]
    public void Detects_confirm_button_payload()
    {
        ConfirmationDetector.IsConfirmation(
            """{"confirm_action_id":"a1"}""",
            Words,
            out var actionId).ShouldBeTrue();
        actionId.ShouldBe("a1");
    }

    [Theory]
    [InlineData("yes please create it")]
    [InlineData("maybe")]
    [InlineData("")]
    public void Rejects_non_confirmations(string message)
    {
        ConfirmationDetector.IsConfirmation(message, Words, out _).ShouldBeFalse();
    }
}
