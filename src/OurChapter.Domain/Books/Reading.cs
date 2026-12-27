namespace OurChapter.Domain;

// Ephemeral, one active room for a particular edition. Never retain book content or media state.
public sealed record Reading(Guid Id, Guid Host, Guid Guest, int Revision, Guid Page, DateTimeOffset Until,
    Guid Controller, int Sequence = 1, bool Joined = false, Guid? Request = null)
{
    public Reading? Apply(Guid user, string action, Guid? page, int sequence, DateTimeOffset now)
    {
        Rule.Require((user == Host || user == Guest) && Until > now, "missing", 404);
        Rule.Require(Sequence == sequence, "conflict", 409);
        var next = this with { Sequence = Sequence + 1, Until = now.AddMinutes(30) };
        return action switch
        {
            "join" when user == Guest && !Joined => next with { Joined = true },
            "decline" when user == Guest && !Joined => null,
            "leave" when Joined || user == Host => null,
            "end" when user == Host => null,
            "turn" when Joined && user == Controller && page.HasValue => next with { Page = page.Value },
            "request" when Joined && user != Controller => next with { Request = user },
            "grant" when Joined && user == Controller && Request.HasValue => next with { Controller = Request.Value, Request = null },
            _ => throw new Rule("denied", 403)
        };
    }
}
