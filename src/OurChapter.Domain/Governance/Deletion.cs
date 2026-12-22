namespace OurChapter.Domain;

public sealed class Deletion : Versioned, ITenant
{
    private Deletion() { }
    public Guid SpaceId { get; private set; }
    public Guid Target { get; private set; }
    public Guid Requester { get; private set; }
    public string Kind { get; private set; } = "";
    public DateTimeOffset Due { get; private set; }
    public string State { get; private set; } = "recoverable";
    public bool Closed { get; private set; }
    public Guid? ProposedBy { get; private set; }
    public static Deletion Start(Guid space, Guid target, Guid user, string kind, DateTimeOffset now)
        => new() { SpaceId = space, Target = target, Requester = user, Kind = kind, Due = kind == "space" ? DateTimeOffset.MaxValue : now.AddDays(30) };
    public void Propose(Guid partner, int version)
    {
        Rule.Require(!Closed && State == "recoverable", "deletion.state", 409);
        Advance(version); ProposedBy = partner; State = "pending";
    }
    public void Decide(Guid partner, bool accept, int version)
    {
        Rule.Require(!Closed && State == "pending" && ProposedBy != partner, "deletion.approval", 403);
        Advance(version); State = accept ? "approved" : "recoverable"; ProposedBy = null;
    }
    public void CloseSpaceRequest(bool approved)
    {
        Rule.Require(Kind == "space" && State == (approved ? "approved" : "recoverable"));
        Closed = true;
        State = approved ? "restricted" : "rejected";
    }
    public void Restore(int version, DateTimeOffset now)
    {
        Rule.Require(!Closed && now < Due && State != "approved", "deletion.state", 409);
        Advance(version); Closed = true; State = "restored";
    }
    public void Purge(DateTimeOffset now)
    {
        Rule.Require(!Closed && (State == "approved" || Due <= now), "deletion.approval", 403);
        Closed = true; State = "purged"; Version++;
    }
}
public sealed record Approval(Guid RequestId, Guid UserId);
public sealed class PrivacyCase : Entity
{
    public Guid SpaceId { get; init; }
    public Guid UserId { get; init; }
    public Guid Target { get; init; }
    public required string Kind { get; init; }
    public DateTimeOffset At { get; init; }
}
