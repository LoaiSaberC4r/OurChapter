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
    public string? RequestHash { get; private set; }
    public int? Revision { get; private set; }
    public string Options { get; private set; } = "";
    public DateTimeOffset Until { get; private set; }
    public string State { get; private set; } = "queued";
    public string? Warning { get; private set; }
    public static Publication Queue(Guid user, Guid session, Guid? space, Guid operation, string kind, Guid? target, int? revision, string options, DateTimeOffset now, string? requestHash = null)
    {
        Rule.Require(operation != Guid.Empty && (kind == "personal" || space != null));
        return new() { UserId = user, Session = session, SpaceId = space, Target = target, Operation = operation, Kind = kind, Revision = revision, Options = options, Until = now.AddHours(24), RequestHash = requestHash };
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
    public string? Color { get; private set; }
    public string? Destination { get; private set; }
    public int Scale { get; private set; }
    public static QrReference Create(Guid space, Guid target, string kind, int scale, string? color = null, string? destination = null)
    {
        Rule.Require(scale is >= 2 and <= 20);
        Canvas.CheckColor(color);
        if (color != null) Rule.Require(Convert.FromHexString(color[1..]).All(c => c <= 100), "qr.contrast");
        if (kind == "external")
            Rule.Require(destination?.Length <= 2048 && Uri.TryCreate(destination, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo == "", "qr.invalid");
        else Rule.Require(destination == null);
        return new() { SpaceId = space, Target = target, Kind = kind, Scale = scale, Color = color, Destination = destination };
    }
    public void Retarget(int expected, Guid target, string kind, int scale, string? color, string? destination)
    {
        Rule.Require(!Revoked, "missing", 404);
        var next = Create(SpaceId, target, kind, scale, color, destination);
        Advance(expected);
        Target = next.Target; Kind = next.Kind; Color = next.Color; Scale = next.Scale; Destination = next.Destination;
    }
    public void Revoke() { Revoked = true; Version++; }
}
