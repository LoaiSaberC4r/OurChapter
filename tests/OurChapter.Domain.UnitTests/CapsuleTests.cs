namespace OurChapter.Domain.UnitTests;

public class CapsuleTests
{
    [Fact]
    public void BothRecipientsAndOnlyThoseRecipientsCanOpenAtDeadline()
    {
        var author = Guid.NewGuid();
        var partner = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch;
        var draft = Capsule.Draft(Guid.NewGuid(), author, partner, "both", null, now.AddDays(1), new("shared", [], [], []), true);
        draft.Seal(author, 1, now);
        Assert.Throws<Rule>(() => draft.Revise(author, 2, draft, now));
        Assert.Throws<Rule>(() => draft.Open(author, draft.Opens.AddTicks(-1)));
        Assert.Throws<Rule>(() => draft.Open(Guid.NewGuid(), draft.Opens));
        Assert.Equal("shared", draft.Open(partner, draft.Opens).Letter);
        Assert.Equal("shared", draft.Open(author, draft.Opens).Letter);
    }
    [Fact]
    public void RecipientAndTimeAreBothRequired()
    {
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch;
        var c = Capsule.Draft(Guid.NewGuid(), user, other, "capsule", null, now.AddHours(1), new("letter", [], [], []));
        Assert.Throws<Rule>(() => c.Open(other, now));
        c.Seal(user, 1, now);
        Assert.Throws<Rule>(() => c.Seal(user, 2, now));
        Assert.Throws<Rule>(() => c.Open(user, now));
        Assert.Throws<Rule>(() => c.Open(other, now));
        Assert.Throws<Rule>(() => c.Open(user, now.AddHours(1)));
        Assert.Equal("letter", c.Open(other, now.AddHours(1)).Letter);
    }
}
