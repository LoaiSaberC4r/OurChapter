namespace OurChapter.Application.UnitTests;

public class ActorTests
{
    [Fact]
    public void MissingMembershipFailsClosed() => Assert.Equal(403, Assert.Throws<Domain.Rule>(() => new Actor().Space).Status);
}
