using Orchestrator.Core.Configuration;
using Orchestrator.Core.Masking;
using Shouldly;

namespace Orchestrator.UnitTests.Masking;

public sealed class MaskingServiceTests
{
    [Fact]
    public void Masks_saudi_national_id_and_card_number()
    {
        var service = new MaskingService(
        [
            new MaskPatternOptions
            {
                Name = "saudi_national_id",
                Regex = @"\b[12]\d{9}\b",
                ReplaceWith = "[ID]"
            },
            new MaskPatternOptions
            {
                Name = "card_number",
                Regex = @"\b(?:\d[ -]?){13,19}\b",
                ReplaceWith = "[CARD]"
            }
        ]);

        var input = "My ID is 1234567890 and card 4111 1111 1111 1111 please help";
        var masked = service.Mask(input);

        masked.ShouldContain("[ID]");
        masked.ShouldContain("[CARD]");
        masked.ShouldNotContain("1234567890");
        masked.ShouldNotContain("4111");
    }

    [Fact]
    public void Leaves_text_without_matches()
    {
        var service = new MaskingService(
        [
            new MaskPatternOptions { Name = "id", Regex = @"\b[12]\d{9}\b", ReplaceWith = "[ID]" }
        ]);

        service.Mask("hello world").ShouldBe("hello world");
    }
}
