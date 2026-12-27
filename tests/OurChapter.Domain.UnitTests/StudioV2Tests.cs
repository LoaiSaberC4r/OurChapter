namespace OurChapter.Domain.UnitTests;

public class StudioV2Tests
{
    private static Canvas Page(params Element[] items) => new(Guid.NewGuid(), 800, 1132, items, Schema: 2, Details: new());

    [Fact]
    public void RoundTripTracksAttachmentsAndPreventsLegacyDowngrade()
    {
        var photo = Guid.NewGuid();
        var note = new Element(Guid.NewGuid(), "note", 0, 0, 120, 140, 1, Text: "ذكرى", Attachments: [new(photo, "photo")]);
        var v2 = new Design("Book", [Page(note)], Binding: new("rtl", []));
        var snapshot = v2.Snapshot();
        Assert.Equal(snapshot, Design.Parse(snapshot).Snapshot());
        Assert.Equal(photo, Assert.Single(Design.Parse(snapshot).MediaIds()));
        var book = Book.Draft(Guid.NewGuid(), v2);
        Assert.Throws<Rule>(() => book.Save(1, Guid.NewGuid(), Guid.NewGuid(), new("old", [])));
        Assert.Equal(snapshot, book.Snapshot);
        Assert.Equal(1, book.Version);
    }

    [Fact]
    public void InvalidReferencesAndCropsFailBeforeSaving()
    {
        var photo = new Element(Guid.NewGuid(), "photo", 0, 0, 80, 80, 1, Media: Guid.NewGuid());
        var v2 = new Design("Book", [Page(photo)], Binding: new("ltr", []));
        Assert.Throws<Rule>(() => (v2 with { Pages = [Page(photo), Page(photo)] }).Snapshot());
        Assert.Throws<Rule>(() => (v2 with { Pages = [Page() with { Details = new(Spread: Guid.NewGuid()) }] }).Snapshot());
        Assert.Throws<Rule>(() => (v2 with { Pages = [Page() with { Details = new(ChapterId: Guid.NewGuid()) }] }).Snapshot());
        Assert.Throws<Rule>(() => (photo with { Style = new(PanX: double.PositiveInfinity) }).Validate());
        Assert.Throws<Rule>(() => (photo with { Style = new(Zoom: .1) }).Validate());
    }
}
