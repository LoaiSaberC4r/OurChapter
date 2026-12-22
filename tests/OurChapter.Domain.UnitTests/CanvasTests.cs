namespace OurChapter.Domain.UnitTests;

public class CanvasTests
{
    private static Design Design() => new("كتاب", [new(Guid.NewGuid(), 800, 1000, [new(Guid.NewGuid(), "text", 1, 2, 300, 100, 3, 15, "Chapter ذكرى")])]);
    [Fact]
    public void RoundTripAndLayerBounds()
    {
        var design = Design();
        Assert.Equal(design.Snapshot(), Domain.Design.Parse(design.Snapshot()).Snapshot());
        var page = design.Pages.Single();
        Assert.Throws<Rule>(() => (page with { Schema = 2 }).Validate());
        Assert.Throws<Rule>(() => (page.Elements.Single() with { Rotation = double.NaN }).Validate());
        Assert.Throws<Rule>(() => (page.Elements.Single() with { Link = "javascript:alert(1)" }).Validate());
    }
    [Fact]
    public void FinalizationRequiresLatestVersion()
    {
        var book = Book.Draft(Guid.NewGuid(), Design());
        var author = Guid.NewGuid();
        var start = book.Record(author, Guid.NewGuid(), "draft");
        var saved = book.Save(1, author, Guid.NewGuid(), Design());
        Assert.Throws<Rule>(() => book.Navigate(2, Guid.NewGuid(), Guid.NewGuid(), saved, start, false));
        Assert.Throws<Rule>(() => book.ChangeState(1, author, Guid.NewGuid(), true));
        book.ChangeState(2, author, Guid.NewGuid(), true);
        Assert.Throws<Rule>(() => book.Save(3, author, Guid.NewGuid(), Design()));
    }
    [Fact]
    public void FiveHundredPagesSerialize()
    {
        var large = new Design("journey", Enumerable.Range(0, 500).Select(_ => Design().Pages[0]).ToArray());
        Assert.Equal(500, Domain.Design.Parse(large.Snapshot()).Pages.Length);
    }
}
