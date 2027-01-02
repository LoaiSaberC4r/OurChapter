namespace OurChapter.Domain;

public sealed record Payload(string? Letter, Guid[] Media, Guid[] Memories, Guid[] Books, Guid? Image = null);
public sealed class Capsule : Versioned, ITenant
{
    private Capsule() { }
    public Guid SpaceId { get; private set; }
    public Guid Author { get; private set; }
    public bool Both { get; private set; }
    public Guid Recipient { get; private set; }
    public string Title { get; private set; } = "";
    public string? Description { get; private set; }
    public DateTimeOffset Opens { get; private set; }
    public bool Sealed { get; private set; }
    public string Contents { get; private set; } = "";
    public static Capsule Draft(Guid space, Guid author, Guid recipient, string title, string? description, DateTimeOffset opens, Payload contents, bool both = false)
    {
        Rule.Require((description?.Length ?? 0) <= 1000 && (contents.Letter?.Length ?? 0) <= 50000 && contents.Media is { Length: <= 100 } &&
            contents.Memories is { Length: <= 100 } && contents.Books is { Length: <= 100 });
        return new()
        {
            SpaceId = space,
            Author = author,
            Recipient = recipient, Both = both,
            Title = Rule.Text(title, 200),
            Description = description,
            Opens = opens.ToUniversalTime(),
            Contents = System.Text.Json.JsonSerializer.Serialize(contents)
        };
    }
    public void Revise(Guid actor, int version, Capsule draft, DateTimeOffset now)
    {
        Rule.Require(!Sealed && actor == Author && draft.Author == actor && draft.SpaceId == SpaceId && draft.Opens > now, "capsule.locked", 403);
        Advance(version);
        Recipient = draft.Recipient; Both = draft.Both; Opens = draft.Opens;
        Title = draft.Title; Description = draft.Description; Contents = draft.Contents;
    }
    public void Seal(Guid user, int version, DateTimeOffset now)
    {
        Rule.Require(!Sealed && user == Author && Opens > now, "capsule.locked", 403);
        Advance(version); Sealed = true;
    }
    public Payload Open(Guid user, DateTimeOffset now)
    {
        Rule.Require(Sealed ? (user == Recipient || Both && user == Author) && now >= Opens : user == Author, "capsule.locked", 403);
        return System.Text.Json.JsonSerializer.Deserialize<Payload>(Contents)!;
    }
}
public sealed class Notice : Entity
{
    public Guid UserId { get; init; }
    public Guid SpaceId { get; init; }
    public Guid? Resource { get; init; }
    public Guid Source { get; init; }
    public required string Kind { get; init; }
    public DateTimeOffset At { get; init; }
    public bool Read { get; private set; }
    public void Acknowledge() => Read = true;
}
public sealed class Interaction : Versioned, ITenant
{
    public Guid SpaceId { get; init; }
    public Guid UserId { get; init; }
    public Guid Target { get; init; }
    public required string Resource { get; init; }
    public required string Kind { get; init; }
    public Guid? Parent { get; init; }
    public Guid? Owner { get; init; }
    private string? body;
    public string? Body { get => body; init => body = value; }
    private Guid? mediaId;
    public Guid? MediaId { get => mediaId; init => mediaId = value; }
    public DateTimeOffset? Edited { get; private set; }

    public void Amend(int version, string? text, DateTimeOffset now, Guid? media = null, bool clearMedia = false)
    {
        Rule.Require(Kind is "comment" or "reaction" && (Body != null || MediaId != null), "missing", 404);
        Advance(version);
        body = text;
        if (clearMedia) mediaId = null;
        else if (media.HasValue) mediaId = media;
        Edited = now;
    }
    public DateTimeOffset At { get; init; }
}
