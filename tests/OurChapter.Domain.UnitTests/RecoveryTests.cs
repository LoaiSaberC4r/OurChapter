namespace OurChapter.Domain.UnitTests;

public class RecoveryTests
{
    [Fact]
    public void NoSelfApprovalOrPrematurePurge()
    {
        var now = DateTimeOffset.UnixEpoch;
        var author = Guid.NewGuid();
        var item = Deletion.Start(Guid.NewGuid(), Guid.NewGuid(), author, "book", now);
        item.Propose(author, 1);
        Assert.Throws<Rule>(() => item.Decide(author, true, 2));
        Assert.Throws<Rule>(() => item.Purge(now));
        item.Decide(Guid.NewGuid(), true, 2);
        item.Purge(now);
        Assert.True(item.Closed);
        Assert.Throws<Rule>(() => item.Restore(item.Version, now));
    }
    [Fact]
    public void ThirtyDaysIsAnExclusiveBoundary()
    {
        var now = DateTimeOffset.UnixEpoch;
        var item = Deletion.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "memory", now);
        Assert.Throws<Rule>(() => item.Restore(1, now.AddDays(30)));
        item.Purge(now.AddDays(30));
        Assert.Equal("purged", item.State);
    }
}
