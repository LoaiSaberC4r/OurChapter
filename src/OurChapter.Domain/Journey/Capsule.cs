namespace OurChapter.Domain;

public sealed record Payload(string Letter, Guid[] Media, Guid[] Memories, Guid[] Books);
public sealed class Capsule : Versioned, ITenant
{
    private Capsule() { }
    public Guid SpaceId { get; private set; }
    public Guid Author { get; private set; }
    public Guid Recipient { get; private set; }
    public string Title { get; private set; } = "";
    public string? Description { get; private set; }
    public DateTimeOffset Opens { get; private set; }
    public bool Sealed { get; private set; }
    public string Contents { get; private set; } = "";
    public static Capsule Draft(Guid space, Guid author, Guid recipient, string title, string? description, DateTimeOffset opens, Payload contents)
    {
        Rule.Require((description?.Length ?? 0) <= 1000 && (contents.Letter?.Length ?? 0) <= 50000 && contents.Media is { Length: <= 100 } &&
            contents.Memories is { Length: <= 100 } && contents.Books is { Length: <= 100 });
        return new()
        {
            SpaceId = space,
            Author = author,
            Recipient = recipient,
            Title = Rule.Text(title, 200),
            Description = description,
            Opens = opens.ToUniversalTime(),
            Contents = System.Text.Json.JsonSerializer.Serialize(contents)
        };
    }
    public void Seal(Guid user, int version, DateTimeOffset now)
    {
        Rule.Require(!Sealed && user == Author && Opens > now, "capsule.locked", 403);
        Advance(version); Sealed = true;
    }
    public Payload Open(Guid user, DateTimeOffset now)
    {
        Rule.Require(Sealed ? user == Recipient && now >= Opens : user == Author, "capsule.locked", 403);
        return System.Text.Json.JsonSerializer.Deserialize<Payload>(Contents)!;
    }
}
public sealed class Notice : Entity
{
    public Guid UserId { get; init; }
    public Guid SpaceId { get; init; }
    public Guid Source { get; init; }
    public required string Kind { get; init; }
    public DateTimeOffset At { get; init; }
    public bool Read { get; private set; }
    public void Acknowledge() => Read = true;
}
public sealed class Interaction : Entity, ITenant
{
    public Guid SpaceId { get; init; }
    public Guid UserId { get; init; }
    public Guid Target { get; init; }
    public required string Resource { get; init; }
    public required string Kind { get; init; }
    public Guid? Parent { get; init; }
    public Guid? Owner { get; init; }
    public string? Body { get; init; }
    public DateTimeOffset At { get; init; }
}
