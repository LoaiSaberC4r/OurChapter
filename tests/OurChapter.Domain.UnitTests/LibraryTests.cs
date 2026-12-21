namespace OurChapter.Domain.UnitTests;

public class LibraryTests
{
    private static readonly Guid Photo = Guid.NewGuid();
    private static readonly Guid Category = Guid.NewGuid();
    private static MemoryContent Valid => new("title", new DateOnly(2026, 1, 1), [Photo], [Category]);
    [Fact]
    public void PhotoAndCategoryRequired()
    {
        Assert.Throws<Rule>(() => (Valid with { Title = " " }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Date = default }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Photos = [] }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Categories = [] }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Photos = [Photo, Photo] }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Categories = [Category, Category] }).Validate());
        Assert.Throws<Rule>(() => (Valid with { Links = ["file:///local"] }).Validate());
    }
    [Fact]
    public void PrimaryMustBelongAndBeUnambiguous()
    {
        Assert.Equal(Photo, Valid.Validate());
        var two = Valid with { Photos = [Photo, Guid.NewGuid()] };
        Assert.Throws<Rule>(() => two.Validate());
        Assert.Throws<Rule>(() => (two with { Primary = Guid.NewGuid() }).Validate());
        Assert.Equal(Photo, (two with { Primary = Photo }).Validate());
    }
    [Fact]
    public void InvitationIsTimeEmailAndSlotBound()
    {
        var s = Space.Start("name", Photo, Valid.Date);
        var now = DateTimeOffset.UnixEpoch;
        var i = Invitation.Issue(s, "a", "digest", now);
        var user = Guid.NewGuid();
        Assert.Throws<Rule>(() => i.Respond(s, user, "b", true, now));
        Assert.Throws<Rule>(() => i.Respond(s, user, "a", true, now.AddHours(72)));
        Assert.Equal(2, i.Respond(s, user, "a", true, now)!.Slot);
        Assert.Throws<Rule>(() => i.Respond(s, user, "a", true, now));
        Assert.Throws<Rule>(() => s.Join(Guid.NewGuid()));
    }
    [Fact]
    public void StagingCannotBypassProcessing()
    {
        var owner = Guid.NewGuid();
        var a = Asset.Start(owner, null, "staged", "image/png", 10, DateTimeOffset.UnixEpoch);
        Assert.Throws<Rule>(() => a.Share(owner, Guid.NewGuid()));
        Assert.Throws<Rule>(() => a.Append(2, 8));
        a.Append(0, 10);
        a.Process(2, 2);
        Assert.Throws<Rule>(() => a.Share(Guid.NewGuid(), Guid.NewGuid()));
        a.Share(owner, Guid.NewGuid());
        Assert.Equal("shared", a.Scope);
    }
}
