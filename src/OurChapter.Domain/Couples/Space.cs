namespace OurChapter.Domain;

public sealed class Space : Versioned
{
    private Space() { }
    public string Name { get; private set; } = "";
    public Guid PhotoId { get; private set; }
    public DateOnly? Since { get; private set; }
    public string? Story { get; private set; }
    public string? Theme { get; private set; }
    public DateOnly? SpecialDate { get; private set; }
    public DateOnly? Engagement { get; private set; }
    public DateOnly? Wedding { get; private set; }
    public string? Color { get; private set; }
    public bool Active { get; private set; }
    public bool Restricted { get; private set; }
    public static Space Start(string name, Guid photo, DateOnly? since)
    {
        Rule.Require(photo != Guid.Empty && since != DateOnly.MinValue);
        return new Space { Name = Rule.Text(name, 120), PhotoId = photo, Since = since };
    }
    public Member Join(Guid user)
    {
        Rule.Require(!Active && !Restricted && user != Guid.Empty, "space.full", 409);
        Active = true;
        Version++;
        return new Member(Id, user, 2);
    }
    public Member Founder(Guid user) => new(Id, user, 1);
    public void Erase()
    {
        Rule.Require(Restricted, "denied", 403);
        Name = "Erased";
        PhotoId = Guid.Empty;
        Since = Engagement = Wedding = SpecialDate = null;
        Story = Color = Theme = null;
        Version++;
    }
    public void Restrict() { Restricted = true; Version++; }
    public void Edit(int version, string name, Guid photo, DateOnly? since, string? story, string? theme, DateOnly? specialDate, DateOnly? engagement = null, DateOnly? wedding = null, string? color = null)
    {
        Rule.Require(!Restricted && since != DateOnly.MinValue && photo != Guid.Empty && (story?.Length ?? 0) <= 20000);
        Rule.Require(engagement != DateOnly.MinValue && wedding != DateOnly.MinValue && specialDate != DateOnly.MinValue &&
            (theme?.Length ?? 0) <= 120 && Category.ValidColor(color));
        Advance(version);
        Engagement = engagement; Wedding = wedding; Color = color;
        Name = Rule.Text(name, 120); PhotoId = photo; Since = since; Story = story; Theme = theme; SpecialDate = specialDate;
    }
}
public sealed class Member
{
    internal Member(Guid spaceId, Guid userId, int slot)
    {
        Rule.Require(userId != Guid.Empty && slot is 1 or 2);
        SpaceId = spaceId; UserId = userId; Slot = slot;
    }
    public Guid SpaceId { get; private set; }
    public Guid UserId { get; private set; }
    public int Slot { get; private set; }
}
