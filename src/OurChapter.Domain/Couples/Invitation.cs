namespace OurChapter.Domain;

public sealed class Invitation : Versioned
{
    private Invitation() { }
    public Guid SpaceId { get; private set; }
    public string Email { get; private set; } = "";
    public string Digest { get; private set; } = "";
    public DateTimeOffset Until { get; private set; }
    public string State { get; private set; } = "pending";
    public static Invitation Issue(Space space, string email, string digest, DateTimeOffset now)
    {
        Rule.Require(!space.Active && !space.Restricted, "space.full", 409);
        return new Invitation { SpaceId = space.Id, Email = Rule.Text(email, 256), Digest = digest, Until = now.AddHours(72) };
    }
    public void Cancel()
    {
        Rule.Require(State == "pending", "invitation.closed", 409);
        State = "cancelled"; Version++;
    }
    public Member? Respond(Space space, Guid user, string verifiedEmail, bool accept, DateTimeOffset now)
    {
        Rule.Require(verifiedEmail == Email && SpaceId == space.Id && Until > now && State == "pending" && !space.Restricted, "invitation.invalid", 403);
        var member = accept ? space.Join(user) : null;
        State = accept ? "accepted" : "rejected"; Version++;
        return member;
    }
}
