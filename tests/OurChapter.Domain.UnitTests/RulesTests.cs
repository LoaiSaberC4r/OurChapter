using OurChapter.Domain;
namespace OurChapter.Domain.UnitTests;

public class RulesTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("abcd")]
    public void RequiredTextRejectsInvalidInput(string text) => Assert.Throws<Rule>(() => Rule.Text(text, 3));
}
