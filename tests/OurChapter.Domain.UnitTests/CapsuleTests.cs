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

    [Fact]
    public void CommentMediaLifecycleAmendAndSoftDelete()
    {
        var now = DateTimeOffset.UnixEpoch;
        var firstMedia = Guid.NewGuid();
        var secondMedia = Guid.NewGuid();
        var comment = new Interaction
        {
            SpaceId = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Target = Guid.NewGuid(),
            Resource = "memory",
            Kind = "comment",
            Body = null,
            MediaId = firstMedia,
            At = now
        };

        // Photo-only comment can be amended with text + replacement photo
        comment.Amend(1, "With caption", now.AddMinutes(1), secondMedia);
        Assert.Equal(2, comment.Version);
        Assert.Equal("With caption", comment.Body);
        Assert.Equal(secondMedia, comment.MediaId);

        // Removing photo while keeping text
        comment.Amend(2, "Text only now", now.AddMinutes(2), clearMedia: true);
        Assert.Equal(3, comment.Version);
        Assert.Equal("Text only now", comment.Body);
        Assert.Null(comment.MediaId);

        // Soft-deleting clears both text and media; subsequent amend throws 404 rule
        comment.Amend(3, null, now.AddMinutes(3), clearMedia: true);
        Assert.Null(comment.Body);
        Assert.Null(comment.MediaId);
        Assert.Throws<Rule>(() => comment.Amend(4, "Revive", now.AddMinutes(4)));
    }
}
