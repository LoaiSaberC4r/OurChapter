namespace OurChapter.Domain;

public sealed class SupportTicket : Versioned
{
    public Guid UserId { get; private init; }
    public string Topic { get; private init; } = "";
    public bool Closed { get; private set; }
    public static SupportTicket Open(Guid user, string topic)
    {
        Rule.Require(topic is "login" or "media" or "books" or "privacy" or "export" or "other", "support.topic");
        return new SupportTicket { UserId = user, Topic = topic };
    }
    public void Resolve(int version)
    {
        Rule.Require(!Closed, "conflict", 409);
        Advance(version);
        Closed = true;
    }
}
