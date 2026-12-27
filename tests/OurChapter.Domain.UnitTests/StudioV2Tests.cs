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
    public void ExplicitRestoreUpgradesLegacyIdsWithoutChangingPageAnchors()
    {
        var label = new Element(Guid.NewGuid(), "text", 0, 0, 80, 80, 1, Text: "بداية");
        var a = new Canvas(Guid.NewGuid(), 800, 1000, [label], "One");
        var b = a with { Id = Guid.NewGuid() };
        var old = new Design("Legacy", [a, b], Language: "ar");
        var before = old.Snapshot();
        var next = old.UpgradeLegacy();
        _ = next.Snapshot();
        Assert.Equal(before, old.Snapshot());
        Assert.Same(next, next.UpgradeLegacy());
        Assert.Equal("rtl", next.Binding!.Direction);
        Assert.Equal(a.Id, Assert.Single(next.Binding.Chapters).Id);
        Assert.Equal(b.Id, next.Pages[1].Id);
        Assert.NotEqual(next.Pages[0].Elements[0].Id, next.Pages[1].Elements[0].Id);

        var user = Guid.NewGuid();
        var book = Book.Draft(Guid.NewGuid(), old);
        var first = book.Record(user, Guid.NewGuid(), "draft");
        var second = book.Save(1, user, Guid.NewGuid(), next with { Title = "Edited" });
        var undo = book.Navigate(2, user, Guid.NewGuid(), second, first, false);
        Assert.NotNull(Design.Parse(undo.Snapshot).Binding);
        Assert.Equal("Legacy", book.Title);
        Assert.Equal(before, first.Snapshot);
        Assert.Equal(second.Snapshot, book.Navigate(3, user, Guid.NewGuid(), first, second, true).Snapshot);
    }

    [Theory]
    [InlineData("ltr", 0, -800)]
    [InlineData("rtl", -800, 0)]
    public void PanoramaRequiresOneConsistentCropAndPhysicalOrder(string direction, int x, int other)
    {
        var pair = Guid.NewGuid();
        var a = new Element(Guid.NewGuid(), "photo", x, 0, 1600, 1132, -1, Media: Guid.NewGuid(),
            Style: new(Fit: "cover", Zoom: 2, Locked: true), Panorama: true);
        var b = a with { Id = Guid.NewGuid(), X = other };
        Canvas Half(Element e) => Page(e) with { Details = new(Spread: pair) };
        var design = new Design("Scene", [Half(a), Half(b)], Binding: new(direction, []));
        Assert.Equal(a.Media, Assert.Single(Design.Parse(design.Snapshot()).MediaIds()));
        foreach (var invalid in new[] { b with { X = x }, b with { Media = Guid.NewGuid() },
            b with { Panorama = false }, b with { Style = b.Style! with { PanX = .3 } } })
            Assert.Throws<Rule>(() => (design with { Pages = [Half(a), Half(invalid)] }).Snapshot());
        Assert.Throws<Rule>(() => Page(a).Validate());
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
