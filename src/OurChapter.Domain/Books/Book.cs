namespace OurChapter.Domain;

public sealed class Book : Recoverable
{
    private Book() { }
    public string Title { get; private set; } = "";
    public string Snapshot { get; private set; } = "";
    public DateTimeOffset? Created { get; private set; }
    public DateTimeOffset? Updated { get; private set; }
    public void Stamp(DateTimeOffset at, bool created)
    {
        if (created) Created = at;
        Updated = at;
    }
    public bool Final { get; private set; }
    public int Cursor { get; private set; } = 1;
    public int? Redo { get; private set; }
    public int[]? RedoTrail { get; private set; }
    private void ClearRedo()
    {
        Redo = null;
        RedoTrail = null;
    }
    public static Book Draft(Guid space, Design design) => new() { SpaceId = space, Title = design.Title, Snapshot = design.Snapshot() };
    public Revision Record(Guid user, Guid operation, string action, int? parent = null)
    {
        Rule.Require(operation != Guid.Empty);
        return new(SpaceId, Id, user, Version, operation, Snapshot, action, parent);
    }
    public Revision Save(int expected, Guid user, Guid operation, Design design)
    {
        Editable(expected);
        Rule.Require(design.Binding != null || Design.Parse(Snapshot).Binding == null, "canvas.upgrade", 409);
        var json = design.Snapshot();
        var prior = Cursor;
        Advance(expected); Cursor = Version; ClearRedo();
        Title = design.Title; Snapshot = json;
        return Record(user, operation, "save", prior);
    }
    public Revision ChangeState(int expected, Guid user, Guid operation, bool finalize)
    {
        Expect(expected);
        Rule.Require(Deleted == null && Final != finalize && (!finalize || Design.Parse(Snapshot).Pages.Length > 0), "book.state", 409);
        Advance(expected); Final = finalize; ClearRedo();
        return Record(user, operation, finalize ? "finalize" : "reopen");
    }
    public Revision Navigate(int expected, Guid user, Guid operation, Revision head, Revision target, bool redo)
    {
        Editable(expected);
        Rule.Require(head.BookId == Id && target.BookId == Id && head.Number == Cursor && (redo
            ? Redo == target.Number && target.Parent == head.Number && target.Author == user : head.Parent == target.Number && head.Author == user), "history.conflict", 409);
        var restored = Design.Parse(target.Snapshot);
        var snapshot = restored.Binding == null && Design.Parse(Snapshot).Binding != null
            ? restored.UpgradeLegacy().Snapshot() : target.Snapshot;
        if (redo)
        {
            if (RedoTrail is { Length: > 0 } trail)
            {
                Redo = trail[^1];
                RedoTrail = trail.Length > 1 ? trail[..^1] : null;
            }
            else ClearRedo();
        }
        else
        {
            if (Redo is int next) RedoTrail = [.. RedoTrail ?? [], next];
            Redo = Cursor;
        }
        Cursor = target.Number;
        Snapshot = snapshot; Title = restored.Title; Advance(expected);
        return Record(user, operation, redo ? "redo" : "undo");
    }
    private void Editable(int version)
    {
        Expect(version);
        Rule.Require(!Final && Deleted == null, "book.locked", 409);
    }
}
public sealed record Revision(Guid SpaceId, Guid BookId, Guid Author, int Number, Guid Operation, string Snapshot, string Action, int? Parent) : ITenant
{
    public DateTimeOffset? Recorded { get; init; }
    public string? RequestHash { get; init; }
}

public sealed class Bookmark : ITenant
{
    public Guid SpaceId { get; init; }
    public Guid BookId { get; init; }
    public int Revision { get; init; }
    public Guid UserId { get; init; }
    public Guid PageId { get; set; }
}
