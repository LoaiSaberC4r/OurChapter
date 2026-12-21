namespace OurChapter.Domain;

public sealed class Publication : Versioned
{
    private Publication() { }
    public Guid UserId { get; private set; }
    public Guid? SpaceId { get; private set; }
    public Guid Session { get; private set; }
    public string Kind { get; private set; } = "";
    public Guid? Target { get; private set; }
    public Guid Operation { get; private set; }
    public int? Revision { get; private set; }
    public string Options { get; private set; } = "";
    public DateTimeOffset Until { get; private set; }
    public string State { get; private set; } = "queued";
    public string? Warning { get; private set; }
    public static Publication Queue(Guid user, Guid session, Guid? space, Guid operation, string kind, Guid? target, int? revision, string options, DateTimeOffset now)
    {
        Rule.Require(operation != Guid.Empty && (kind == "personal" || space != null));
        return new() { UserId = user, Session = session, SpaceId = space, Target = target, Operation = operation, Kind = kind, Revision = revision, Options = options, Until = now.AddHours(24) };
    }
    public void Revoke() { State = "revoked"; Version++; }
    public void Complete(string? warning) { Rule.Require(State == "queued"); State = "ready"; Warning = warning; Version++; }
}
public sealed class QrReference : Versioned, ITenant
{
    private QrReference() { }
    public Guid SpaceId { get; private set; }
    public Guid Target { get; private set; }
    public string Kind { get; private set; } = "";
    public bool Revoked { get; private set; }
    public int Scale { get; private set; }
    public static QrReference Create(Guid space, Guid target, string kind, int scale)
    {
        Rule.Require(scale is >= 2 and <= 20);
        return new() { SpaceId = space, Target = target, Kind = kind, Scale = scale };
    }
    public void Revoke() { Revoked = true; Version++; }
}
