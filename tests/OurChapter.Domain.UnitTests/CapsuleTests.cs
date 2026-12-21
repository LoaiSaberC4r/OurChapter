namespace OurChapter.Domain.UnitTests;

public class CapsuleTests
{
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
